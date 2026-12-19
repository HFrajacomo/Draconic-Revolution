using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

/*
Memory of one path search, reused by every search the PathScheduler gives it
	Arrays are persistent and only grow when a definition needs a bigger window or more nodes than the worker had so far
	generation goes up by 2 per search (see FindPathJob), so stamps never need clearing
*/
public class PathWorker{
	public NativeArray<ushort> snapshot;
	public NativeArray<float> g;
	public NativeArray<int> parent;
	public NativeArray<int> stamp;
	public NativeArray<int> heapNode;
	public NativeArray<float> heapCost;
	public NativeArray<int> chain;
	public NativeArray<int3> output;
	public NativeArray<int> result;

	public int generation = 0;
	private int cellCapacity = 0;
	private int nodeCapacity = 0;
	private bool allocated = false;

	// Running search
	public bool running;
	public JobHandle handle;
	public MobAI owner;
	public uint ownerIncarnation;
	public uint serial;
	public int3 origin;

	// Old copies of a node in the heap: a node is pushed at most once per neighbour
	private static readonly int HEAP_ENTRIES_PER_NODE = 8;


	public void EnsureCapacity(int cells, int nodes){
		if(!this.allocated){
			this.output = new NativeArray<int3>(EntityPath.CAPACITY, Allocator.Persistent);
			this.result = new NativeArray<int>(3, Allocator.Persistent);
			this.allocated = true;
		}

		if(cells > this.cellCapacity){
			DisposeCells();
			this.snapshot = new NativeArray<ushort>(cells, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
			this.g = new NativeArray<float>(cells, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
			this.parent = new NativeArray<int>(cells, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
			this.stamp = new NativeArray<int>(cells, Allocator.Persistent);
			this.cellCapacity = cells;
			this.generation = 0;
		}

		if(nodes > this.nodeCapacity){
			DisposeNodes();
			this.heapNode = new NativeArray<int>(nodes * HEAP_ENTRIES_PER_NODE + 16, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
			this.heapCost = new NativeArray<float>(nodes * HEAP_ENTRIES_PER_NODE + 16, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
			this.chain = new NativeArray<int>(nodes + 1, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
			this.nodeCapacity = nodes;
		}
	}

	// Generation of the next search. Before it could overflow, stamps are cleared
	public int NextGeneration(){
		if(this.generation > int.MaxValue - 8){
			for(int i=0; i < this.stamp.Length; i++)
				this.stamp[i] = 0;

			this.generation = 0;
		}

		this.generation += 2;
		return this.generation;
	}

	public void Dispose(){
		if(this.running){
			this.handle.Complete();
			this.running = false;
		}

		DisposeCells();
		DisposeNodes();

		if(this.allocated){
			this.output.Dispose();
			this.result.Dispose();
			this.allocated = false;
		}
	}

	private void DisposeCells(){
		if(this.cellCapacity == 0)
			return;

		this.snapshot.Dispose();
		this.g.Dispose();
		this.parent.Dispose();
		this.stamp.Dispose();
		this.cellCapacity = 0;
	}

	private void DisposeNodes(){
		if(this.nodeCapacity == 0)
			return;

		this.heapNode.Dispose();
		this.heapCost.Dispose();
		this.chain.Dispose();
		this.nodeCapacity = 0;
	}
}
