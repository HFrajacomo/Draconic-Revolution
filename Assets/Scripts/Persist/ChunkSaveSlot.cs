using System;
using System.Runtime.InteropServices;
using Unity.Collections;
using Unity.Jobs;
using Unity.Jobs.LowLevel.Unsafe;

/*
Compresses the save of one chunk in worker threads (see RegionFileHandler and Game Details/World_Save.md):
	Start (main thread): copies the blocks, HP and States of the chunk, and its header data
	Jobs: CompressRunsJob for each of the three arrays, then DeflateSaveJob puts them together and deflates them
	The main thread then writes the result to the Region File
The jobs only use the buffers of the slot, never the chunk, so the chunk can change or be unloaded while they run
*/
public class ChunkSaveSlot{
	private static readonly int VOXEL_COUNT = Chunk.chunkWidth*Chunk.chunkDepth*Chunk.chunkWidth;

	// Copy of the chunk
	private ChunkPos pos;
	private byte biome;
	private byte[] time = new byte[7];
	private NativeArray<ushort> blocks;
	private NativeArray<ushort> hp;
	private NativeArray<ushort> state;

	// Runs of each array
	private NativeArray<byte> blockOutput;
	private NativeArray<byte> hpOutput;
	private NativeArray<byte> stateOutput;
	private NativeArray<ushort> blockLookup; // See CompressRunsJob.lookup
	private NativeArray<ushort> hpLookup;
	private NativeArray<ushort> stateLookup;
	private NativeArray<int> blockWritten;
	private NativeArray<int> hpWritten;
	private NativeArray<int> stateWritten;

	// Written by the DeflateSaveJob
	private byte[] data = new byte[16*1024]; // Runs of the three arrays. Grows if needed
	private byte[] deflatedData = new byte[16*1024]; // The same data deflated. Grows if needed
	private int deflatedSize;
	private bool isGathered; // If data has the runs of this save
	private ChunkDeflater deflater = new ChunkDeflater();

	private JobHandle handle;
	private GCHandle self; // Lets the DeflateSaveJob reach the managed buffers
	private bool isBusy = false;
	private bool isDisposed = false;


	public ChunkSaveSlot(){
		this.blocks = new NativeArray<ushort>(VOXEL_COUNT, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
		this.hp = new NativeArray<ushort>(VOXEL_COUNT, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
		this.state = new NativeArray<ushort>(VOXEL_COUNT, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
		this.blockOutput = new NativeArray<byte>(Compression.MAX_COMPRESSED_SIZE, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
		this.hpOutput = new NativeArray<byte>(Compression.MAX_COMPRESSED_SIZE, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
		this.stateOutput = new NativeArray<byte>(Compression.MAX_COMPRESSED_SIZE, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
		this.blockLookup = new NativeArray<ushort>(ushort.MaxValue + 1, Allocator.Persistent);
		this.hpLookup = new NativeArray<ushort>(ushort.MaxValue + 1, Allocator.Persistent);
		this.stateLookup = new NativeArray<ushort>(ushort.MaxValue + 1, Allocator.Persistent);
		this.blockWritten = new NativeArray<int>(1, Allocator.Persistent);
		this.hpWritten = new NativeArray<int>(1, Allocator.Persistent);
		this.stateWritten = new NativeArray<int>(1, Allocator.Persistent);
		this.self = GCHandle.Alloc(this);
	}

	public bool IsBusy(){return this.isBusy;}
	// Without job workers, jobs only run when the main thread waits for them
	public bool IsDone(){return this.isBusy && (this.handle.IsCompleted || JobsUtility.JobWorkerCount == 0);}
	public ChunkPos GetPos(){return this.pos;}
	public byte[] GetTime(){return this.time;}

	// Copies a chunk and starts compressing it. The slot must not be busy. time is copied too
	public void Start(Chunk c, byte[] time){
		this.pos = c.pos;
		this.biome = c.biome;
		Array.Copy(time, 0, this.time, 0, this.time.Length);

		// Uniform metadata is expanded into the slot instead of the chunk
		this.blocks.CopyFrom(c.data.GetData());
		c.metadata.CopyHPTo(this.hp);
		c.metadata.CopyStateTo(this.state);
		this.deflatedSize = 0;
		this.isGathered = false;

		// Full HP is written as a single value, so HP compresses to a single run when no voxel is damaged
		JobHandle blockHandle = NewRunsJob(this.blocks, this.blockOutput, this.blockLookup, this.blockWritten).Schedule();
		JobHandle hpHandle = NewRunsJob(this.hp, this.hpOutput, this.hpLookup, this.hpWritten).Schedule(new NormalizeHPJob{data = this.hp}.Schedule());
		JobHandle stateHandle = NewRunsJob(this.state, this.stateOutput, this.stateLookup, this.stateWritten).Schedule();

		this.handle = new DeflateSaveJob{
			slot = this.self,
			blockOutput = this.blockOutput,
			hpOutput = this.hpOutput,
			stateOutput = this.stateOutput,
			blockWritten = this.blockWritten,
			hpWritten = this.hpWritten,
			stateWritten = this.stateWritten
		}.Schedule(JobHandle.CombineDependencies(blockHandle, hpHandle, stateHandle));

		this.isBusy = true;
	}

	/*
	Waits for the jobs and gives the header of the save and the data that goes after it. Its first header.storedSize bytes are the save.
	The data belongs to the slot, so it must be written before Release()
	*/
	public ChunkHeader Complete(out byte[] storedData){
		ChunkHeader header = new ChunkHeader();

		this.handle.Complete();

		// The DeflateSaveJob failed (it logs why). Nothing of the chunk is lost, since it's saved without deflating
		if(!this.isGathered)
			Gather(this.blockOutput, this.hpOutput, this.stateOutput, this.blockWritten[0], this.hpWritten[0], this.stateWritten[0]);

		header.biome = this.biome;
		header.blockSize = this.blockWritten[0];
		header.hpSize = this.hpWritten[0];
		header.stateSize = this.stateWritten[0];

		if(this.deflatedSize > 0){
			header.format = ChunkFormat.DEFLATED_RUNS;
			header.storedSize = this.deflatedSize;
			storedData = this.deflatedData;
		}
		// Deflating didn't make it smaller
		else{
			header.format = ChunkFormat.RUNS;
			header.storedSize = header.GetDataSize();
			storedData = this.data;
		}

		return header;
	}

	public void Release(){
		this.handle = default(JobHandle);
		this.isBusy = false;
	}

	public void Dispose(){
		if(this.isDisposed)
			return;

		this.handle.Complete();
		Release();

		this.blocks.Dispose();
		this.hp.Dispose();
		this.state.Dispose();
		this.blockOutput.Dispose();
		this.hpOutput.Dispose();
		this.stateOutput.Dispose();
		this.blockLookup.Dispose();
		this.hpLookup.Dispose();
		this.stateLookup.Dispose();
		this.blockWritten.Dispose();
		this.hpWritten.Dispose();
		this.stateWritten.Dispose();
		this.self.Free();

		this.isDisposed = true;
	}

	private static CompressRunsJob NewRunsJob(NativeArray<ushort> data, NativeArray<byte> output, NativeArray<ushort> lookup, NativeArray<int> written){
		return new CompressRunsJob{
			data = data,
			output = output,
			lookup = lookup,
			writtenBytes = written
		};
	}

	// Runs in a worker thread
	private void Deflate(in DeflateSaveJob job){
		int size = Gather(job.blockOutput, job.hpOutput, job.stateOutput, job.blockWritten[0], job.hpWritten[0], job.stateWritten[0]);

		this.deflatedSize = this.deflater.Deflate(this.data, 0, size, ref this.deflatedData);
	}

	// Puts the runs of the three arrays one after the other in data. Returns their size
	private int Gather(NativeArray<byte> blockRuns, NativeArray<byte> hpRuns, NativeArray<byte> stateRuns, int blockSize, int hpSize, int stateSize){
		int size = blockSize + hpSize + stateSize;

		if(this.data.Length < size)
			this.data = new byte[size];

		NativeArray<byte>.Copy(blockRuns, 0, this.data, 0, blockSize);
		NativeArray<byte>.Copy(hpRuns, 0, this.data, blockSize, hpSize);
		NativeArray<byte>.Copy(stateRuns, 0, this.data, blockSize+hpSize, stateSize);
		this.isGathered = true;

		return size;
	}


	// Not compiled by Burst, since deflating is managed code
	private struct DeflateSaveJob : IJob{
		public GCHandle slot;
		[ReadOnly]
		public NativeArray<byte> blockOutput;
		[ReadOnly]
		public NativeArray<byte> hpOutput;
		[ReadOnly]
		public NativeArray<byte> stateOutput;
		[ReadOnly]
		public NativeArray<int> blockWritten;
		[ReadOnly]
		public NativeArray<int> hpWritten;
		[ReadOnly]
		public NativeArray<int> stateWritten;

		public void Execute(){
			((ChunkSaveSlot)this.slot.Target).Deflate(in this);
		}
	}
}
