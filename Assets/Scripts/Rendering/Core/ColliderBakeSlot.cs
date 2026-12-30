using UnityEngine;
using Unity.Collections;
using Unity.Jobs;

/*
Cooks the colliders of a chunk that was built while it was far from the player (see Chunk.DeferColliders), once the player gets close.
Their meshes were already written by the build, so nothing is built again
*/
public class ColliderBakeSlot{
	private Chunk chunk;
	private NativeArray<EntityId> bakeIDs;
	private JobHandle handle;
	private bool isDisposed = false;


	public ColliderBakeSlot(){
		this.bakeIDs = new NativeArray<EntityId>(3, Allocator.Persistent);
	}

	public bool IsFree(){return this.chunk == null;}
	public bool IsDone(){return this.chunk != null && this.handle.IsCompleted;}
	public Chunk GetChunk(){return this.chunk;}

	// The chunk must have deferred colliders and no build running
	public void Schedule(Chunk target){
		this.chunk = target;
		target.GetDeferredColliders(this.bakeIDs);

		BakeColliderJob bcJob = new BakeColliderJob{
			meshIDs = this.bakeIDs,
			cookingOptions = Chunk.COLLIDER_COOKING_OPTIONS
		};

		this.handle = bcJob.Schedule(this.bakeIDs.Length, 1);
		target.SetColliderSlot(this);
	}

	// Gives the chunk its colliders and frees the slot. Must only be called when IsDone()
	public void Finish(){
		this.handle.Complete();
		this.chunk.UseDeferredColliders();
		Release();
	}

	// Waits for the running job and frees the slot
	public void Abort(){
		this.handle.Complete();
		Release();
	}

	public void Dispose(){
		if(this.isDisposed)
			return;

		Abort();
		this.bakeIDs.Dispose();
		this.isDisposed = true;
	}

	private void Release(){
		if(this.chunk != null)
			this.chunk.SetColliderSlot(null);

		this.chunk = null;
		this.handle = default(JobHandle);
	}
}
