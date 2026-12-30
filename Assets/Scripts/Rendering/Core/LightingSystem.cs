using System.Collections.Generic;
using System.Diagnostics;
using Unity.Collections;
using Unity.Jobs;

/*
Calculates the light of loaded chunks in worker threads, nearest to the player first.
Every chunk has at most one calculation queued or running. Chunk data is read when a calculation starts and written back once it ends.
Anything that needs the light of a chunk right away calls EnsureLit, which finishes its calculation in the main thread.
Starting and finishing calculations copies chunk data in the main thread, so Update stops once its time budget is spent. EnsureLit and RecalcNow have no
budget, so changes the player makes are lit at once

Direct sunlight enters a chunk through the columns where it leaves the bottom of the chunk above (its SunExitMask).
The last mask of every lit chunk position is kept, even after the chunk is unloaded, so chunks whose upper layer isn't loaded
still know where sunlight comes from. Positions that were never lit count as closed: natural terrain never lets sunlight through
the bottom of a chunk, only shafts dug through it do, and those are found once the chunk above is lit.
Chunks always use the kept mask of the chunk above, and the chunk below is calculated again whenever a kept mask changes
*/
public class LightingSystem{
	private ChunkLoader loader;
	private LightSlot[] slots;
	private ChunkPriorityQueue queue = new ChunkPriorityQueue(DistanceMetric.EDGE_LIMITING, edgeLimit:World.renderDistance);
	private Dictionary<ChunkPos, LightSlot> running = new Dictionary<ChunkPos, LightSlot>();
	private HashSet<ChunkPos> rerun = new HashSet<ChunkPos>(); // Running chunks requested again, which are calculated again once done
	private Dictionary<ChunkPos, SunExitMask> sunExits = new Dictionary<ChunkPos, SunExitMask>(); // Last known SunExitMask of every lit chunk position
	private HashSet<ChunkPos> waitingAbove = new HashSet<ChunkPos>(); // Chunks popped in this Update that wait for the light of the chunk above
	private NativeArray<uint> borderLight; // Result of the HashBorderLightJob of calculations made in the main thread
	private Stopwatch budgetStopwatch = new Stopwatch();
	private int firstSlot = 0; // Slot every Update starts from. It changes every time, so the budget never leaves the same slots waiting


	// slotCount is the amount of light calculations running at the same time
	public LightingSystem(ChunkLoader loader, int slotCount){
		this.loader = loader;
		this.slots = new LightSlot[slotCount];

		for(int i=0; i < this.slots.Length; i++)
			this.slots[i] = new LightSlot();

		this.borderLight = new NativeArray<uint>(ChunkBorderLight.COUNT, Allocator.Persistent);
	}

	public void SetPlayerPosition(ChunkPos pos){
		this.queue.SetPlayerPosition(pos);
	}

	// Render Distance changed
	public void SetEdgeLimit(int limit){
		this.queue.SetEdgeLimit(limit);
	}

	// Queues the light calculation of a chunk
	public void Enqueue(ChunkPos pos){
		if(this.running.ContainsKey(pos)){
			this.rerun.Add(pos);
			return;
		}

		this.queue.Add(pos);
	}

	// True if the chunk has no light calculation queued or running
	public bool IsLit(ChunkPos pos){
		return !this.queue.Contains(pos) && !this.running.ContainsKey(pos) && !this.rerun.Contains(pos);
	}

	// Columns where direct sunlight enters the top of a chunk. The top layer is under the open sky, and the others only get it through shafts
	public SunExitMask GetSkyFromAbove(ChunkPos pos){
		SunExitMask mask;

		if(pos.y >= Chunk.chunkMaxY)
			return SunExitMask.ALL;
		if(this.sunExits.TryGetValue(new ChunkPos(pos.x, pos.z, pos.y+1), out mask))
			return mask;

		return SunExitMask.NONE;
	}

	// Applies finished calculations and starts queued ones, until the time budget is spent (at least one of each per call)
	public void Update(){
		long budget = (long)(Constants.CLIENT_LIGHT_BUDGET_MS * Stopwatch.Frequency / 1000f);
		bool finishedAny = false;
		bool startedAny = false;
		LightSlot slot;
		ChunkPos pos;

		this.budgetStopwatch.Restart();
		this.firstSlot = (this.firstSlot + 1) % this.slots.Length;

		for(int i=0; i < this.slots.Length; i++){
			slot = this.slots[(this.firstSlot + i) % this.slots.Length];

			if(!slot.IsBusy() || !slot.IsDone())
				continue;
			if(finishedAny && this.budgetStopwatch.ElapsedTicks >= budget)
				break;

			Finish(slot);
			finishedAny = true;
		}

		for(int i=0; i < this.slots.Length; i++){
			slot = this.slots[(this.firstSlot + i) % this.slots.Length];

			if(slot.IsBusy())
				continue;
			if(startedAny && this.budgetStopwatch.ElapsedTicks >= budget)
				break;

			while(this.queue.GetSize() > 0){
				pos = this.queue.Pop();

				// The chunk above is lit first, since this one needs to know where its sunlight comes from
				if(IsAboveUnlit(pos)){
					this.waitingAbove.Add(pos);
					continue;
				}

				if(slot.Start(pos, GetSkyFromAbove(pos), this.loader)){
					this.running.Add(pos, slot);
					startedAny = true;
					break;
				}
			}

			if(this.queue.GetSize() == 0)
				break;
		}

		foreach(ChunkPos waiting in this.waitingAbove)
			this.queue.Add(waiting);

		this.waitingAbove.Clear();

		JobHandle.ScheduleBatchedJobs();
	}

	// Makes sure the light of a chunk is calculated, finishing it in the main thread if needed
	public void EnsureLit(ChunkPos pos){
		LightSlot slot;

		if(this.running.TryGetValue(pos, out slot)){
			slot.Complete();
			Finish(slot);
		}

		if(this.queue.Contains(pos)){
			this.queue.Remove(pos);
			CalculateNow(pos);
		}
	}

	// Calculates the light of a chunk right away, discarding queued or running calculations of it
	public void RecalcNow(ChunkPos pos){
		LightSlot slot;

		if(this.running.TryGetValue(pos, out slot)){
			slot.Complete();
			this.running.Remove(pos);
			slot.Release();
		}

		this.rerun.Remove(pos);
		this.queue.Remove(pos);

		CalculateNow(pos);
	}

	// Forgets the light calculation of an unloaded chunk. Its SunExitMask is kept for the chunk below
	public void Cancel(ChunkPos pos){
		LightSlot slot;

		this.queue.Remove(pos);
		this.rerun.Remove(pos);

		if(this.running.TryGetValue(pos, out slot)){
			slot.Complete();
			this.running.Remove(pos);
			slot.Release();
		}
	}

	// Discards every queued and running calculation
	public void Clear(){
		for(int i=0; i < this.slots.Length; i++){
			if(!this.slots[i].IsBusy())
				continue;

			this.slots[i].Complete();
			this.slots[i].Release();
		}

		this.queue.Clear();
		this.running.Clear();
		this.rerun.Clear();
	}

	public void Dispose(){
		Clear();
		this.sunExits.Clear();

		for(int i=0; i < this.slots.Length; i++)
			this.slots[i].Dispose();

		if(this.borderLight.IsCreated)
			this.borderLight.Dispose();
	}

	private void Finish(LightSlot slot){
		ChunkPos pos = slot.pos;
		bool applied = slot.ApplyResults(this.loader);

		this.running.Remove(pos);
		slot.Release();

		// Requested again while running, so its data may have changed
		if(this.rerun.Remove(pos)){
			this.queue.Add(pos);
			return;
		}

		if(applied)
			OnLit(pos);
	}

	private void CalculateNow(ChunkPos pos){
		if(!this.loader.Contains(pos))
			return;

		Chunk c = this.loader.Get(pos);
		c.data.CalculateLightMap(c.metadata);

		PinnedArray<byte> lightMap = PinnedArray<byte>.Pin(c.data.GetLightMap());

		new HashBorderLightJob{
			light = lightMap.array,
			hashes = this.borderLight
		}.Run();

		lightMap.Release();
		c.SetNewBorderLight(this.borderLight);

		OnLit(pos);
	}

	private void OnLit(ChunkPos pos){
		UpdateSunExit(pos);
		this.loader.OnLightReady(pos);
	}

	// Chunks waiting for the chunk above in this Update count as unlit too, since they were popped from the queue
	private bool IsAboveUnlit(ChunkPos pos){
		ChunkPos up = new ChunkPos(pos.x, pos.z, pos.y+1);

		return pos.y < Chunk.chunkMaxY && this.loader.Contains(up) && (!IsLit(up) || this.waitingAbove.Contains(up));
	}

	// Keeps where direct sunlight leaves the bottom of a lit chunk. If it changed, the chunk below is calculated again
	private void UpdateSunExit(ChunkPos pos){
		SunExitMask mask, previous;
		ChunkPos down;
		byte[] shadowMap;

		if(pos.y == 0 || !this.loader.Contains(pos))
			return;

		shadowMap = this.loader.Get(pos).data.GetShadowMap();

		if(shadowMap == null)
			return;

		mask = SunExitMask.FromShadowMap(shadowMap);

		// Without a kept mask, the chunk below was lit as closed (see GetSkyFromAbove)
		if(!this.sunExits.TryGetValue(pos, out previous))
			previous = SunExitMask.NONE;

		if(mask == previous)
			return;

		this.sunExits[pos] = mask;
		down = new ChunkPos(pos.x, pos.z, pos.y-1);

		if(!this.loader.Contains(down))
			return;

		// Queued calculations read the new mask once they start
		if(this.running.ContainsKey(down))
			this.rerun.Add(down);
		else if(!this.queue.Contains(down))
			this.loader.AddToUpdate(down);
	}
}
