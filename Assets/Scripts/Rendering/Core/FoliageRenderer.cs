using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using Unity.Collections;
using Unity.Mathematics;

using Object = UnityEngine.Object;

/*
Client only. Draws every Foliage block (ShaderIndex.FOLIAGE, like grass blades) near the camera in a single indirect draw call,
and every Ground Cover block (ShaderIndex.GROUND_COVER, like sticks) in two more.

Chunk builds write their Foliage blocks as 8 byte instances (see FoliageInstance), uploaded here when the build is applied.
Instances of every chunk live in one GPU buffer split in pages of PAGE_SIZE, and each chunk with Foliage has an entry in the chunk table,
with its position and the grass gradient of its 4 corners.
Every frame, the chunks close enough and inside the camera frustum send their pages to FoliageCull.compute, which keeps the instances
inside the distance and the frustum, thins them out with the distance and appends them to the visible list.
The visible list is drawn by Foliage.shadergraph, which builds the crossed quads of every instance from the Vertex ID (no mesh).

Chunks only know their own biome, so the grass gradient is given per chunk corner, as the average of the 4 chunks touching it.
Every instance blends the 4 corners of its chunk, so the colors change smoothly through chunk and biome borders.

Ground Cover shares everything above: its instances are in the same pages, go through the same kernels and follow the same options. The kernels append it to visible lists of its own,
drawn by GroundCover.shadergraph: near the camera with the side walls of its texture (see GroundCoverMesh), and past GROUND_NEAR_DISTANCE only as its flat top.
Chunks count their Ground Cover, so its draws are skipped in frames without any

Instance positions are kept in absolute block coordinates and turned into Unity positions on the GPU, so floating origin shifts don't re-upload anything

Shadows ("Grass Shadows" Video option): the draw above never casts shadows. A second, shadow-only draw of its own does, for the light casting the shadows of the world
(the sun or the moon, see SkyLights.EnableShadow). Its instances come from the CullFoliageShadows kernel: the ones inside the first shadow cascade whose shadow can reach the camera frustum,
so blades just outside the view still cast into it, and its cost doesn't grow with the Foliage distance. It costs nothing while the option is off or no light casts shadows

The ChunkLoader has one for the world, and every stage behind the menus with Foliage has its own (see MenuStage). Whoever owns it gives it the chunks, the camera and the light
*/
public class FoliageRenderer{
	private static readonly string MATERIAL_RESPATH = "Materials/Foliage";
	private static readonly string GROUND_MATERIAL_RESPATH = "Materials/GroundCover";
	private static readonly string COMPUTE_RESPATH = "Compute/FoliageCull";
	private static readonly string CULL_KERNEL = "CullFoliage";
	private static readonly string SHADOW_KERNEL = "CullFoliageShadows";
	private static readonly string ARGS_KERNEL = "WriteArgs";

	// Must follow FoliageCull.compute and Foliage.hlsl
	public static readonly int PAGE_SIZE = 256;
	private static readonly int INSTANCE_STRIDE = sizeof(uint) * 2;
	private static readonly int CHUNK_STRIDE = sizeof(int) * 4 + sizeof(uint) * 8;
	private static readonly int PAGE_ENTRY_STRIDE = sizeof(uint) * 2;
	public static readonly int VISIBLE_STRIDE = sizeof(float) * 8;
	private static readonly int MAX_DISPATCH_GROUPS = 65535;
	// Three crossed quads. Must follow Foliage.hlsl
	private static readonly int GRASS_VERTICES = 18;

	private static readonly int INITIAL_PAGES = 512;
	private static readonly int INITIAL_CHUNK_SLOTS = 256;
	private static readonly int INITIAL_VISIBLE_PAGES = 64;
	private static readonly int INITIAL_VISIBLE_GROUND = 256;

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

	/*
	Shadows: blades cast shadows up to the end of the first (sharpest) shadow cascade, never past the Foliage distance, and their shadows dissolve from SHADOW_FADE_START of it
	(see GetShadowDistance). Farther cascades have texels too big for blades, and HDRP's slope-scaled depth bias, which detaches the shadow from the roots, grows with the texel.
	FALLBACK_SHADOW_DISTANCE is used until the camera has its volume settings.
	The shadow of a blade reaches at most the top of its quad divided by the sine of the light's elevation, capped at MAX_SHADOW_LENGTH, which only cuts
	the faint shadows of a sun on the horizon. Lights lower than MIN_SHADOW_ELEVATION (sine) cast no Foliage shadows
	*/
	private static readonly float FALLBACK_SHADOW_DISTANCE = 24f;
	private static readonly float SHADOW_FADE_START = 0.75f;
	private static readonly float MAX_SHADOW_LENGTH = 6f;
	private static readonly float MIN_SHADOW_ELEVATION = 0.01f;

	// Shape of the quads (see Foliage.hlsl): always a full voxel, with the root moved up to MAX_OFFSET from the voxel center on each axis,
	// and the top leaning at most MAX_LEAN with the wind. Wind of full strength sways _Wind_Height up to MAX_WIND_SWAY times _MaxDisplacement,
	// so the top leans that much divided by _Wind_Height (never below MIN_WIND_HEIGHT)
	private static readonly float QUAD_SIZE = 1f;
	private static readonly float MAX_OFFSET = 0.15f;
	private static readonly float MAX_LEAN = 0.9f;
	private static readonly float MAX_WIND_SWAY = 1.7f;
	private static readonly float MIN_WIND_HEIGHT = 0.05f;

	/*
	Ground Cover: up to GROUND_NEAR_DISTANCE (blocks) it's drawn with its walls, and past it only with its top.
	Its thickness shrinks from GROUND_SHRINK_START until it's GROUND_FLAT_THICKNESS at that distance, so losing the walls isn't seen.
	It never gets to 0, or it would flicker with the ground below
	*/
	private static readonly float GROUND_NEAR_DISTANCE = 32f;
	private static readonly float GROUND_SHRINK_START = 24f;
	private static readonly float GROUND_FLAT_THICKNESS = 0.02f;

	// Material properties read to size the culling volumes
	private static readonly int MAX_DISPLACEMENT_ID = Shader.PropertyToID("_MaxDisplacement");
	private static readonly int WIND_HEIGHT_ID = Shader.PropertyToID("_Wind_Height");

	// Material bindings
	private static readonly int VISIBLE_ID = Shader.PropertyToID("_VisibleFoliage");
	private static readonly int TEXTURE_ARRAY_ID = Shader.PropertyToID("_TextureArray");
	private static readonly int PBR_ARRAY_ID = Shader.PropertyToID("_PBRArray");
	private static readonly int GROUND_MESH_ID = Shader.PropertyToID("_GroundCoverMesh");
	private static readonly int GROUND_VERTICES_ID = Shader.PropertyToID("_Vertices_Per_Instance");

	// Compute bindings
	private static readonly int VISIBLE_GROUND_ID = Shader.PropertyToID("_VisibleGroundCover");
	private static readonly int VISIBLE_GROUND_FAR_ID = Shader.PropertyToID("_VisibleGroundCoverFar");
	private static readonly int GROUND_SETTINGS_ID = Shader.PropertyToID("_GroundCoverSettings");
	private static readonly int ARGS_VERTICES_ID = Shader.PropertyToID("_FoliageArgsVertices");
	private static readonly int INSTANCES_ID = Shader.PropertyToID("_FoliageInstances");
	private static readonly int CHUNKS_ID = Shader.PropertyToID("_FoliageChunks");
	private static readonly int PAGES_ID = Shader.PropertyToID("_FoliageVisiblePages");
	private static readonly int ARGS_ID = Shader.PropertyToID("_FoliageArgs");
	private static readonly int CAMERA_ID = Shader.PropertyToID("_FoliageCamera");
	private static readonly int ORIGIN_ID = Shader.PropertyToID("_FoliageOrigin");
	private static readonly int SETTINGS_ID = Shader.PropertyToID("_FoliageSettings");
	private static readonly int THINNING_ID = Shader.PropertyToID("_FoliageThinning");
	private static readonly int FRUSTUM_ID = Shader.PropertyToID("_FoliageFrustum");
	private static readonly int SHADOW_SETTINGS_ID = Shader.PropertyToID("_FoliageShadowSettings");
	private static readonly int LIGHT_ID = Shader.PropertyToID("_FoliageLight");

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
		public int groundCount; // How many of the instances are Ground Cover
		public int minY;
		public int maxY;
		public List<int> pages = new List<int>();
	}

	// The pages sent to a cull kernel every frame
	private class PageList{
		private uint2[] pages;
		private int pageCount;
		private int groundCount;
		private GraphicsBuffer pageBuffer;

		public PageList(){
			this.pages = new uint2[INITIAL_VISIBLE_PAGES];
			this.pageBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, this.pages.Length, PAGE_ENTRY_STRIDE);
		}

		public void Clear(){
			this.pageCount = 0;
			this.groundCount = 0;
		}

		public bool IsEmpty(){return this.pageCount == 0;}
		// Pages the kernel goes through, one thread group each
		public int GetGroups(){return Mathf.Min(this.pageCount, MAX_DISPATCH_GROUPS);}
		// Ground Cover instances in the pages
		public int GetGroundCount(){return this.groundCount;}

		// Adds every page of a chunk to the list
		public void AddPages(Entry entry){
			int count;

			for(int i=0; i < entry.pages.Count; i++){
				if(this.pageCount == this.pages.Length)
					GrowPages();

				count = Mathf.Min(PAGE_SIZE, entry.count - i * PAGE_SIZE);
				this.pages[this.pageCount] = new uint2((uint)entry.pages[i], (uint)entry.slot | ((uint)count << 16));
				this.pageCount++;
			}

			this.groundCount += entry.groundCount;
		}

		public void Bind(ComputeShader compute, int kernel){
			this.pageBuffer.SetData(this.pages, 0, 0, GetGroups());
			compute.SetBuffer(kernel, PAGES_ID, this.pageBuffer);
		}

		public void Release(){
			if(this.pageBuffer != null)
				this.pageBuffer.Release();

			this.pageBuffer = null;
		}

		// Doubles the page list. Its entries are written again every frame
		private void GrowPages(){
			System.Array.Resize(ref this.pages, this.pages.Length * 2);

			this.pageBuffer.Release();
			this.pageBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, this.pages.Length, PAGE_ENTRY_STRIDE);
		}
	}

	/*
	What one indirect draw needs every frame: the visible list a cull kernel appends to and the arguments of the draw.
	Each draw has its own material instance, which holds its visible list (buffers given through MaterialPropertyBlocks aren't bound in every pass, and DX12 skips draws with unbound buffers).
	Without a material nothing is drawn, but the kernels still have a list to append to
	*/
	private class DrawList{
		public Material material;
		private RenderParams renderParams;
		private GraphicsBuffer visibleBuffer;
		private int visibleCapacity;
		private GraphicsBuffer argsBuffer;
		private int verticesPerInstance;

		public DrawList(Material material, ShadowCastingMode shadowMode, int verticesPerInstance, int capacity){
			this.material = material;
			this.verticesPerInstance = verticesPerInstance;

			this.visibleCapacity = capacity;
			CreateVisibleBuffer();

			if(this.material == null)
				return;

			this.argsBuffer = new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments, 1, GraphicsBuffer.IndirectDrawArgs.size);

			this.renderParams = new RenderParams(this.material);
			this.renderParams.layer = 8;
			this.renderParams.shadowCastingMode = shadowMode;
			this.renderParams.receiveShadows = true;
			this.renderParams.motionVectorMode = MotionVectorGenerationMode.ForceNoMotion;
			this.renderParams.lightProbeUsage = LightProbeUsage.Off;
			this.renderParams.reflectionProbeUsage = ReflectionProbeUsage.Off;
		}

		// Empties the visible list and gives it to a cull kernel. It must fit every instance the kernel can append to it
		public void Bind(ComputeShader compute, int kernel, int bufferID, int maxInstances){
			if(this.visibleCapacity < maxInstances)
				GrowVisible(maxInstances);

			this.visibleBuffer.SetCounterValue(0);
			compute.SetBuffer(kernel, bufferID, this.visibleBuffer);
		}

		// Turns the amount of instances the kernel kept into the arguments of the draw, and draws them
		public void Draw(ComputeShader compute, int argsKernel, Bounds worldBounds){
			if(this.material == null)
				return;

			GraphicsBuffer.CopyCount(this.visibleBuffer, this.argsBuffer, 0);
			compute.SetInt(ARGS_VERTICES_ID, this.verticesPerInstance);
			compute.SetBuffer(argsKernel, ARGS_ID, this.argsBuffer);
			compute.Dispatch(argsKernel, 1, 1, 1);

			this.renderParams.worldBounds = worldBounds;
			Graphics.RenderPrimitivesIndirect(this.renderParams, MeshTopology.Triangles, this.argsBuffer, 1, 0);
		}

		public void Release(){
			if(this.visibleBuffer != null)
				this.visibleBuffer.Release();
			if(this.argsBuffer != null)
				this.argsBuffer.Release();
			if(this.material != null)
				Object.Destroy(this.material);

			this.visibleBuffer = null;
			this.argsBuffer = null;
			this.material = null;
		}

		private void GrowVisible(int needed){
			while(this.visibleCapacity < needed)
				this.visibleCapacity *= 2;

			this.visibleBuffer.Release();
			CreateVisibleBuffer();
		}

		private void CreateVisibleBuffer(){
			this.visibleBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Append, this.visibleCapacity, VISIBLE_STRIDE);

			if(this.material != null)
				this.material.SetBuffer(VISIBLE_ID, this.visibleBuffer);
		}
	}

	private IChunkProvider chunks;
	private Func<Camera> getCamera;
	private Func<Light> getShadowLight;
	private float fixedDistance;
	// Material of the main draw, which also holds the properties read to size the culling volumes
	private Material material;
	private ComputeShader compute;
	private int cullKernel;
	private int shadowKernel;
	private int argsKernel;
	private bool isDisposed = false;

	// Pages of the visible Foliage and of its shadow casters
	private PageList mainPages;
	private PageList shadowPages;

	// The visible Foliage and its shadow casters. Ground Cover has its own: with walls, only its top, and the shadow casters
	private DrawList mainList;
	private DrawList shadowList;
	private DrawList groundList;
	private DrawList groundFarList;
	private DrawList groundShadowList;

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
	private Plane[] planes = new Plane[6];
	private Vector4[] frustum = new Vector4[6];

	// Cache
	private Color[] cacheBaseColors = new Color[9];
	private Color[] cacheTipColors = new Color[9];


	/*
	getCamera gives the camera of the frame, and getShadowLight the light that casts the shadows of the world, or null while none does (see PickShadowLight).
	fixedDistance is the distance Foliage is drawn to, in blocks. 0 follows the "Foliage Distance" option
	*/
	public FoliageRenderer(IChunkProvider chunks, Func<Camera> getCamera, Func<Light> getShadowLight, float fixedDistance=0f){
		Material sharedMaterial = Resources.Load<Material>(MATERIAL_RESPATH);
		Material groundMaterial = Resources.Load<Material>(GROUND_MATERIAL_RESPATH);
		int visibleGrass = INITIAL_VISIBLE_PAGES * PAGE_SIZE;

		this.chunks = chunks;
		this.getCamera = getCamera;
		this.getShadowLight = getShadowLight;
		this.fixedDistance = fixedDistance;
		this.compute = Resources.Load<ComputeShader>(COMPUTE_RESPATH);

		if(sharedMaterial == null || this.compute == null){
			Debug.LogError($"[FoliageRenderer] Couldn't load the {MATERIAL_RESPATH} material or the {COMPUTE_RESPATH} compute shader. Foliage won't be drawn");
			this.compute = null;
			return;
		}

		if(groundMaterial == null)
			Debug.LogError($"[FoliageRenderer] Couldn't load the {GROUND_MATERIAL_RESPATH} material. Ground Cover (like sticks) won't be drawn");

		this.cullKernel = this.compute.FindKernel(CULL_KERNEL);
		this.shadowKernel = this.compute.FindKernel(SHADOW_KERNEL);
		this.argsKernel = this.compute.FindKernel(ARGS_KERNEL);

		this.material = CreateMaterial(sharedMaterial, ShaderIndex.FOLIAGE);
		this.mainPages = new PageList();
		this.shadowPages = new PageList();
		this.mainList = new DrawList(this.material, ShadowCastingMode.Off, GRASS_VERTICES, visibleGrass);
		this.shadowList = new DrawList(CreateMaterial(sharedMaterial, ShaderIndex.FOLIAGE), ShadowCastingMode.ShadowsOnly, GRASS_VERTICES, visibleGrass);
		this.groundList = CreateGroundList(groundMaterial, ShadowCastingMode.Off, GroundCoverMesh.GetFullVertices());
		this.groundFarList = CreateGroundList(groundMaterial, ShadowCastingMode.Off, GroundCoverMesh.GetTopVertices());
		this.groundShadowList = CreateGroundList(groundMaterial, ShadowCastingMode.ShadowsOnly, GroundCoverMesh.GetFullVertices());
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
	}

	// An instance of a material with the texture arrays of its blocks. Every draw has its own, since each one holds its visible list
	private Material CreateMaterial(Material sharedMaterial, ShaderIndex shader){
		Material instance = new Material(sharedMaterial);

		instance.SetTexture(TEXTURE_ARRAY_ID, VoxelLoader.GetTextureArray(shader));
		instance.SetTexture(PBR_ARRAY_ID, VoxelLoader.GetPBRArray(shader));
		return instance;
	}

	private DrawList CreateGroundList(Material sharedMaterial, ShadowCastingMode shadowMode, int verticesPerInstance){
		Material instance = null;

		if(sharedMaterial != null){
			instance = CreateMaterial(sharedMaterial, ShaderIndex.GROUND_COVER);
			instance.SetBuffer(GROUND_MESH_ID, GroundCoverMesh.GetBuffer());
			instance.SetFloat(GROUND_VERTICES_ID, verticesPerInstance);
		}

		return new DrawList(instance, shadowMode, verticesPerInstance, INITIAL_VISIBLE_GROUND);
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
		entry.groundCount = 0;
		entry.minY = Chunk.chunkDepth;
		entry.maxY = 0;

		for(int i=0; i < source.Length; i++){
			int y = FoliageInstance.GetY(source[i]);

			if(y < entry.minY)
				entry.minY = y;
			if(y > entry.maxY)
				entry.maxY = y;
			if(FoliageInstance.IsGroundCover(source[i]))
				entry.groundCount++;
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

	// Culls and draws the Foliage of the frame, and its shadows. Must run after the floating origin was updated
	public void Render(){
		Camera camera;
		Vector3 cameraPosition;
		float distance, reach;
		int originX, originZ;

		if(this.material == null || this.isDisposed || this.entries.Count == 0)
			return;

		distance = GetDistance();

		if(distance <= 0f)
			return;

		camera = this.getCamera();

		if(camera == null)
			return;

		cameraPosition = camera.transform.position;
		originX = WorldOrigin.GetOffsetX();
		originZ = WorldOrigin.GetOffsetZ();
		reach = GetReach();

		GeometryUtility.CalculateFrustumPlanes(camera, this.planes);

		for(int i=0; i < 6; i++)
			this.frustum[i] = new Vector4(this.planes[i].normal.x, this.planes[i].normal.y, this.planes[i].normal.z, this.planes[i].distance);

		// Settings and buffers shared by both cull kernels
		this.compute.SetVector(CAMERA_ID, new Vector4(cameraPosition.x, cameraPosition.y, cameraPosition.z, distance));
		this.compute.SetVector(ORIGIN_ID, new Vector4(originX, 0f, originZ, 0f));
		this.compute.SetVector(SETTINGS_ID, new Vector4(THIN_START, FADE_START, QUAD_SIZE, reach));
		this.compute.SetVector(THINNING_ID, new Vector4(MIN_KEEP, 0f, 0f, 0f));
		this.compute.SetVectorArray(FRUSTUM_ID, this.frustum);
		this.compute.SetVector(GROUND_SETTINGS_ID, new Vector4(GROUND_SHRINK_START, GROUND_NEAR_DISTANCE, GroundCoverMesh.THICKNESS, GROUND_FLAT_THICKNESS));
		this.compute.SetBuffer(this.cullKernel, INSTANCES_ID, this.instanceBuffer);
		this.compute.SetBuffer(this.cullKernel, CHUNKS_ID, this.chunkBuffer);
		this.compute.SetBuffer(this.shadowKernel, INSTANCES_ID, this.instanceBuffer);
		this.compute.SetBuffer(this.shadowKernel, CHUNKS_ID, this.chunkBuffer);

		RenderVisible(cameraPosition, originX, originZ, distance, reach);
		RenderShadows(camera, cameraPosition, originX, originZ, distance, reach);
	}

	// The Foliage inside the Foliage distance and the camera frustum
	private void RenderVisible(Vector3 cameraPosition, int originX, int originZ, float distance, float reach){
		Vector3 min, max;
		Bounds bounds = new Bounds();
		float distanceSquared = distance * distance;
		int groups;

		this.mainPages.Clear();

		foreach(Entry entry in this.entries.Values){
			GetChunkBox(entry, originX, originZ, reach, out min, out max);

			if(SquaredDistanceToBox(cameraPosition, min, max) > distanceSquared)
				continue;

			bounds.SetMinMax(min, max);

			if(!GeometryUtility.TestPlanesAABB(this.planes, bounds))
				continue;

			this.mainPages.AddPages(entry);
		}

		if(this.mainPages.IsEmpty())
			return;

		groups = this.mainPages.GetGroups();

		// Every list must be bound, even when there's nothing for it
		this.mainPages.Bind(this.compute, this.cullKernel);
		this.mainList.Bind(this.compute, this.cullKernel, VISIBLE_ID, groups * PAGE_SIZE);
		this.groundList.Bind(this.compute, this.cullKernel, VISIBLE_GROUND_ID, this.mainPages.GetGroundCount());
		this.groundFarList.Bind(this.compute, this.cullKernel, VISIBLE_GROUND_FAR_ID, this.mainPages.GetGroundCount());
		this.compute.Dispatch(this.cullKernel, groups, 1, 1);

		bounds = new Bounds(cameraPosition, Vector3.one * (distance + reach + QUAD_SIZE) * 2f);
		this.mainList.Draw(this.compute, this.argsKernel, bounds);

		if(this.mainPages.GetGroundCount() > 0){
			this.groundList.Draw(this.compute, this.argsKernel, bounds);
			this.groundFarList.Draw(this.compute, this.argsKernel, bounds);
		}
	}

	/*
	Shadow casters ("Grass Shadows" option): the Foliage inside the Foliage Shadow distance whose shadow can reach the camera frustum.
	A chunk is kept when its box, swept along the light as far as the longest shadow, touches the frustum. CullFoliageShadows does the same for each instance
	*/
	private void RenderShadows(Camera camera, Vector3 cameraPosition, int originX, int originZ, float distance, float reach){
		Vector3 direction, sweep, min, max;
		Bounds bounds = new Bounds();
		float shadowDistance, shadowLength;
		int groups;

		if(!Configurations.grassShadowsOn || !GetShadowDirection(out direction))
			return;

		shadowDistance = GetShadowDistance(camera, distance);
		shadowLength = Mathf.Min(QUAD_SIZE / -direction.y, MAX_SHADOW_LENGTH);
		sweep = direction * shadowLength;

		this.shadowPages.Clear();

		foreach(Entry entry in this.entries.Values){
			GetChunkBox(entry, originX, originZ, reach, out min, out max);

			if(SquaredDistanceToBox(cameraPosition, min, max) > shadowDistance * shadowDistance)
				continue;

			bounds.SetMinMax(Vector3.Min(min, min + sweep), Vector3.Max(max, max + sweep));

			if(!GeometryUtility.TestPlanesAABB(this.planes, bounds))
				continue;

			this.shadowPages.AddPages(entry);
		}

		if(this.shadowPages.IsEmpty())
			return;

		this.compute.SetVector(SHADOW_SETTINGS_ID, new Vector4(shadowDistance, SHADOW_FADE_START, 0f, 0f));
		this.compute.SetVector(LIGHT_ID, new Vector4(direction.x, direction.y, direction.z, shadowLength));

		groups = this.shadowPages.GetGroups();

		this.shadowPages.Bind(this.compute, this.shadowKernel);
		this.shadowList.Bind(this.compute, this.shadowKernel, VISIBLE_ID, groups * PAGE_SIZE);
		this.groundShadowList.Bind(this.compute, this.shadowKernel, VISIBLE_GROUND_ID, this.shadowPages.GetGroundCount());
		this.compute.Dispatch(this.shadowKernel, groups, 1, 1);

		bounds = new Bounds(cameraPosition, Vector3.one * (shadowDistance + reach + QUAD_SIZE) * 2f);
		this.shadowList.Draw(this.compute, this.argsKernel, bounds);

		if(this.shadowPages.GetGroundCount() > 0)
			this.groundShadowList.Draw(this.compute, this.argsKernel, bounds);
	}

	// The first of two lights that casts shadows, or null: the sun or the moon, whichever has its shadows on (see SkyLights.EnableShadow)
	public static Light PickShadowLight(Light first, Light second=null){
		if(CastsShadows(first))
			return first;

		return CastsShadows(second) ? second : null;
	}

	// Direction the light casting the shadows of the world travels. False when none casts shadows (caves, Core) or the light is too close to the horizon
	private bool GetShadowDirection(out Vector3 direction){
		Light light = this.getShadowLight();

		direction = Vector3.down;

		if(light == null)
			return false;

		direction = light.transform.forward;
		return direction.y < -MIN_SHADOW_ELEVATION;
	}

	/*
	Foliage Shadow distance: where the first shadow cascade ends (Shadows volume override of the camera: Max Distance * Split 1), never past the Foliage distance.
	Blades are only sharp enough to cast in that cascade, so following it keeps them there when the cascades are tuned
	*/
	private float GetShadowDistance(Camera camera, float distance){
		HDCamera hdCamera = HDCamera.GetOrCreate(camera);
		HDShadowSettings settings = hdCamera.volumeStack != null ? hdCamera.volumeStack.GetComponent<HDShadowSettings>() : null;
		float cascadeEnd = FALLBACK_SHADOW_DISTANCE;

		if(settings != null){
			cascadeEnd = settings.maxShadowDistance.value;

			if(settings.cascadeShadowSplitCount.value > 1)
				cascadeEnd *= settings.cascadeShadowSplit0.value;
		}

		return Mathf.Min(cascadeEnd, distance);
	}

	private static bool CastsShadows(Light light){
		return light != null && light.isActiveAndEnabled && light.shadows != LightShadows.None && light.intensity > 0f;
	}

	// Box (Unity space) of the Foliage of a chunk: from its lowest to its highest instance, widened by how far the quads reach sideways
	private static void GetChunkBox(Entry entry, int originX, int originZ, float reach, out Vector3 min, out Vector3 max){
		// The chunk box already covers half a voxel around the voxel centers
		float padding = reach - 0.5f;

		min = new Vector3(entry.pos.x * Chunk.chunkWidth - originX - 0.5f - padding, entry.pos.y * Chunk.chunkDepth + entry.minY - 0.5f, entry.pos.z * Chunk.chunkWidth - originZ - 0.5f - padding);
		max = new Vector3(min.x + Chunk.chunkWidth + 2f*padding, entry.pos.y * Chunk.chunkDepth + entry.maxY - 0.5f + QUAD_SIZE, min.z + Chunk.chunkWidth + 2f*padding);
	}

	private static float SquaredDistanceToBox(Vector3 point, Vector3 min, Vector3 max){
		Vector3 closest = Vector3.Max(min, Vector3.Min(point, max));

		return (closest - point).sqrMagnitude;
	}

	public void Dispose(){
		if(this.isDisposed)
			return;

		if(this.instanceBuffer != null)
			this.instanceBuffer.Release();
		if(this.chunkBuffer != null)
			this.chunkBuffer.Release();
		// All of these are created together
		if(this.mainList != null){
			this.mainPages.Release();
			this.shadowPages.Release();
			this.mainList.Release();
			this.shadowList.Release();
			this.groundList.Release();
			this.groundFarList.Release();
			this.groundShadowList.Release();
		}
		if(this.instanceMirror.IsCreated)
			this.instanceMirror.Dispose();

		this.instanceBuffer = null;
		this.chunkBuffer = null;
		this.mainPages = null;
		this.shadowPages = null;
		this.mainList = null;
		this.shadowList = null;
		this.groundList = null;
		this.groundFarList = null;
		this.groundShadowList = null;
		this.material = null;
		this.compute = null;
		this.chunks = null;
		this.getCamera = null;
		this.getShadowLight = null;
		this.entries.Clear();
		this.isDisposed = true;
	}

	// Sets the distance from the "Foliage Distance" Video option: 0 is MIN_DISTANCE_SHARE and 100 is MAX_DISTANCE_SHARE of Render Distance * chunk width
	public void RefreshDistance(){
		if(this.material == null)
			return;

		float share = Mathf.Lerp(MIN_DISTANCE_SHARE, MAX_DISTANCE_SHARE, Configurations.foliageRenderDistance / 100f);
		float distance = this.fixedDistance > 0f ? this.fixedDistance : share * World.renderDistance * Chunk.chunkWidth;

		this.material.SetFloat(RENDER_DISTANCE_ID, distance);

		if(this.shadowList != null)
			this.shadowList.material.SetFloat(RENDER_DISTANCE_ID, distance);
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
				biome = this.chunks.Contains(neighbor) ? this.chunks.Get(neighbor).biome : chunk.biome;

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
}
