using System.Collections.Generic;
using System.Diagnostics;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

/*
Finds paths for walking entities without stopping the Server's main thread (see Game Details/Entity_AI.md)
	Requests wait in a FIFO queue, one per entity: a new request of the same entity replaces the old one (EntityPath.serial)
	At the end of every simulation tick, up to MAX_PATHS_PER_TICK requests copy a snapshot of the voxels around their entity and start a Burst FindPathJob
	At the start of the next tick the jobs are completed, their waypoints copied into EntityPath and the entities get PATH_READY or PATH_FAILED
	Results of entities that died, or that asked again or cancelled in the meantime, are thrown away
	Snapshots copy whole z rows of every chunk the window touches. Unloaded chunks and the space below the world are copied as walls (NavTables.WALL_CODE)
*/
public class PathScheduler{
	private struct PendingRequest{
		public MobAI ai;
		public uint incarnation;
		public uint serial;
	}

	public static readonly int MAX_PATHS_PER_TICK = 4;

	private Queue<PendingRequest> queue = new Queue<PendingRequest>();
	private PathWorker[] workers;
	private TerrainReader terrain;
	private Stopwatch stopwatch = new Stopwatch();

	// Statistics (Entities command)
	public int startedLastTick;
	public long totalPaths;
	public long totalFailed;
	public long totalNodes;
	public double totalSnapshotMilliseconds;


	public PathScheduler(TerrainReader terrain){
		this.terrain = terrain;
		this.workers = new PathWorker[MAX_PATHS_PER_TICK];

		for(int i=0; i < MAX_PATHS_PER_TICK; i++)
			this.workers[i] = new PathWorker();
	}

	public int GetQueueLength(){return this.queue.Count;}

	// Asks for a path from where the entity is to goal (a feet position). The entity's previous request is replaced
	public void Request(MobAI ai, Vector3 goal){
		EntityPath path = ai.path;

		path.serial++;
		path.status = PathStatus.PENDING;
		path.goal = goal;
		path.requestTick = ai.GetHandler().currentTick;

		if(path.queued)
			return;

		path.queued = true;
		this.queue.Enqueue(new PendingRequest{ai = ai, incarnation = ai.incarnation, serial = path.serial});
	}

	// Forgets the path and any request on its way
	public void Cancel(MobAI ai){
		ai.path.Clear();
	}

	// Start of a tick: delivers the paths found since the last tick
	public void Complete(){
		PathWorker worker;

		for(int i=0; i < this.workers.Length; i++){
			worker = this.workers[i];

			if(!worker.running)
				continue;

			worker.handle.Complete();
			worker.running = false;
			Deliver(worker);
			worker.owner = null;
		}
	}

	// End of a tick: starts the searches of the oldest requests
	public void Dispatch(){
		PendingRequest request;
		int started = 0;

		while(started < this.workers.Length && this.queue.Count > 0){
			request = this.queue.Dequeue();
			request.ai.path.queued = false;

			if(request.ai.markedForDelete || request.ai.incarnation != request.incarnation)
				continue;
			if(request.ai.path.status != PathStatus.PENDING)
				continue;

			Start(this.workers[started], request.ai);
			started++;
		}

		this.startedLastTick = started;

		if(started > 0)
			JobHandle.ScheduleBatchedJobs();
	}

	public void Dispose(){
		for(int i=0; i < this.workers.Length; i++)
			this.workers[i].Dispose();

		this.queue.Clear();
	}

	private void Start(PathWorker worker, MobAI ai){
		PathingProfile profile = ai.definition.pathing;
		int h = profile.searchRadiusHorizontal;
		int v = profile.searchRadiusVertical;
		int3 size = new int3(2*h + 1, 2*v + 1, 2*h + 1);
		int3 center = new int3(Cell(ai.position.x), Cell(ai.position.y + 0.01f), Cell(ai.position.z));
		int3 origin = center - new int3(h, v, h);
		Vector3 goal = ai.path.goal;
		int3 goalCell = new int3(Cell(goal.x), Cell(goal.y + 0.01f), Cell(goal.z)) - origin;
		int3 clamped = math.clamp(goalCell, new int3(1, 1, 1), size - 2);

		worker.EnsureCapacity(size.x * size.y * size.z, profile.maxSearchNodes);

		this.stopwatch.Restart();
		CopySnapshot(worker.snapshot, origin, size);
		this.stopwatch.Stop();
		this.totalSnapshotMilliseconds += this.stopwatch.Elapsed.TotalMilliseconds;

		FindPathJob job = new FindPathJob{
			snapshot = worker.snapshot,
			flags = profile.GetFlags(),
			moveCosts = VoxelMoveEffects.GetNativePathCosts(),
			g = worker.g,
			parent = worker.parent,
			stamp = worker.stamp,
			heapNode = worker.heapNode,
			heapCost = worker.heapCost,
			chain = worker.chain,
			output = worker.output,
			result = worker.result,
			size = size,
			start = new int3(h, v, h),
			goal = clamped,
			goalClamped = !math.all(clamped == goalCell),
			agentWidth = profile.agentWidth,
			agentHeight = profile.agentHeight,
			enterLiquids = profile.enterLiquids,
			liquidCost = profile.liquidCost,
			jumpHeight = profile.jumpHeight,
			fallHeight = profile.fallHeight,
			maxNodes = profile.maxSearchNodes,
			generation = worker.NextGeneration()
		};

		worker.owner = ai;
		worker.ownerIncarnation = ai.incarnation;
		worker.serial = ai.path.serial;
		worker.origin = origin;
		worker.handle = job.Schedule();
		worker.running = true;
	}

	private void Deliver(PathWorker worker){
		MobAI ai = worker.owner;
		EntityPath path;
		int status, count;
		int3 cell;

		if(ai == null || ai.markedForDelete || ai.incarnation != worker.ownerIncarnation)
			return;

		path = ai.path;

		if(path.serial != worker.serial)
			return;

		status = worker.result[0];
		count = worker.result[1];
		this.totalPaths++;
		this.totalNodes += worker.result[2];

		if(status == 0){
			this.totalFailed++;
			path.status = PathStatus.FAILED;
			path.count = 0;
			path.index = 0;
			ai.PostEvent(new EntityEvent(EntityEventType.PATH_FAILED));
			return;
		}

		for(int i=0; i < count; i++){
			cell = worker.output[i] + worker.origin;
			path.waypoints[i] = new Vector3(cell.x, cell.y - 0.5f, cell.z);
		}

		path.count = count;
		path.index = 0;
		path.status = status == 1 ? PathStatus.READY : PathStatus.PARTIAL;
		ai.PostEvent(new EntityEvent(EntityEventType.PATH_READY, status == 1 ? 1 : 0));
	}

	/*
	Copies the voxels of the window (origin, size) into the snapshot, chunk by chunk, one z row at a time
		Rows below the world are walls and rows above it are air. Rows of chunks that aren't loaded are walls
	*/
	private void CopySnapshot(NativeArray<ushort> snapshot, int3 origin, int3 size){
		int width = Chunk.chunkWidth;
		int depth = Chunk.chunkDepth;
		int worldHeight = TerrainReader.WORLD_HEIGHT;
		int minChunkX = TerrainReader.FloorDiv(origin.x, width);
		int maxChunkX = TerrainReader.FloorDiv(origin.x + size.x - 1, width);
		int minChunkZ = TerrainReader.FloorDiv(origin.z, width);
		int maxChunkZ = TerrainReader.FloorDiv(origin.z + size.z - 1, width);
		int minY = Mathf.Max(origin.y, 0);
		int maxY = Mathf.Min(origin.y + size.y - 1, worldHeight - 1);
		Chunk chunk;
		ChunkPos pos;
		ushort[] data;
		int x0, x1, z0, z1, y0, y1, run, dst, src;

		// Outside the world
		for(int y=0; y < size.y; y++){
			int wy = origin.y + y;

			if(wy >= 0 && wy < worldHeight)
				continue;

			ushort fill = wy < 0 ? NavTables.WALL_CODE : (ushort)0;

			for(int x=0; x < size.x; x++)
				Fill(snapshot, (x*size.y + y)*size.z, size.z, fill);
		}

		if(minY > maxY)
			return;

		for(int cx=minChunkX; cx <= maxChunkX; cx++){
			x0 = Mathf.Max(origin.x, cx*width);
			x1 = Mathf.Min(origin.x + size.x - 1, cx*width + width - 1);

			for(int cz=minChunkZ; cz <= maxChunkZ; cz++){
				z0 = Mathf.Max(origin.z, cz*width);
				z1 = Mathf.Min(origin.z + size.z - 1, cz*width + width - 1);
				run = z1 - z0 + 1;

				for(int layer=minY / depth; layer <= maxY / depth; layer++){
					y0 = Mathf.Max(minY, layer*depth);
					y1 = Mathf.Min(maxY, layer*depth + depth - 1);
					data = null;

					if(this.terrain.TryGetChunkAt(cx*width, layer*depth, cz*width, out chunk, out pos) && chunk.data != null)
						data = chunk.data.GetData();

					for(int x=x0; x <= x1; x++){
						for(int y=y0; y <= y1; y++){
							dst = ((x - origin.x)*size.y + (y - origin.y))*size.z + (z0 - origin.z);

							if(data == null){
								Fill(snapshot, dst, run, NavTables.WALL_CODE);
								continue;
							}

							src = (x - cx*width)*width*depth + (y - layer*depth)*width + (z0 - cz*width);
							NativeArray<ushort>.Copy(data, src, snapshot, dst, run);
						}
					}
				}
			}
		}
	}

	private static void Fill(NativeArray<ushort> array, int start, int length, ushort value){
		for(int i=0; i < length; i++)
			array[start + i] = value;
	}

	// Voxel that contains a coordinate. Voxels are centered on integers
	private static int Cell(float value){
		return Mathf.FloorToInt(value + 0.5f);
	}
}
