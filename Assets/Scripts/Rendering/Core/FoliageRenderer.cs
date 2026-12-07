using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;
using Unity.Collections;
using Unity.Mathematics;

using Object = UnityEngine.Object;

/*
Client only. Draws every Foliage block (ShaderIndex.FOLIAGE, like grass blades) near the camera in a single indirect draw call.

Chunk builds write their Foliage blocks as 8 byte instances (see FoliageInstance), uploaded here when the build is applied.
Instances of every chunk live in one GPU buffer split in pages of PAGE_SIZE, and each chunk with Foliage has an entry in the chunk table,
with its position and the grass gradient of its 4 corners.
Every frame, the chunks close enough and inside the camera frustum send their pages to FoliageCull.compute, which keeps the instances
inside the distance and the frustum, thins them out with the distance and appends them to the visible list.
The visible list is drawn by Foliage.shadergraph, which builds the crossed quads of every instance from the Vertex ID (no mesh).

Chunks only know their own biome, so the grass gradient is given per chunk corner, as the average of the 4 chunks touching it.
Every instance blends the 4 corners of its chunk, so the colors change smoothly through chunk and biome borders.

Instance positions are kept in absolute block coordinates and turned into Unity positions on the GPU, so floating origin shifts don't re-upload anything
*/
public class FoliageRenderer{
	private static readonly string MATERIAL_RESPATH = "Materials/Foliage";
	private static readonly string COMPUTE_RESPATH = "Compute/FoliageCull";
	private static readonly string CULL_KERNEL = "CullFoliage";
	private static readonly string ARGS_KERNEL = "WriteArgs";

	// Must follow FoliageCull.compute and Foliage.hlsl
	public static readonly int PAGE_SIZE = 256;
	private static readonly int INSTANCE_STRIDE = sizeof(uint) * 2;
	private static readonly int CHUNK_STRIDE = sizeof(int) * 4 + sizeof(uint) * 8;
	private static readonly int PAGE_ENTRY_STRIDE = sizeof(uint) * 2;
	private static readonly int VISIBLE_STRIDE = sizeof(float) * 8;
	private static readonly int MAX_DISPATCH_GROUPS = 65535;

	private static readonly int INITIAL_PAGES = 512;
	private static readonly int INITIAL_CHUNK_SLOTS = 256;
	private static readonly int INITIAL_VISIBLE_PAGES = 64;

	/*
	Distance (blocks) Foliage is drawn to: the material's _Render_Distance. RefreshDistance sets it from the "Foliage Distance" Video option,
	so the player trades grass distance for GPU time. The option goes from MIN_DISTANCE_SHARE (at 0) to MAX_DISTANCE_SHARE (at 100) of Render Distance * chunk width
	*/
	private static readonly int RENDER_DISTANCE_ID = Shader.PropertyToID("_Render_Distance");
	private static readonly float MIN_DISTANCE_SHARE = 0.2f;
	private static readonly float MAX_DISTANCE_SHARE = 1f;
	// Fractions of the distance. Instances start being thinned out at THIN_START, keeping MIN_KEEP of them at the distance. They dissolve from FADE_START
	private static readonly float THIN_START = 0.6f;
	private static readonly float FADE_START = 0.8f;
	private static readonly float MIN_KEEP = 0.35f;

	// Shape of the quads (see Foliage.hlsl): always a full voxel, with the root moved up to MAX_OFFSET from the voxel center on each axis,
	// and the top leaning at most MAX_LEAN with the wind. Wind of full strength sways _Wind_Height up to MAX_WIND_SWAY times _MaxDisplacement,
	// so the top leans that much divided by _Wind_Height (never below MIN_WIND_HEIGHT)
	private static readonly float QUAD_SIZE = 1f;
	private static readonly float MAX_OFFSET = 0.15f;
	private static readonly float MAX_LEAN = 0.9f;
	private static readonly float MAX_WIND_SWAY = 1.7f;
	private static readonly float MIN_WIND_HEIGHT = 0.05f;

	// Material properties read to size the culling volumes
	private static readonly int MAX_DISPLACEMENT_ID = Shader.PropertyToID("_MaxDisplacement");
	private static readonly int WIND_HEIGHT_ID = Shader.PropertyToID("_Wind_Height");

	// Material bindings
	private static readonly int VISIBLE_ID = Shader.PropertyToID("_VisibleFoliage");
	private static readonly int TEXTURE_ARRAY_ID = Shader.PropertyToID("_TextureArray");
	private static readonly int PBR_ARRAY_ID = Shader.PropertyToID("_PBRArray");
	private static readonly int FULLBRIGHT_ID = Shader.PropertyToID("_Fullbright");

	// Compute bindings
	private static readonly int INSTANCES_ID = Shader.PropertyToID("_FoliageInstances");
	private static readonly int CHUNKS_ID = Shader.PropertyToID("_FoliageChunks");
	private static readonly int PAGES_ID = Shader.PropertyToID("_FoliageVisiblePages");
	private static readonly int ARGS_ID = Shader.PropertyToID("_FoliageArgs");
	private static readonly int CAMERA_ID = Shader.PropertyToID("_FoliageCamera");
	private static readonly int ORIGIN_ID = Shader.PropertyToID("_FoliageOrigin");
	private static readonly int SETTINGS_ID = Shader.PropertyToID("_FoliageSettings");
	private static readonly int THINNING_ID = Shader.PropertyToID("_FoliageThinning");
	private static readonly int FRUSTUM_ID = Shader.PropertyToID("_FoliageFrustum");

	// Must follow FoliageChunk in FoliageCull.compute
	[StructLayout(LayoutKind.Sequential)]
	private struct ChunkData{
		public int3 origin; // Absolute block coordinates of the voxel (0,0,0) of the chunk
		public int padding;
		public uint4 baseCorners; // Grass gradient root color of the corners (-x-z, +x-z, -x+z, +x+z), packed sRGB
		public uint4 tipCorners; // Grass gradient tip color of the corners, packed sRGB
	}

	private class Entry{
		public ChunkPos pos;
		public int slot;
		public int count;
		public int minY;
		public int maxY;
		public List<int> pages = new List<int>();
	}

	private ChunkLoader loader;
	private Material material;
	private ComputeShader compute;
	private int cullKernel;
	private int argsKernel;
	private RenderParams renderParams;
	private bool isDisposed = false;

	// Instances of every chunk, in pages. The mirror keeps them to fill a bigger buffer when it grows
	private GraphicsBuffer instanceBuffer;
	private NativeArray<uint2> instanceMirror;
	private Stack<int> freePages = new Stack<int>();
	private int pageCapacity;

	// Chunk table
	private GraphicsBuffer chunkBuffer;
	private ChunkData[] chunkMirror;
	private Stack<int> freeSlots = new Stack<int>();
	private Dictionary<ChunkPos, Entry> entries = new Dictionary<ChunkPos, Entry>();

	// Per frame
	private GraphicsBuffer pageBuffer;
	private uint2[] visiblePages;
	private GraphicsBuffer visibleBuffer;
	private int visibleCapacity;
	private GraphicsBuffer argsBuffer;
	private Plane[] planes = new Plane[6];
	private Vector4[] frustum = new Vector4[6];

	// Cache
	private Color[] cacheBaseColors = new Color[9];
	private Color[] cacheTipColors = new Color[9];


	public FoliageRenderer(ChunkLoader loader){
		Material sharedMaterial = Resources.Load<Material>(MATERIAL_RESPATH);

		this.loader = loader;
		this.compute = Resources.Load<ComputeShader>(COMPUTE_RESPATH);

		if(sharedMaterial == null || this.compute == null){
			Debug.LogError($"[FoliageRenderer] Couldn't load the {MATERIAL_RESPATH} material or the {COMPUTE_RESPATH} compute shader. Foliage won't be drawn");
			this.compute = null;
			return;
		}

		this.cullKernel = this.compute.FindKernel(CULL_KERNEL);
		this.argsKernel = this.compute.FindKernel(ARGS_KERNEL);

		// Buffers given through MaterialPropertyBlocks aren't bound in every pass, and DX12 skips draws with unbound buffers
		this.material = new Material(sharedMaterial);
		this.material.SetTexture(TEXTURE_ARRAY_ID, VoxelLoader.GetTextureArray(ShaderIndex.FOLIAGE));
		this.material.SetTexture(PBR_ARRAY_ID, VoxelLoader.GetPBRArray(ShaderIndex.FOLIAGE));
		RefreshDistance();

		this.pageCapacity = INITIAL_PAGES;
		this.instanceBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, this.pageCapacity * PAGE_SIZE, INSTANCE_STRIDE);
		this.instanceMirror = new NativeArray<uint2>(this.pageCapacity * PAGE_SIZE, Allocator.Persistent);

		for(int i=this.pageCapacity-1; i >= 0; i--)
			this.freePages.Push(i);

		this.chunkMirror = new ChunkData[INITIAL_CHUNK_SLOTS];
		this.chunkBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, this.chunkMirror.Length, CHUNK_STRIDE);

		for(int i=this.chunkMirror.Length-1; i >= 0; i--)
			this.freeSlots.Push(i);

		this.visiblePages = new uint2[INITIAL_VISIBLE_PAGES];
		this.pageBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, this.visiblePages.Length, PAGE_ENTRY_STRIDE);

		this.visibleCapacity = INITIAL_VISIBLE_PAGES * PAGE_SIZE;
		this.visibleBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Append, this.visibleCapacity, VISIBLE_STRIDE);
		this.material.SetBuffer(VISIBLE_ID, this.visibleBuffer);

		this.argsBuffer = new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments, 1, GraphicsBuffer.IndirectDrawArgs.size);

		this.renderParams = new RenderParams(this.material);
		this.renderParams.layer = 8;
		this.renderParams.shadowCastingMode = ShadowCastingMode.Off;
		this.renderParams.receiveShadows = true;
		this.renderParams.motionVectorMode = MotionVectorGenerationMode.ForceNoMotion;
		this.renderParams.lightProbeUsage = LightProbeUsage.Off;
		this.renderParams.reflectionProbeUsage = ReflectionProbeUsage.Off;
	}

	public void SetFullbright(float fullbright){
		if(this.material != null)
			this.material.SetFloat(FULLBRIGHT_ID, fullbright);
	}

	/*
	Replaces the Foliage of a chunk with the instances written by its latest build (see ChunkBuildSlot.ApplyMeshes).
	All 8 horizontal neighbors of a built chunk are loaded, so the grass gradient of its corners is found here too
	*/
	public void Upload(Chunk chunk, NativeList<uint2> instances){
		Entry entry;
		int pagesNeeded, start, count, destination;
		NativeArray<uint2> source;

		if(this.material == null || this.isDisposed)
			return;

		if(instances.Length == 0){
			Remove(chunk.pos);
			return;
		}

		if(!this.entries.TryGetValue(chunk.pos, out entry)){
			entry = new Entry();
			entry.pos = chunk.pos;
			entry.slot = AllocateSlot();
			this.entries.Add(chunk.pos, entry);
		}

		WriteChunkData(entry, chunk);

		pagesNeeded = (instances.Length + PAGE_SIZE - 1) / PAGE_SIZE;

		while(entry.pages.Count > pagesNeeded){
			this.freePages.Push(entry.pages[entry.pages.Count-1]);
			entry.pages.RemoveAt(entry.pages.Count-1);
		}
		while(entry.pages.Count < pagesNeeded)
			entry.pages.Add(AllocatePage());

		source = instances.AsArray();
		entry.count = instances.Length;
		entry.minY = Chunk.chunkDepth;
		entry.maxY = 0;

		for(int i=0; i < source.Length; i++){
			int y = FoliageInstance.GetY(source[i]);

			if(y < entry.minY)
				entry.minY = y;
			if(y > entry.maxY)
				entry.maxY = y;
		}

		for(int i=0; i < pagesNeeded; i++){
			start = i * PAGE_SIZE;
			count = Mathf.Min(PAGE_SIZE, source.Length - start);
			destination = entry.pages[i] * PAGE_SIZE;

			NativeArray<uint2>.Copy(source, start, this.instanceMirror, destination, count);
			this.instanceBuffer.SetData(source, start, destination, count);
		}
	}

	// Removes the Foliage of a chunk, when it's unloaded or has no Foliage anymore
	public void Remove(ChunkPos pos){
		Entry entry;

		if(this.isDisposed || !this.entries.TryGetValue(pos, out entry))
			return;

		for(int i=0; i < entry.pages.Count; i++)
			this.freePages.Push(entry.pages[i]);

		this.freeSlots.Push(entry.slot);
		this.entries.Remove(pos);
	}

	// Culls and draws the Foliage of the frame. Must run after the floating origin was updated
	public void Render(){
		Camera camera;
		Vector3 cameraPosition, min, max, closest;
		Bounds bounds = new Bounds();
		float distance, distanceSquared, reach, padding;
		int originX, originZ;
		int pageCount = 0;
		int count;

		if(this.material == null || this.isDisposed || this.entries.Count == 0)
			return;

		distance = GetDistance();

		if(distance <= 0f)
			return;

		distanceSquared = distance * distance;
		camera = GetCamera();

		if(camera == null)
			return;

		cameraPosition = camera.transform.position;
		originX = WorldOrigin.GetOffsetX();
		originZ = WorldOrigin.GetOffsetZ();
		reach = GetReach();
		// The chunk box already covers half a voxel around the voxel centers
		padding = reach - 0.5f;

		GeometryUtility.CalculateFrustumPlanes(camera, this.planes);

		foreach(Entry entry in this.entries.Values){
			min = new Vector3(entry.pos.x * Chunk.chunkWidth - originX - 0.5f - padding, entry.pos.y * Chunk.chunkDepth + entry.minY - 0.5f, entry.pos.z * Chunk.chunkWidth - originZ - 0.5f - padding);
			max = new Vector3(min.x + Chunk.chunkWidth + 2f*padding, entry.pos.y * Chunk.chunkDepth + entry.maxY - 0.5f + QUAD_SIZE, min.z + Chunk.chunkWidth + 2f*padding);
			closest = Vector3.Max(min, Vector3.Min(cameraPosition, max));

			if((closest - cameraPosition).sqrMagnitude > distanceSquared)
				continue;

			bounds.SetMinMax(min, max);

			if(!GeometryUtility.TestPlanesAABB(this.planes, bounds))
				continue;

			for(int i=0; i < entry.pages.Count; i++){
				if(pageCount == this.visiblePages.Length)
					GrowVisiblePages();

				count = Mathf.Min(PAGE_SIZE, entry.count - i * PAGE_SIZE);
				this.visiblePages[pageCount] = new uint2((uint)entry.pages[i], (uint)entry.slot | ((uint)count << 16));
				pageCount++;
			}
		}

		if(pageCount == 0)
			return;

		pageCount = Mathf.Min(pageCount, MAX_DISPATCH_GROUPS);

		if(this.visibleCapacity < pageCount * PAGE_SIZE)
			GrowVisible(pageCount * PAGE_SIZE);

		this.pageBuffer.SetData(this.visiblePages, 0, 0, pageCount);

		for(int i=0; i < 6; i++)
			this.frustum[i] = new Vector4(this.planes[i].normal.x, this.planes[i].normal.y, this.planes[i].normal.z, this.planes[i].distance);

		this.compute.SetVector(CAMERA_ID, new Vector4(cameraPosition.x, cameraPosition.y, cameraPosition.z, distance));
		this.compute.SetVector(ORIGIN_ID, new Vector4(originX, 0f, originZ, 0f));
		this.compute.SetVector(SETTINGS_ID, new Vector4(THIN_START, FADE_START, QUAD_SIZE, reach));
		this.compute.SetVector(THINNING_ID, new Vector4(MIN_KEEP, 0f, 0f, 0f));
		this.compute.SetVectorArray(FRUSTUM_ID, this.frustum);
		this.compute.SetBuffer(this.cullKernel, INSTANCES_ID, this.instanceBuffer);
		this.compute.SetBuffer(this.cullKernel, CHUNKS_ID, this.chunkBuffer);
		this.compute.SetBuffer(this.cullKernel, PAGES_ID, this.pageBuffer);
		this.compute.SetBuffer(this.cullKernel, VISIBLE_ID, this.visibleBuffer);
		this.compute.SetBuffer(this.argsKernel, ARGS_ID, this.argsBuffer);

		this.visibleBuffer.SetCounterValue(0);
		this.compute.Dispatch(this.cullKernel, pageCount, 1, 1);
		GraphicsBuffer.CopyCount(this.visibleBuffer, this.argsBuffer, 0);
		this.compute.Dispatch(this.argsKernel, 1, 1, 1);

		this.renderParams.worldBounds = new Bounds(cameraPosition, Vector3.one * (distance + reach + QUAD_SIZE) * 2f);
		Graphics.RenderPrimitivesIndirect(this.renderParams, MeshTopology.Triangles, this.argsBuffer, 1, 0);
	}

	public void Dispose(){
		if(this.isDisposed)
			return;

		if(this.instanceBuffer != null)
			this.instanceBuffer.Release();
		if(this.chunkBuffer != null)
			this.chunkBuffer.Release();
		if(this.pageBuffer != null)
			this.pageBuffer.Release();
		if(this.visibleBuffer != null)
			this.visibleBuffer.Release();
		if(this.argsBuffer != null)
			this.argsBuffer.Release();
		if(this.instanceMirror.IsCreated)
			this.instanceMirror.Dispose();
		if(this.material != null)
			Object.Destroy(this.material);

		this.instanceBuffer = null;
		this.chunkBuffer = null;
		this.pageBuffer = null;
		this.visibleBuffer = null;
		this.argsBuffer = null;
		this.material = null;
		this.compute = null;
		this.loader = null;
		this.entries.Clear();
		this.isDisposed = true;
	}

	private Camera GetCamera(){
		if(this.loader.playerRaycast != null && this.loader.playerRaycast.playerCamera != null)
			return this.loader.playerRaycast.playerCamera;
		return Camera.main;
	}

	// Sets the distance from the "Foliage Distance" Video option: 0 is MIN_DISTANCE_SHARE and 100 is MAX_DISTANCE_SHARE of Render Distance * chunk width
	public void RefreshDistance(){
		if(this.material == null)
			return;

		float share = Mathf.Lerp(MIN_DISTANCE_SHARE, MAX_DISTANCE_SHARE, Configurations.foliageRenderDistance / 100f);

		this.material.SetFloat(RENDER_DISTANCE_ID, share * World.renderDistance * Chunk.chunkWidth);
	}

	private float GetDistance(){
		return this.material.GetFloat(RENDER_DISTANCE_ID);
	}

	// Farthest the quads of an instance reach sideways from its voxel center: half a quad, the root offset and the lean of the wind. Leaning only lowers the top
	private float GetReach(){
		float windHeight = Mathf.Max(this.material.GetFloat(WIND_HEIGHT_ID), MIN_WIND_HEIGHT);
		float lean = Mathf.Min(this.material.GetFloat(MAX_DISPLACEMENT_ID) * MAX_WIND_SWAY / windHeight, MAX_LEAN);

		return QUAD_SIZE * 0.5f + MAX_OFFSET * Mathf.Sqrt(2f) + lean;
	}

	// Writes the position and corner colors of a chunk in the chunk table
	private void WriteChunkData(Entry entry, Chunk chunk){
		ChunkData data = new ChunkData();
		ChunkPos pos = chunk.pos;
		ChunkPos neighbor;
		byte biome;
		int index = 0;

		for(int z=-1; z <= 1; z++){
			for(int x=-1; x <= 1; x++){
				neighbor = new ChunkPos(pos.x + x, pos.z + z, pos.y);
				biome = this.loader.Contains(neighbor) ? this.loader.Get(neighbor).biome : chunk.biome;

				BiomeLoader.GetGrassColors(biome, out this.cacheBaseColors[index], out this.cacheTipColors[index]);
				index++;
			}
		}

		data.origin = new int3(pos.x * Chunk.chunkWidth, pos.y * Chunk.chunkDepth, pos.z * Chunk.chunkWidth);
		data.baseCorners = new uint4(CornerColor(this.cacheBaseColors, 0, 0), CornerColor(this.cacheBaseColors, 1, 0), CornerColor(this.cacheBaseColors, 0, 1), CornerColor(this.cacheBaseColors, 1, 1));
		data.tipCorners = new uint4(CornerColor(this.cacheTipColors, 0, 0), CornerColor(this.cacheTipColors, 1, 0), CornerColor(this.cacheTipColors, 0, 1), CornerColor(this.cacheTipColors, 1, 1));

		this.chunkMirror[entry.slot] = data;
		this.chunkBuffer.SetData(this.chunkMirror, entry.slot, entry.slot, 1);
	}

	/*
	Color of a chunk corner: the average of the 4 chunks touching it, from the 3x3 colors around the chunk (index = (z+1)*3 + (x+1)).
	cornerX and cornerZ are 0 for the -x/-z side and 1 for the +x/+z side
	*/
	private uint CornerColor(Color[] colors, int cornerX, int cornerZ){
		Color sum = Color.clear;

		for(int z=cornerZ-1; z <= cornerZ; z++){
			for(int x=cornerX-1; x <= cornerX; x++){
				sum += colors[(z+1)*3 + (x+1)];
			}
		}

		return PackColor(sum * 0.25f);
	}

	private uint PackColor(Color color){
		Color32 c = color;

		return (uint)c.r | ((uint)c.g << 8) | ((uint)c.b << 16) | (255u << 24);
	}

	private int AllocateSlot(){
		if(this.freeSlots.Count == 0)
			GrowChunkTable();

		return this.freeSlots.Pop();
	}

	private int AllocatePage(){
		if(this.freePages.Count == 0)
			GrowPages();

		return this.freePages.Pop();
	}

	// Doubles the pages. Instances are copied from the mirror into the new buffer
	private void GrowPages(){
		int oldCapacity = this.pageCapacity;
		NativeArray<uint2> mirror = new NativeArray<uint2>(oldCapacity * 2 * PAGE_SIZE, Allocator.Persistent);

		NativeArray<uint2>.Copy(this.instanceMirror, mirror, this.instanceMirror.Length);
		this.instanceMirror.Dispose();
		this.instanceMirror = mirror;
		this.pageCapacity = oldCapacity * 2;

		this.instanceBuffer.Release();
		this.instanceBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, this.pageCapacity * PAGE_SIZE, INSTANCE_STRIDE);
		this.instanceBuffer.SetData(this.instanceMirror);

		for(int i=this.pageCapacity-1; i >= oldCapacity; i--)
			this.freePages.Push(i);
	}

	// Doubles the chunk table
	private void GrowChunkTable(){
		int oldCapacity = this.chunkMirror.Length;

		System.Array.Resize(ref this.chunkMirror, oldCapacity * 2);

		this.chunkBuffer.Release();
		this.chunkBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, this.chunkMirror.Length, CHUNK_STRIDE);
		this.chunkBuffer.SetData(this.chunkMirror);

		for(int i=this.chunkMirror.Length-1; i >= oldCapacity; i--)
			this.freeSlots.Push(i);
	}

	// Doubles the visible page list. Its entries are written again every frame
	private void GrowVisiblePages(){
		System.Array.Resize(ref this.visiblePages, this.visiblePages.Length * 2);

		this.pageBuffer.Release();
		this.pageBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, this.visiblePages.Length, PAGE_ENTRY_STRIDE);
	}

	// The visible list must fit every instance of the visible pages
	private void GrowVisible(int needed){
		while(this.visibleCapacity < needed)
			this.visibleCapacity *= 2;

		this.visibleBuffer.Release();
		this.visibleBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Append, this.visibleCapacity, VISIBLE_STRIDE);
		this.material.SetBuffer(VISIBLE_ID, this.visibleBuffer);
	}
}
