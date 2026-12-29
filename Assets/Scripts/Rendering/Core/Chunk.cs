using System;
using UnityEngine;
using UnityEngine.Rendering;
using Unity.Collections;
using Unity.Mathematics;
using Object = UnityEngine.Object;

public class Chunk
{
	// Chunk Settings
	public VoxelData data;
	public VoxelMetadata metadata;
	public static readonly int chunkWidth = 16;
	public static readonly int chunkDepth = 256;
	public static readonly int chunkMaxY = 3;
	public static float chunkWidthMult = 15.99f; 
	public ChunkPos pos;
	public byte biome; // Biome code: position in BIOME_LIST (see BiomeLoader)
	public float4 features;
	public string lastVisitedTime;

	// Server-side record of changed voxels, used to send only them to clients. Null in Clients
	public ChunkChangeSet changeSet;

	// Collider meshes are cooked in worker threads (BakeColliderJob) with the same options used by the MeshColliders
	public static readonly MeshColliderCookingOptions COLLIDER_COOKING_OPTIONS = MeshColliderCookingOptions.CookForFasterSimulation | MeshColliderCookingOptions.EnableMeshCleaning | MeshColliderCookingOptions.WeldColocatedVertices | MeshColliderCookingOptions.UseFastMidphase;

	// Debug Settings
	private static bool showHitbox = false;
	private MeshFilter hitboxFilter;

	// Draw Flags
	public bool drawMain = false;

	// Load Event Flags
	// Every request to run load events increments requestedLoadVersion. Builds keep collecting the load list
	// until a build sends a BATCHLOADBUD built on top of the latest request
	private int requestedLoadVersion = 0;
	private int sentLoadVersion = 0;


	/*
		Unity Settings
	*/
	// Block Chunks 
	public ChunkRenderer renderer;
	public MeshFilter meshFilter;
	public MeshCollider meshCollider;
	public GameObject obj;
	public ChunkLoader loader;
	private FoliageRenderer stageFoliage; // Only in stages behind menus, which have no ChunkLoader (see GetFoliage)

	// Decal Chunk
	public MeshFilter meshFilterDecal;
	public GameObject objDecal;

	// Raycast Collider Chunk
	public MeshCollider meshColliderRaycast;
	public GameObject objRaycast;

	// Owners of the triangles of the Raycast Collider, sorted by triangle: x = first triangle of an Object, y = its voxel index.
	// Swapped in together with the Raycast Collider, so a triangle always maps to the Object it was built for
	private int2[] raycastOwners = new int2[0];
	private int raycastOwnerCount = 0;

	// Rain Collider Chunk: leaves and water surfaces, only collided by rain particles (RAIN_LAYER collides with no other layer)
	public MeshCollider meshColliderRain;
	public GameObject objRain;
	public static readonly int RAIN_LAYER = 13;

	// Animated Objects of this chunk, referenced by their in-chunk position. Null until the chunk has one (Client only)
	public ChunkAnimatedObjects animated;

	// Anchor voxels of this chunk (see AnchorHandler). Null while it has none (Client only)
	public ChunkAnchors anchors;

	// Meshes
	// Collider meshes are double-buffered: builds write into the mesh that isn't used by the MeshCollider,
	// so the current collision stays valid while the new one is cooked
	private Mesh mesh;
	private Mesh meshDecal;
	private Mesh[] meshCollision;
	private Mesh[] meshRaycast;
	private Mesh[] meshRain;
	private int activeCollider = 0;
	private Mesh[] buildTargets;

	// Snapshot id (see ChunkBuildSlot) of the build whose colliders are currently in use
	private int colliderSnapshot = 0;

	// Build currently running for this chunk
	private ChunkBuildSlot buildSlot;

	// If the upper and lower chunks were part of the snapshot of the latest build (see ChunkBuildSlot)
	private bool builtWithTop = false;

	// Hashes of the light its neighbors copy into their build snapshots, from the last light calculation (see ChunkBorderLight)
	private uint[] borderLight = new uint[ChunkBorderLight.COUNT];
	private uint[] newBorderLight = new uint[ChunkBorderLight.COUNT];
	private bool hasBorderLight = false;
	private bool builtWithBottom = false;


	public Chunk(ChunkPos pos, ChunkRenderer r, ChunkLoader loader){
		this.pos = pos;
		this.renderer = r;
		this.loader = loader;

		// Game Object Settings
		this.obj = new GameObject();
		this.obj.name = "Chunk " + pos.x + ", " + pos.z + ", " + ((ChunkDepthID)pos.y).ToString()[0];
		this.obj.transform.SetParent(this.renderer.transform);
		this.obj.transform.position = WorldOrigin.ToUnity(pos.x * chunkWidth, 0f, pos.z * chunkWidth);
		this.objDecal = new GameObject();
		this.objDecal.name = "Decals " + pos.x + ", " + pos.z + ", " + ((ChunkDepthID)pos.y).ToString()[0];
		this.objDecal.transform.SetParent(this.renderer.transform);
		this.objDecal.transform.position = WorldOrigin.ToUnity(pos.x * chunkWidth, 0f, pos.z * chunkWidth);
		this.objRaycast = new GameObject();
		this.objRaycast.name = "RaycastCollider " + pos.x + ", " + pos.z + ", " + ((ChunkDepthID)pos.y).ToString()[0];
		this.objRaycast.transform.SetParent(this.renderer.transform);
		this.objRaycast.transform.position = WorldOrigin.ToUnity(pos.x * chunkWidth, 0f, pos.z * chunkWidth);
		this.objRaycast.layer = 11;
		this.objRain = new GameObject();
		this.objRain.name = "RainCollider " + pos.x + ", " + pos.z + ", " + ((ChunkDepthID)pos.y).ToString()[0];
		this.objRain.transform.SetParent(this.renderer.transform);
		this.objRain.transform.position = WorldOrigin.ToUnity(pos.x * chunkWidth, 0f, pos.z * chunkWidth);
		this.objRain.layer = RAIN_LAYER;

		this.data = new VoxelData(pos);
		this.metadata = new VoxelMetadata();

		this.meshFilter = this.obj.AddComponent<MeshFilter>();
		MeshRenderer msr = this.obj.AddComponent<MeshRenderer>() as MeshRenderer;
		this.meshCollider = this.obj.AddComponent<MeshCollider>();
		this.meshCollider.cookingOptions = COLLIDER_COOKING_OPTIONS;
		this.meshFilterDecal = this.objDecal.AddComponent<MeshFilter>();
		MeshRenderer msrDecal = this.objDecal.AddComponent<MeshRenderer>() as MeshRenderer;
		msrDecal.shadowCastingMode = ShadowCastingMode.Off;
		this.meshColliderRaycast = this.objRaycast.AddComponent<MeshCollider>() as MeshCollider;
		this.meshColliderRaycast.cookingOptions = COLLIDER_COOKING_OPTIONS;
		this.meshColliderRain = this.objRain.AddComponent<MeshCollider>();
		this.meshColliderRain.cookingOptions = COLLIDER_COOKING_OPTIONS;

		msr.sharedMaterials = this.renderer.GetChunkMaterials();
		msrDecal.material = this.renderer.decalMaterial;
		this.obj.layer = 8;

		// Mesh Initialization
		this.mesh = new Mesh();
		this.meshDecal = new Mesh();
		this.meshCollision = new Mesh[]{new Mesh(), new Mesh()};
		this.meshRaycast = new Mesh[]{new Mesh(), new Mesh()};
		this.meshRain = new Mesh[]{new Mesh(), new Mesh()};
		this.buildTargets = new Mesh[WriteChunkMeshJob.MESH_COUNT];

		if(showHitbox){
			this.hitboxFilter = this.objRaycast.AddComponent<MeshFilter>() as MeshFilter;
			this.objRaycast.AddComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
		}
	}

	// Dummy Chunk Generation
	// CANNOT BE USED TO DRAW, ONLY TO ADD ELEMENTS AND SAVE
	public Chunk(ChunkPos pos, bool server=false){
		this.biome = BiomeLoader.DEFAULT_BIOME;
		this.pos = pos;

		if(!server)
			this.data = new VoxelData(new ushort[Chunk.chunkWidth*Chunk.chunkDepth*Chunk.chunkWidth], pos);
		else
			this.data = new VoxelData();

		this.metadata = new VoxelMetadata();
	}

	// Makes the next drawn build send a BATCHLOADBUD, recreating VFX, SFX and lights of load event blocks
	public void RequestLoadEvents(){
		this.requestedLoadVersion++;
	}

	public int GetRequestedLoadVersion(){return this.requestedLoadVersion;}
	public int GetSentLoadVersion(){return this.sentLoadVersion;}

	// Sends the load events found by a build. loadVersion is the load request the build was made on top of
	public void SendLoadEvents(NativeList<int3> coords, int loadVersion){
		NetMessage message = new NetMessage(NetCode.BATCHLOADBUD);
		message.BatchLoadBUD(this.pos);

		for(int i=0; i < coords.Length; i++){
			message.AddBatchLoad(coords[i].x, coords[i].y, coords[i].z);
		}

		this.loader.client.Send(message);

		if(loadVersion > this.sentLoadVersion)
			this.sentLoadVersion = loadVersion;
	}

	// What draws the Foliage of this chunk: the ChunkLoader's, or the one of its stage (see MenuStage). Null if there is none
	public FoliageRenderer GetFoliage(){
		if(this.stageFoliage != null)
			return this.stageFoliage;

		return this.loader != null ? this.loader.foliage : null;
	}

	public void SetStageFoliage(FoliageRenderer foliage){this.stageFoliage = foliage;}

	public bool IsBuilding(){return this.buildSlot != null;}
	public void SetColliderSnapshot(int id){this.colliderSnapshot = id;}
	public int GetColliderSnapshot(){return this.colliderSnapshot;}
	public void SetBuildSlot(ChunkBuildSlot slot){this.buildSlot = slot;}

	public void SetVerticalSnapshot(bool hasTop, bool hasBottom){
		this.builtWithTop = hasTop;
		this.builtWithBottom = hasBottom;
	}

	// direction > 0 is the upper chunk, otherwise the lower chunk
	public bool HasVerticalSnapshot(int direction){
		return direction > 0 ? this.builtWithTop : this.builtWithBottom;
	}

	/*
	Parts of the border light that changed since the last light calculation, one bit per entry of ChunkBorderLight.NEIGHBORS.
	Always 0 after the first calculation, since neighbors built before it are rebuilt by their own paths
	*/
	public int UpdateBorderLight(){
		uint[] swap;
		int changed = 0;

		if(this.hasBorderLight){
			for(int i=0; i < this.borderLight.Length; i++){
				if(this.newBorderLight[i] != this.borderLight[i])
					changed |= 1 << i;
			}
		}

		swap = this.borderLight;
		this.borderLight = this.newBorderLight;
		this.newBorderLight = swap;
		this.hasBorderLight = true;

		return changed;
	}

	// Hashes of the light just calculated (HashBorderLightJob). UpdateBorderLight then compares them with the last ones
	public void SetNewBorderLight(NativeArray<uint> hashes){
		hashes.CopyTo(this.newBorderLight);
	}

	// Meshes a build writes into, in the order of WriteChunkMeshJob
	public Mesh[] GetBuildTargets(){
		int next = 1 - this.activeCollider;

		this.buildTargets[WriteChunkMeshJob.RENDER_MESH] = this.mesh;
		this.buildTargets[WriteChunkMeshJob.COLLIDER_MESH] = this.meshCollision[next];
		this.buildTargets[WriteChunkMeshJob.DECAL_MESH] = this.meshDecal;
		this.buildTargets[WriteChunkMeshJob.RAYCAST_MESH] = this.meshRaycast[next];
		this.buildTargets[WriteChunkMeshJob.RAIN_MESH] = this.meshRain[next];

		return this.buildTargets;
	}

	// Called once a build applied its render meshes
	public void AttachRenderMeshes(){
		if(this.meshFilter.sharedMesh != this.mesh)
			this.meshFilter.sharedMesh = this.mesh;
		if(this.meshFilterDecal.sharedMesh != this.meshDecal)
			this.meshFilterDecal.sharedMesh = this.meshDecal;
	}

	// True once a build applied the render mesh of this chunk
	public bool HasRenderMesh(){
		return this.meshFilter != null && this.meshFilter.sharedMesh == this.mesh;
	}

	// Makes the MeshColliders use the meshes written by the last build, which must already be cooked
	public void SwapColliders(bool hasCollider, bool hasRaycast, bool hasRain){
		int next = 1 - this.activeCollider;

		this.meshCollider.sharedMesh = hasCollider ? this.meshCollision[next] : null;
		this.meshColliderRaycast.sharedMesh = hasRaycast ? this.meshRaycast[next] : null;
		this.meshColliderRain.sharedMesh = hasRain ? this.meshRain[next] : null;

		if(showHitbox){
			this.hitboxFilter.sharedMesh = this.meshRaycast[next];
		}

		// Previous collider meshes are no longer referenced
		this.meshCollision[this.activeCollider].Clear();
		this.meshRaycast[this.activeCollider].Clear();
		this.meshRain[this.activeCollider].Clear();
		this.activeCollider = next;
	}

	// Takes the triangle owners of the Raycast Collider that was just swapped in (see ChunkBuildSlot.FinishBake)
	public void SetRaycastOwners(NativeList<int2> owners){
		if(this.raycastOwners.Length < owners.Length)
			this.raycastOwners = new int2[math.max(owners.Length, this.raycastOwners.Length * 2)];

		for(int i=0; i < owners.Length; i++)
			this.raycastOwners[i] = owners[i];

		this.raycastOwnerCount = owners.Length;
	}

	/*
	Finds the Object a triangle of the Raycast Collider belongs to (RaycastHit.triangleIndex), even when the part that was hit sticks out of its voxel.
	Returns false if the triangle has no owner
	*/
	public bool GetRaycastOwner(int triangle, out int x, out int y, out int z){
		int low = 0;
		int high = this.raycastOwnerCount - 1;
		int middle, found = -1, voxel;

		x = 0;
		y = 0;
		z = 0;

		if(triangle < 0)
			return false;

		// Last owner whose first triangle is at most the triangle
		while(low <= high){
			middle = (low + high) / 2;

			if(this.raycastOwners[middle].x <= triangle){
				found = middle;
				low = middle + 1;
			}
			else{
				high = middle - 1;
			}
		}

		if(found < 0)
			return false;

		voxel = this.raycastOwners[found].y;
		x = voxel / (chunkWidth * chunkDepth);
		y = (voxel / chunkWidth) % chunkDepth;
		z = voxel % chunkWidth;
		return true;
	}

	// Clone
	public Chunk Clone(){
		Chunk c = new Chunk(this.pos, this.renderer, this.loader);

		c.biome = this.biome;
		c.data = new VoxelData(this.data.GetData(), this.pos);
		c.metadata = new VoxelMetadata(this.metadata);

		return c;
	}

	public void Destroy(){
		// Jobs of a running build must finish before its meshes are destroyed
		if(this.buildSlot != null)
			this.buildSlot.Abort();

		if(this.animated != null){
			this.animated.Destroy();
			this.animated = null;
		}

		if(GetFoliage() != null)
			GetFoliage().Remove(this.pos);

		this.stageFoliage = null;

		if(this.loader != null && this.loader.anchors != null)
			this.loader.anchors.OnChunkRemoved(this.pos);

		this.anchors = null;

		GameObject.Destroy(this.obj);
		GameObject.Destroy(this.objDecal);
		GameObject.Destroy(this.objRaycast);
		GameObject.Destroy(this.objRain);
		this.obj = null;
		this.objDecal = null;
		this.objRaycast = null;
		this.objRain = null;

		Object.Destroy(this.mesh);
		Object.Destroy(this.meshDecal);

		if(this.meshCollision != null){
			for(int i=0; i < this.meshCollision.Length; i++){
				Object.Destroy(this.meshCollision[i]);
				Object.Destroy(this.meshRaycast[i]);
				Object.Destroy(this.meshRain[i]);
			}
		}

		this.meshFilter = null;
		this.meshCollider = null; 
		this.meshColliderRaycast = null;
		this.meshColliderRain = null;
		this.meshFilterDecal = null;
		this.hitboxFilter = null;
		this.loader = null;

		if(this.data != null)
			this.data.Destroy();
		if(this.metadata != null)
			this.metadata.Destroy();

		this.data = null;
		this.metadata = null;
		this.mesh = null;
		this.meshDecal = null;
		this.meshCollision = null;
		this.meshRaycast = null;
		this.buildTargets = null;
	}

	public void BuildOnVoxelData(VoxelData vd){
		this.data = vd;

		if(this.changeSet != null){
			vd.SetChangeSet(this.changeSet);
			this.changeSet.MarkAll();
		}
	}

	public void BuildVoxelMetadata(VoxelMetadata vm){
		this.metadata = vm;

		if(this.changeSet != null){
			vm.SetChangeSet(this.changeSet);
			this.changeSet.MarkAll();
		}
	}

	// Server-side: starts recording the voxels changed in this chunk, so only them are sent to clients
	public void EnableChangeTracking(){
		if(this.changeSet == null)
			this.changeSet = new ChunkChangeSet(this.pos);

		this.data.SetChangeSet(this.changeSet);
		this.metadata.SetChangeSet(this.changeSet);
	}

	// Server-side: the chunk may have changed without going through VoxelData or VoxelMetadata setters
	public void MarkChanged(){
		if(this.changeSet != null)
			this.changeSet.MarkVersion();
	}
}
