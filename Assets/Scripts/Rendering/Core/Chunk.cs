using System;
using UnityEngine;
using Unity.Collections;
using Unity.Mathematics;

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
	public GameObject obj;
	public ChunkLoader loader;
	private ChunkBody body; // GameObjects, meshes and voxel memory of the chunk. Null in the Server
	private ChunkPool pool; // Where the body goes once the chunk is destroyed. Null in stages, which destroy it
	private FoliageRenderer stageFoliage; // Only in stages behind menus, which have no ChunkLoader (see GetFoliage)

	// Decal Chunk
	public GameObject objDecal;

	// Raycast Collider Chunk
	public MeshCollider meshColliderRaycast;
	public GameObject objRaycast;

	// Owners of the triangles of the Raycast Collider, sorted by triangle: x = first triangle of an Object, y = its voxel index.
	// Swapped in together with the Raycast Collider, so a triangle always maps to the Object it was built for. Kept in ChunkBody.raycastOwners
	private int raycastOwnerCount = 0;

	// Rain Collider Chunk: leaves and water surfaces, only collided by rain particles (RAIN_LAYER collides with no other layer)
	public GameObject objRain;
	public static readonly int RAIN_LAYER = 13;

	// Animated Objects of this chunk, referenced by their in-chunk position. Null until the chunk has one (Client only)
	public ChunkAnimatedObjects animated;

	// Anchor voxels of this chunk (see AnchorHandler). Null while it has none (Client only)
	public ChunkAnchors anchors;

	// Collider meshes are double-buffered: builds write into the mesh that isn't used by the MeshCollider,
	// so the current collision stays valid while the new one is cooked
	private int activeCollider = 0;

	// Snapshot id (see ChunkBuildSlot) of the build whose colliders are currently in use
	private int colliderSnapshot = 0;

	/*
	Only chunks near the player have colliders (see ChunkLoader.NeedsColliders). The collider meshes of the others are written but not cooked:
	they wait in the buffer that isn't used by the MeshColliders until the player gets close
	*/
	private bool hasColliders = false; // Also true when the chunk is all air and its MeshColliders are empty
	private bool hasDeferredColliders = false;
	private bool3 colliderMeshes; // Which of the deferred or used collider meshes have geometry: collision, raycast and rain
	private int deferredSnapshot = 0;

	// Build currently running for this chunk
	private ChunkBuildSlot buildSlot;

	// Deferred colliders currently being cooked
	private ColliderBakeSlot colliderSlot;

	// If the upper and lower chunks were part of the snapshot of the latest build (see ChunkBuildSlot)
	private bool builtWithTop = false;

	// Hashes of the light its neighbors copy into their build snapshots, from the last light calculation (see ChunkBorderLight)
	private uint[] borderLight = new uint[ChunkBorderLight.COUNT];
	private uint[] newBorderLight = new uint[ChunkBorderLight.COUNT];
	private bool hasBorderLight = false;
	private bool builtWithBottom = false;


	// pool is null for chunks that destroy their body, like the ones of stages
	public Chunk(ChunkPos pos, ChunkRenderer r, ChunkLoader loader, ChunkPool pool=null){
		this.pos = pos;
		this.renderer = r;
		this.loader = loader;
		this.pool = pool;

		this.body = pool != null ? pool.Rent() : new ChunkBody(r);
		this.body.Place(pos);
		this.obj = this.body.obj;
		this.objDecal = this.body.objDecal;
		this.objRaycast = this.body.objRaycast;
		this.objRain = this.body.objRain;
		this.meshColliderRaycast = this.body.meshColliderRaycast;

		this.data = new VoxelData(pos, this.body);
		this.metadata = new VoxelMetadata();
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

	// Also while its deferred colliders are cooked, since a build would write into their meshes
	public bool IsBuilding(){return this.buildSlot != null || this.colliderSlot != null;}
	public void SetColliderSlot(ColliderBakeSlot slot){this.colliderSlot = slot;}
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

		this.body.buildTargets[WriteChunkMeshJob.RENDER_MESH] = this.body.mesh;
		this.body.buildTargets[WriteChunkMeshJob.COLLIDER_MESH] = this.body.meshCollision[next];
		this.body.buildTargets[WriteChunkMeshJob.DECAL_MESH] = this.body.meshDecal;
		this.body.buildTargets[WriteChunkMeshJob.RAYCAST_MESH] = this.body.meshRaycast[next];
		this.body.buildTargets[WriteChunkMeshJob.RAIN_MESH] = this.body.meshRain[next];

		return this.body.buildTargets;
	}

	// Called once a build applied its render meshes
	public void AttachRenderMeshes(int shaderMask, bool hasDecals){this.body.AttachRenderMeshes(shaderMask, hasDecals);}

	// What can be seen through this chunk, and what is drawn of it (see ChunkVisibility)
	public void SetSightCells(NativeArray<ushort> cells){this.body.SetSightCells(cells);}
	public ushort[] GetSightCells(){return this.body != null ? this.body.GetSightCells() : null;}
	public ChunkSight GetSight(){return this.body != null ? this.body.GetSight() : ChunkSight.SHOWN;}

	public void SetSight(ChunkSight sight){
		if(this.body == null || this.body.GetSight() == sight)
			return;

		this.body.SetSight(sight);

		if(this.animated != null)
			this.animated.SetSight(sight);
	}

	// True once a build applied the render mesh of this chunk
	public bool HasRenderMesh(){
		return this.body != null && this.body.HasRenderMesh();
	}

	// True once the MeshColliders of this chunk are in place, so things can stand on it
	public bool HasColliders(){return this.hasColliders;}

	// True if its collider meshes are written and wait for the player to get close
	public bool HasDeferredColliders(){return this.hasDeferredColliders;}

	// Makes the MeshColliders use the meshes written by the last build, which must already be cooked
	public void SwapColliders(bool hasCollider, bool hasRaycast, bool hasRain){
		int next = 1 - this.activeCollider;

		this.body.meshCollider.sharedMesh = hasCollider ? this.body.meshCollision[next] : null;
		this.body.meshColliderRaycast.sharedMesh = hasRaycast ? this.body.meshRaycast[next] : null;
		this.body.meshColliderRain.sharedMesh = hasRain ? this.body.meshRain[next] : null;
		this.body.ShowHitbox(this.body.meshRaycast[next]);

		// Previous collider meshes are no longer referenced
		this.body.meshCollision[this.activeCollider].Clear();
		this.body.meshRaycast[this.activeCollider].Clear();
		this.body.meshRain[this.activeCollider].Clear();
		this.activeCollider = next;

		this.colliderMeshes = new bool3(hasCollider, hasRaycast, hasRain);
		this.hasColliders = true;
		this.hasDeferredColliders = false;
	}

	// Keeps the collider meshes of the last build without cooking them. Colliders of an older build are removed, since they no longer match the chunk
	public void DeferColliders(bool hasCollider, bool hasRaycast, bool hasRain, NativeList<int2> owners, int snapshot){
		RemoveColliders();
		SetRaycastOwners(owners);

		this.colliderMeshes = new bool3(hasCollider, hasRaycast, hasRain);
		this.deferredSnapshot = snapshot;
		this.hasDeferredColliders = true;
	}

	// Writes the ids of the deferred collider meshes that need to be cooked
	public void GetDeferredColliders(NativeArray<EntityId> output){
		int next = 1 - this.activeCollider;

		output[0] = this.colliderMeshes.x ? this.body.meshCollision[next].GetEntityId() : EntityId.None;
		output[1] = this.colliderMeshes.y ? this.body.meshRaycast[next].GetEntityId() : EntityId.None;
		output[2] = this.colliderMeshes.z ? this.body.meshRain[next].GetEntityId() : EntityId.None;
	}

	// Puts the deferred colliders in place, once they're cooked. Their raycast owners were already taken
	public void UseDeferredColliders(){
		SwapColliders(this.colliderMeshes.x, this.colliderMeshes.y, this.colliderMeshes.z);
		this.colliderSnapshot = this.deferredSnapshot;
	}

	// Takes the colliders of a chunk the player left behind, keeping their meshes in case the player comes back. Must not be used while it IsCooking()
	public void ReleaseColliders(){
		if(!this.hasColliders)
			return;

		RemoveColliders();

		// The buffer that was in use becomes the one that waits
		this.activeCollider = 1 - this.activeCollider;
		this.deferredSnapshot = this.colliderSnapshot;
		this.hasDeferredColliders = true;
	}

	// If collider meshes of this chunk are being cooked
	public bool IsCooking(){return this.colliderSlot != null || (this.buildSlot != null && this.buildSlot.IsBaking());}

	private void RemoveColliders(){
		this.body.meshCollider.sharedMesh = null;
		this.body.meshColliderRaycast.sharedMesh = null;
		this.body.meshColliderRain.sharedMesh = null;
		this.body.ShowHitbox(null);
		this.hasColliders = false;
	}

	// Takes the triangle owners of the Raycast Collider that was just swapped in (see ChunkBuildSlot.FinishBake)
	public void SetRaycastOwners(NativeList<int2> owners){
		if(this.body.raycastOwners.Length < owners.Length)
			this.body.raycastOwners = new int2[math.max(owners.Length, this.body.raycastOwners.Length * 2)];

		for(int i=0; i < owners.Length; i++)
			this.body.raycastOwners[i] = owners[i];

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

			if(this.body.raycastOwners[middle].x <= triangle){
				found = middle;
				low = middle + 1;
			}
			else{
				high = middle - 1;
			}
		}

		if(found < 0)
			return false;

		voxel = this.body.raycastOwners[found].y;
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
		// Jobs of a running build must finish before its meshes are cleared or destroyed
		if(this.buildSlot != null)
			this.buildSlot.Abort();
		if(this.colliderSlot != null)
			this.colliderSlot.Abort();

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

		if(this.data != null)
			this.data.Destroy();
		if(this.metadata != null)
			this.metadata.Destroy();

		this.data = null;
		this.metadata = null;

		if(this.body != null){
			if(this.pool != null)
				this.pool.Return(this.body);
			else
				this.body.Destroy();
		}

		// The body may already belong to another chunk
		this.body = null;
		this.pool = null;
		this.obj = null;
		this.objDecal = null;
		this.objRaycast = null;
		this.objRain = null;
		this.meshColliderRaycast = null;
		this.loader = null;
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
