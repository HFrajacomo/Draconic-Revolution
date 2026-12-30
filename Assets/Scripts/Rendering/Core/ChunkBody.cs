using System;
using UnityEngine;
using UnityEngine.Rendering;
using Unity.Collections;
using Unity.Mathematics;
using Object = UnityEngine.Object;

/*
Everything of a client chunk that costs time to create and doesn't depend on its voxels: its GameObjects, components and meshes, and the memory
of its blocks, light and shadows. Bodies of unloaded chunks go to the ChunkPool and are used by the next chunks.
Whatever belongs to one chunk (flags, versions, HP, state) lives in Chunk, which is always a new object, so nothing of the old chunk can reach the new one
*/
public class ChunkBody{
	private static readonly int VOXEL_COUNT = Chunk.chunkWidth*Chunk.chunkWidth*Chunk.chunkDepth;

	// Debug Settings
	private static bool showHitbox = false;
	private MeshFilter hitboxFilter;

	// Block Chunk
	public GameObject obj;
	public MeshFilter meshFilter;
	public MeshRenderer meshRenderer;
	public MeshCollider meshCollider;

	// Decal Chunk
	public GameObject objDecal;
	public MeshFilter meshFilterDecal;
	public MeshRenderer meshRendererDecal;

	// Raycast Collider Chunk
	public GameObject objRaycast;
	public MeshCollider meshColliderRaycast;
	public int2[] raycastOwners = new int2[0]; // See Chunk.GetRaycastOwner

	// Rain Collider Chunk
	public GameObject objRain;
	public MeshCollider meshColliderRain;

	// Meshes. Collider meshes are double-buffered (see Chunk.GetBuildTargets)
	public Mesh mesh;
	public Mesh meshDecal;
	public Mesh[] meshCollision;
	public Mesh[] meshRaycast;
	public Mesh[] meshRain;
	public Mesh[] buildTargets;

	private ChunkRenderer renderer;

	// ShaderIndexes that the materials of the renderer are for, one bit each. They always match the submeshes of the mesh
	private int shaderMask = 0;

	// What can be seen through the chunk, from its latest build, and what is drawn of it (see ChunkVisibility)
	private ushort[] sightCells = new ushort[SightCells.COUNT];
	private bool hasSightCells = false;
	private ChunkSight sight = ChunkSight.SHOWN;

	// Voxel memory, created once the first chunk needs it
	private ushort[] blocks;
	private byte[] light;
	private byte[] shadow;


	public ChunkBody(ChunkRenderer renderer){
		this.renderer = renderer;
		this.obj = CreateObject(renderer, 8);
		this.objDecal = CreateObject(renderer, 0);
		this.objRaycast = CreateObject(renderer, 11);
		this.objRain = CreateObject(renderer, Chunk.RAIN_LAYER);

		this.meshFilter = this.obj.AddComponent<MeshFilter>();
		this.meshRenderer = this.obj.AddComponent<MeshRenderer>();
		this.meshRenderer.enabled = false;
		this.meshFilterDecal = this.objDecal.AddComponent<MeshFilter>();
		this.meshRendererDecal = this.objDecal.AddComponent<MeshRenderer>();
		this.meshRendererDecal.shadowCastingMode = ShadowCastingMode.Off;
		this.meshRendererDecal.sharedMaterial = renderer.decalMaterial;
		this.meshRendererDecal.enabled = false;

		this.meshCollider = CreateCollider(this.obj);
		this.meshColliderRaycast = CreateCollider(this.objRaycast);
		this.meshColliderRain = CreateCollider(this.objRain);

		this.mesh = new Mesh();
		this.meshDecal = new Mesh();
		this.meshCollision = new Mesh[]{new Mesh(), new Mesh()};
		this.meshRaycast = new Mesh[]{new Mesh(), new Mesh()};
		this.meshRain = new Mesh[]{new Mesh(), new Mesh()};
		this.buildTargets = new Mesh[WriteChunkMeshJob.MESH_COUNT];

		if(showHitbox){
			this.hitboxFilter = this.objRaycast.AddComponent<MeshFilter>();
			this.objRaycast.AddComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
		}
	}

	// Moves the body to the place of a chunk
	public void Place(ChunkPos pos){
		Vector3 position = WorldOrigin.ToUnity(pos.x * Chunk.chunkWidth, 0f, pos.z * Chunk.chunkWidth);

		this.obj.transform.position = position;
		this.objDecal.transform.position = position;
		this.objRaycast.transform.position = position;
		this.objRain.transform.position = position;

		// Names are only read in the Hierarchy, and every one of them is garbage
		#if UNITY_EDITOR
			string suffix = pos.x + ", " + pos.z + ", " + ((ChunkDepthID)pos.y).ToString()[0];

			this.obj.name = "Chunk " + suffix;
			this.objDecal.name = "Decals " + suffix;
			this.objRaycast.name = "RaycastCollider " + suffix;
			this.objRain.name = "RainCollider " + suffix;
		#endif
	}

	/*
	Shows the render meshes a build just wrote, and gives the terrain the materials of its submeshes.
	Renderers with nothing to draw stay off, or Unity would still handle them in every pass. They're also off until the first build, so a body
	that was moved never leaves motion vectors from its old place
	*/
	public void AttachRenderMeshes(int newShaderMask, bool hasDecals){
		if(this.shaderMask != newShaderMask && newShaderMask != 0){
			this.meshRenderer.sharedMaterials = this.renderer.GetChunkMaterials(newShaderMask);
			this.shaderMask = newShaderMask;
		}

		Attach(this.meshFilter, this.meshRenderer, this.mesh, newShaderMask != 0);
		Attach(this.meshFilterDecal, this.meshRendererDecal, this.meshDecal, hasDecals);
	}

	private static void Attach(MeshFilter filter, MeshRenderer meshRenderer, Mesh mesh, bool hasGeometry){
		if(filter.sharedMesh != mesh)
			filter.sharedMesh = mesh;
		if(meshRenderer.enabled != hasGeometry)
			meshRenderer.enabled = hasGeometry;
	}

	// True once a build was applied, even if it had nothing to draw
	public bool HasRenderMesh(){return this.meshFilter.sharedMesh == this.mesh;}

	public void SetSightCells(NativeArray<ushort> cells){
		cells.CopyTo(this.sightCells);
		this.hasSightCells = true;
	}

	// Null until a build was applied
	public ushort[] GetSightCells(){return this.hasSightCells ? this.sightCells : null;}
	public ChunkSight GetSight(){return this.sight;}

	// Apart from the enabled flag of the renderers, which tells if there is anything to show
	public void SetSight(ChunkSight newSight){
		if(this.sight == newSight)
			return;

		this.sight = newSight;
		ApplySight(this.meshRenderer, newSight);
		this.meshRendererDecal.forceRenderingOff = newSight != ChunkSight.SHOWN;
	}

	// For renderers that cast shadows
	public static void ApplySight(MeshRenderer renderer, ChunkSight sight){
		renderer.forceRenderingOff = sight == ChunkSight.HIDDEN;
		renderer.shadowCastingMode = sight == ChunkSight.SHADOW_ONLY ? ShadowCastingMode.ShadowsOnly : ShadowCastingMode.On;
	}

	// Shows the raycast mesh in use. Debug only
	public void ShowHitbox(Mesh raycastMesh){
		if(showHitbox)
			this.hitboxFilter.sharedMesh = raycastMesh;
	}

	// Blocks of the chunk, all of them air
	public ushort[] GetCleanBlocks(){
		if(this.blocks == null)
			this.blocks = new ushort[VOXEL_COUNT];
		else
			Array.Clear(this.blocks, 0, this.blocks.Length);

		return this.blocks;
	}

	// Light map with no light
	public byte[] GetCleanLight(){return GetCleanMap(ref this.light);}
	public byte[] GetCleanShadow(){return GetCleanMap(ref this.shadow);}

	// Empties the body, freeing the geometry of its chunk. No job may still be using its meshes
	public void Clear(){
		this.meshRenderer.enabled = false;
		this.meshRendererDecal.enabled = false;
		SetSight(ChunkSight.SHOWN);
		this.hasSightCells = false;
		this.meshFilter.sharedMesh = null;
		this.meshFilterDecal.sharedMesh = null;
		this.meshCollider.sharedMesh = null;
		this.meshColliderRaycast.sharedMesh = null;
		this.meshColliderRain.sharedMesh = null;
		ShowHitbox(null);

		this.mesh.Clear(false);
		this.meshDecal.Clear(false);

		for(int i=0; i < this.meshCollision.Length; i++){
			this.meshCollision[i].Clear(false);
			this.meshRaycast[i].Clear(false);
			this.meshRain[i].Clear(false);
		}
	}

	public void Destroy(){
		Object.Destroy(this.obj);
		Object.Destroy(this.objDecal);
		Object.Destroy(this.objRaycast);
		Object.Destroy(this.objRain);

		Object.Destroy(this.mesh);
		Object.Destroy(this.meshDecal);

		for(int i=0; i < this.meshCollision.Length; i++){
			Object.Destroy(this.meshCollision[i]);
			Object.Destroy(this.meshRaycast[i]);
			Object.Destroy(this.meshRain[i]);
		}

		this.blocks = null;
		this.light = null;
		this.shadow = null;
	}

	private static GameObject CreateObject(ChunkRenderer renderer, int layer){
		GameObject obj = new GameObject();

		obj.transform.SetParent(renderer.transform);
		obj.layer = layer;

		return obj;
	}

	private static MeshCollider CreateCollider(GameObject obj){
		MeshCollider collider = obj.AddComponent<MeshCollider>();

		collider.cookingOptions = Chunk.COLLIDER_COOKING_OPTIONS;

		return collider;
	}

	private static byte[] GetCleanMap(ref byte[] map){
		if(map == null)
			map = new byte[VOXEL_COUNT];
		else
			Array.Clear(map, 0, map.Length);

		return map;
	}
}
