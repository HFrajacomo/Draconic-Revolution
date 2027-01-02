using System;
using System.IO;
using System.Text;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Unity.Jobs;
using Unity.Burst;
using Unity.Collections;

/*
Compression of the blocks, HP and States of chunks, for the RDF files and the messages sent to clients, and of structure files. See Game Details/World_Save.md

Each of the three arrays of a chunk is written as its own stream:
	[Count 2][Values 2 each]: the palette of this array, from the value with the most runs to the one with the least
	Runs of equal voxels, in Y, X, Z order: [palette position, 4 bits | length-1, 4 bits]
		Position 15: the next byte has the real position
		Length 15: the next bytes have the rest of the length, 7 bits each. The highest bit is set when there's another one
	Count 1: every voxel has that value, and there are no runs
	Count 0: there are more than MAX_PALETTE different values, so every voxel is written with 2 bytes instead

The fixed palettes below are the ones of the biomes. They're only used to read chunks saved before this format (ChunkFormat.FIXED_PALETTES) and
structure files, so changing them breaks old worlds and structures
*/

public static class Compression{
	private static byte[] cachedData = new byte[Chunk.chunkWidth * Chunk.chunkDepth * Chunk.chunkWidth * 5];

	// Scratch buffers of chunk compression and decompression. They are only used in the main thread
	private static readonly int VOXEL_COUNT = Chunk.chunkWidth * Chunk.chunkDepth * Chunk.chunkWidth;
	public const int MAX_PALETTE = 256; // Different values that an array can have before it's written without runs
	public static readonly int MAX_COMPRESSED_SIZE = 2 + MAX_PALETTE * 2 + VOXEL_COUNT * 2; // Worst case of a single compressed array
	private static bool scratchCreated = false;
	private static NativeArray<byte> blockOutput;
	private static NativeArray<byte> hpOutput;
	private static NativeArray<byte> stateOutput;
	private static NativeArray<ushort> hpScratch;
	private static NativeArray<ushort> stateScratch;
	private static NativeArray<ushort> blockLookup; // Palette position + 1 of every value. Always left with only zeros
	private static NativeArray<ushort> hpLookup;
	private static NativeArray<ushort> stateLookup;
	private static NativeArray<int> blockWritten;
	private static NativeArray<int> hpWritten;
	private static NativeArray<int> stateWritten;
	private static NativeArray<int> blockUniform; // [isUniform, value]
	private static NativeArray<int> hpUniform; // [isUniform, value]
	private static NativeArray<int> stateUniform; // [isUniform, value]


	// Pallete Initializers
	private static ushort[] basicArray = new ushort[]{VoxelLoader.GetBlockID("BASE_Air"), VoxelLoader.GetBlockID("BASE_Stone"), VoxelLoader.GetBlockID("BASE_Water"), VoxelLoader.GetBlockID("BASE_Gravel"), VoxelLoader.GetBlockID("BASE_Gabbro"), VoxelLoader.GetBlockID("BASE_Limestone"), VoxelLoader.GetBlockID("BASE_Silverwood_Leaves"), ushort.MaxValue/2};
	private static ushort[] grasslandsArray = new ushort[]{VoxelLoader.GetBlockID("BASE_Air"), VoxelLoader.GetBlockID("BASE_Grass"), VoxelLoader.GetBlockID("BASE_Dirt"), VoxelLoader.GetBlockID("BASE_Stone"), VoxelLoader.GetBlockID("BASE_Water"), VoxelLoader.GetBlockID("BASE_Leaves"), VoxelLoader.GetBlockID("BASE_Gravel"), VoxelLoader.GetBlockID("BASE_Gabbro"), VoxelLoader.GetBlockID("BASE_Limestone"), VoxelLoader.GetBlockID("BASE_Silverwood_Leaves"), ushort.MaxValue/2};
	private static ushort[] oceanArray = new ushort[]{VoxelLoader.GetBlockID("BASE_Air"), VoxelLoader.GetBlockID("BASE_Dirt"), VoxelLoader.GetBlockID("BASE_Stone"), VoxelLoader.GetBlockID("BASE_Water"), VoxelLoader.GetBlockID("BASE_Sand"), VoxelLoader.GetBlockID("BASE_Gravel"), VoxelLoader.GetBlockID("BASE_Gabbro"), VoxelLoader.GetBlockID("BASE_Limestone"), VoxelLoader.GetBlockID("BASE_Silverwood_Leaves"), VoxelLoader.GetBlockID("BASE_Beach_Log"), VoxelLoader.GetBlockID("BASE_Beach_Leaves"), ushort.MaxValue/2};
	private static ushort[] forestArray = new ushort[]{VoxelLoader.GetBlockID("BASE_Air"), VoxelLoader.GetBlockID("BASE_Grass"), VoxelLoader.GetBlockID("BASE_Dirt"), VoxelLoader.GetBlockID("BASE_Stone"), VoxelLoader.GetBlockID("BASE_Water"), VoxelLoader.GetBlockID("BASE_Leaves"), VoxelLoader.GetBlockID("BASE_Sand"), VoxelLoader.GetBlockID("BASE_Gravel"), VoxelLoader.GetBlockID("BASE_Gabbro"), VoxelLoader.GetBlockID("BASE_Limestone"), VoxelLoader.GetBlockID("BASE_Silverwood_Leaves"), ushort.MaxValue/2};
	private static ushort[] icelandsArray = new ushort[]{VoxelLoader.GetBlockID("BASE_Air"), VoxelLoader.GetBlockID("BASE_Stone"), VoxelLoader.GetBlockID("BASE_Water"), VoxelLoader.GetBlockID("BASE_Pine_Leaves"), VoxelLoader.GetBlockID("BASE_Snow"), VoxelLoader.GetBlockID("BASE_Ice"), VoxelLoader.GetBlockID("BASE_Gravel"), VoxelLoader.GetBlockID("BASE_Gabbro"), VoxelLoader.GetBlockID("BASE_Limestone"), VoxelLoader.GetBlockID("BASE_Silverwood_Leaves"), ushort.MaxValue/2};
	private static ushort[] taigaArray = new ushort[]{VoxelLoader.GetBlockID("BASE_Air"), VoxelLoader.GetBlockID("BASE_Stone"), VoxelLoader.GetBlockID("BASE_Water"), VoxelLoader.GetBlockID("BASE_Dirt"), VoxelLoader.GetBlockID("BASE_Pine_Leaves"), VoxelLoader.GetBlockID("BASE_Cold_Grass"), VoxelLoader.GetBlockID("BASE_Gravel"), VoxelLoader.GetBlockID("BASE_Gabbro"), VoxelLoader.GetBlockID("BASE_Limestone"), VoxelLoader.GetBlockID("BASE_Silverwood_Leaves"), ushort.MaxValue/2};
	private static ushort[] sandlandsArray = new ushort[]{VoxelLoader.GetBlockID("BASE_Air"), VoxelLoader.GetBlockID("BASE_Stone"), VoxelLoader.GetBlockID("BASE_Water"), VoxelLoader.GetBlockID("BASE_Sand"), VoxelLoader.GetBlockID("BASE_Grass"), VoxelLoader.GetBlockID("BASE_Sandstone"), VoxelLoader.GetBlockID("BASE_Gravel"), VoxelLoader.GetBlockID("BASE_Gabbro"), VoxelLoader.GetBlockID("BASE_Limestone"), VoxelLoader.GetBlockID("BASE_Silverwood_Leaves"), VoxelLoader.GetBlockID("BASE_Beach_Log"), VoxelLoader.GetBlockID("BASE_Beach_Leaves"), VoxelLoader.GetBlockID("BASE_Desert_Log"), VoxelLoader.GetBlockID("BASE_Desert_Leaves"), ushort.MaxValue/2};
	private static ushort[] savannahArray = new ushort[]{VoxelLoader.GetBlockID("BASE_Air"), VoxelLoader.GetBlockID("BASE_Stone"), VoxelLoader.GetBlockID("BASE_Water"), VoxelLoader.GetBlockID("BASE_Sand"), VoxelLoader.GetBlockID("BASE_Grass"), VoxelLoader.GetBlockID("BASE_Dry_Grass"), VoxelLoader.GetBlockID("BASE_Dirt"), VoxelLoader.GetBlockID("BASE_Leaves"), VoxelLoader.GetBlockID("BASE_Sandstone"), VoxelLoader.GetBlockID("BASE_Gravel"), VoxelLoader.GetBlockID("BASE_Gabbro"), VoxelLoader.GetBlockID("BASE_Limestone"), VoxelLoader.GetBlockID("BASE_Silverwood_Leaves"), VoxelLoader.GetBlockID("BASE_Beach_Log"), VoxelLoader.GetBlockID("BASE_Beach_Leaves"), VoxelLoader.GetBlockID("BASE_Desert_Log"), VoxelLoader.GetBlockID("BASE_Desert_Leaves"), ushort.MaxValue/2};
	private static ushort[] hellArray = new ushort[]{VoxelLoader.GetBlockID("BASE_Air"), VoxelLoader.GetBlockID("BASE_Hell_Marble"), VoxelLoader.GetBlockID("BASE_Lava"), VoxelLoader.GetBlockID("BASE_Basalt"), VoxelLoader.GetBlockID("BASE_Bone"), VoxelLoader.GetBlockID("BASE_Silverwood_Leaves"), ushort.MaxValue/2};
	private static ushort[] coreArray = new ushort[]{VoxelLoader.GetBlockID("BASE_Air"), VoxelLoader.GetBlockID("BASE_Moonstone"), VoxelLoader.GetBlockID("BASE_Silverwood_Leaves"), ushort.MaxValue/2};

	private static ushort[] structureArray =
						 new ushort[]{VoxelLoader.GetBlockID("BASE_Air"), VoxelLoader.GetBlockID("BASE_Grass"), VoxelLoader.GetBlockID("BASE_Dirt"), VoxelLoader.GetBlockID("BASE_Stone"), VoxelLoader.GetBlockID("BASE_Iron_Ore_Block"), VoxelLoader.GetBlockID("BASE_Water"), VoxelLoader.GetBlockID("BASE_Leaves"),
										VoxelLoader.GetBlockID("BASE_Coal_Ore_Block"), VoxelLoader.GetBlockID("BASE_Copper_Ore_Block"), VoxelLoader.GetBlockID("BASE_Tin_Ore_Block"), VoxelLoader.GetBlockID("BASE_Aluminium_Ore_Block"),
										VoxelLoader.GetBlockID("BASE_Magnetite_Ore_Block"), VoxelLoader.GetBlockID("BASE_Emerium_Ore_Block"), VoxelLoader.GetBlockID("BASE_Gold_Ore_Block"), VoxelLoader.GetBlockID("BASE_Cobalt_Ore_Block"), VoxelLoader.GetBlockID("BASE_Ardite_Ore_Block"), VoxelLoader.GetBlockID("BASE_Grandium_Ore_Block"),
										VoxelLoader.GetBlockID("BASE_Steonyx_Ore_Block"), VoxelLoader.GetBlockID("BASE_Gravel"), VoxelLoader.GetBlockID("BASE_Bone"), VoxelLoader.GetBlockID("BASE_Pine_Leaves"), VoxelLoader.GetBlockID("BASE_Silverwood_Leaves"),
										VoxelLoader.GetBlockID("BASE_Beach_Log"), VoxelLoader.GetBlockID("BASE_Beach_Leaves"),
										VoxelLoader.GetBlockID("BASE_Desert_Log"), VoxelLoader.GetBlockID("BASE_Desert_Leaves")}; 

	private static ushort[] metadataArray = new ushort[]{0, 1, ushort.MaxValue};

	// Palletes
	public static readonly NativeParallelHashSet<ushort> basicPallete;
	public static readonly NativeParallelHashSet<ushort> grasslandsPallete;
	public static readonly NativeParallelHashSet<ushort> oceanPallete;
	public static readonly NativeParallelHashSet<ushort> forestPallete;
	public static readonly NativeParallelHashSet<ushort> icelandsPallete;
	public static readonly NativeParallelHashSet<ushort> taigaPallete;
	public static readonly NativeParallelHashSet<ushort> sandlandsPallete;
	public static readonly NativeParallelHashSet<ushort> savannahPallete;
	public static readonly NativeParallelHashSet<ushort> hellPallete;
	public static readonly NativeParallelHashSet<ushort> corePallete;
	public static readonly NativeParallelHashSet<ushort> structurePallete;
	public static readonly NativeParallelHashSet<ushort> metadataPallete;

	// Static Constructor
	static Compression() {
		basicPallete = new NativeParallelHashSet<ushort>(0, Allocator.Persistent);
		for(int i = 0; i < basicArray.Length; i++){
			basicPallete.Add((ushort)basicArray[i]);
		}

		grasslandsPallete = new NativeParallelHashSet<ushort>(0, Allocator.Persistent);
		for(int i = 0; i < grasslandsArray.Length; i++){
			grasslandsPallete.Add((ushort)grasslandsArray[i]);
		}

		oceanPallete = new NativeParallelHashSet<ushort>(0, Allocator.Persistent);
		for(int i = 0; i < oceanArray.Length; i++){
			oceanPallete.Add((ushort)oceanArray[i]);
		}

		forestPallete = new NativeParallelHashSet<ushort>(0, Allocator.Persistent);
		for(int i = 0; i < forestArray.Length; i++){
			forestPallete.Add((ushort)forestArray[i]);
		}

		icelandsPallete = new NativeParallelHashSet<ushort>(0, Allocator.Persistent);
		for(int i = 0; i < icelandsArray.Length; i++){
			icelandsPallete.Add((ushort)icelandsArray[i]);
		}

		taigaPallete = new NativeParallelHashSet<ushort>(0, Allocator.Persistent);
		for(int i = 0; i < taigaArray.Length; i++){
			taigaPallete.Add((ushort)taigaArray[i]);
		}

		sandlandsPallete = new NativeParallelHashSet<ushort>(0, Allocator.Persistent);
		for(int i = 0; i < sandlandsArray.Length; i++){
			sandlandsPallete.Add((ushort)sandlandsArray[i]);
		}

		savannahPallete = new NativeParallelHashSet<ushort>(0, Allocator.Persistent);
		for(int i = 0; i < savannahArray.Length; i++){
			savannahPallete.Add((ushort)savannahArray[i]);
		}

		hellPallete = new NativeParallelHashSet<ushort>(0, Allocator.Persistent);
		for(int i = 0; i < hellArray.Length; i++){
			hellPallete.Add((ushort)hellArray[i]);
		}

		corePallete = new NativeParallelHashSet<ushort>(0, Allocator.Persistent);
		for(int i = 0; i < coreArray.Length; i++){
			corePallete.Add((ushort)coreArray[i]);
		}

		structurePallete = new NativeParallelHashSet<ushort>(0, Allocator.Persistent);
		for(int i = 0; i < structureArray.Length; i++){
			structurePallete.Add((ushort)structureArray[i]);
		}

		metadataPallete = new NativeParallelHashSet<ushort>(0, Allocator.Persistent);
		for(int i = 0; i < metadataArray.Length; i++){
			metadataPallete.Add((ushort)metadataArray[i]);
		}
	}

	public static void Destroy(){
		DestroyScratch();

		if(!basicPallete.IsCreated)
			return;

		basicPallete.Dispose();
		grasslandsPallete.Dispose();
		oceanPallete.Dispose();
		forestPallete.Dispose();
		icelandsPallete.Dispose();
		taigaPallete.Dispose();
		sandlandsPallete.Dispose();
		savannahPallete.Dispose();
		hellPallete.Dispose();
		corePallete.Dispose();
		structurePallete.Dispose();
		metadataPallete.Dispose();
	}


	private static void InitScratch(){
		if(scratchCreated)
			return;

		blockOutput = new NativeArray<byte>(MAX_COMPRESSED_SIZE, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
		hpOutput = new NativeArray<byte>(MAX_COMPRESSED_SIZE, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
		stateOutput = new NativeArray<byte>(MAX_COMPRESSED_SIZE, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
		hpScratch = new NativeArray<ushort>(VOXEL_COUNT, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
		stateScratch = new NativeArray<ushort>(VOXEL_COUNT, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
		blockLookup = new NativeArray<ushort>(ushort.MaxValue + 1, Allocator.Persistent);
		hpLookup = new NativeArray<ushort>(ushort.MaxValue + 1, Allocator.Persistent);
		stateLookup = new NativeArray<ushort>(ushort.MaxValue + 1, Allocator.Persistent);
		blockWritten = new NativeArray<int>(1, Allocator.Persistent);
		hpWritten = new NativeArray<int>(1, Allocator.Persistent);
		stateWritten = new NativeArray<int>(1, Allocator.Persistent);
		blockUniform = new NativeArray<int>(2, Allocator.Persistent);
		hpUniform = new NativeArray<int>(2, Allocator.Persistent);
		stateUniform = new NativeArray<int>(2, Allocator.Persistent);

		scratchCreated = true;
	}

	private static void DestroyScratch(){
		if(!scratchCreated)
			return;

		blockOutput.Dispose();
		hpOutput.Dispose();
		stateOutput.Dispose();
		hpScratch.Dispose();
		stateScratch.Dispose();
		blockLookup.Dispose();
		hpLookup.Dispose();
		stateLookup.Dispose();
		blockWritten.Dispose();
		hpWritten.Dispose();
		stateWritten.Dispose();
		blockUniform.Dispose();
		hpUniform.Dispose();
		stateUniform.Dispose();

		scratchCreated = false;
	}

	/*
	Writes the compressed blocks, HP and States of a chunk one after the other into a buffer, starting at targetPos.
	The three compressions run in parallel and returns the amount of bytes written by each one
	*/
	public static void CompressChunk(Chunk c, byte[] buffer, int targetPos, out int blockSize, out int hpSize, out int stateSize){
		InitScratch();

		PinnedArray<ushort> blocks = PinnedArray<ushort>.Pin(c.data.GetData());

		// Uniform metadata is expanded into the scratch buffers instead of the chunk.
		// Full HP is written as a single value, so HP compresses to a single run when no voxel is damaged
		c.metadata.CopyHPTo(hpScratch);
		c.metadata.CopyStateTo(stateScratch);

		CompressRunsJob blockJob = new CompressRunsJob{
			data = blocks.array,
			output = blockOutput,
			lookup = blockLookup,
			writtenBytes = blockWritten
		};
		CompressRunsJob hpJob = new CompressRunsJob{
			data = hpScratch,
			output = hpOutput,
			lookup = hpLookup,
			writtenBytes = hpWritten
		};
		CompressRunsJob stateJob = new CompressRunsJob{
			data = stateScratch,
			output = stateOutput,
			lookup = stateLookup,
			writtenBytes = stateWritten
		};

		NormalizeHPJob hpNormalize = new NormalizeHPJob{
			data = hpScratch
		};

		JobHandle.CombineDependencies(blockJob.Schedule(), hpJob.Schedule(hpNormalize.Schedule()), stateJob.Schedule()).Complete();

		blocks.Release();

		blockSize = blockWritten[0];
		hpSize = hpWritten[0];
		stateSize = stateWritten[0];

		NativeArray<byte>.Copy(blockOutput, 0, buffer, targetPos, blockSize);
		NativeArray<byte>.Copy(hpOutput, 0, buffer, targetPos+blockSize, hpSize);
		NativeArray<byte>.Copy(stateOutput, 0, buffer, targetPos+blockSize+hpSize, stateSize);
	}

	/*
	Decompresses data written by CompressChunk into a chunk. The three decompressions run in parallel.
	Blocks are decompressed into the chunk's own array, and HP and State are kept uniform when all voxels share a value
		fixedPalettes: the data is from a save older than the current format (ChunkFormat.FIXED_PALETTES)
	*/
	public static void DecompressChunk(Chunk c, byte[] buffer, int blockPos, int hpPos, int statePos, bool isServer, bool fixedPalettes=false){
		InitScratch();

		ushort[] blocks = c.data.GetData();

		if(blocks == null || blocks.Length != VOXEL_COUNT)
			blocks = new ushort[VOXEL_COUNT];

		PinnedArray<byte> input = PinnedArray<byte>.Pin(buffer);
		PinnedArray<ushort> blockData = PinnedArray<ushort>.Pin(blocks);

		if(fixedPalettes)
			ScheduleFixedPalettes(c.biome, input.array, blockData.array, blockPos, hpPos, statePos).Complete();
		else
			ScheduleRuns(input.array, blockData.array, blockPos, hpPos, statePos).Complete();

		blockData.Release();
		input.Release();

		c.data.SetData(blocks, isServer);

		if(hpUniform[0] == 1)
			c.metadata.SetHPUniform((ushort)hpUniform[1]);
		else
			c.metadata.SetHPDense(hpScratch);

		if(stateUniform[0] == 1)
			c.metadata.SetStateUniform((ushort)stateUniform[1]);
		else
			c.metadata.SetStateDense(stateScratch);
	}

	// Schedules the decompression of the current format
	private static JobHandle ScheduleRuns(NativeArray<byte> input, NativeArray<ushort> blocks, int blockPos, int hpPos, int statePos){
		DecompressRunsJob blockJob = new DecompressRunsJob{
			input = input,
			data = blocks,
			uniform = blockUniform,
			initialPos = blockPos,
			fillUniform = true
		};
		// The arrays of uniform HP and States aren't used, so they aren't filled
		DecompressRunsJob hpJob = new DecompressRunsJob{
			input = input,
			data = hpScratch,
			uniform = hpUniform,
			initialPos = hpPos,
			fillUniform = false
		};
		DecompressRunsJob stateJob = new DecompressRunsJob{
			input = input,
			data = stateScratch,
			uniform = stateUniform,
			initialPos = statePos,
			fillUniform = false
		};

		return JobHandle.CombineDependencies(blockJob.Schedule(), hpJob.Schedule(), stateJob.Schedule());
	}

	// Schedules the decompression of saves older than the current format
	private static JobHandle ScheduleFixedPalettes(byte biome, NativeArray<byte> input, NativeArray<ushort> blocks, int blockPos, int hpPos, int statePos){
		DecompressJob blockJob = new DecompressJob{
			data = blocks,
			readData = input,
			pallete = Compression.GetPallete(Compression.BiomeToPallete(biome)),
			initialPos = blockPos
		};
		DecompressJob hpJob = new DecompressJob{
			data = hpScratch,
			readData = input,
			pallete = Compression.GetPallete(Pallete.METADATA),
			initialPos = hpPos
		};
		DecompressJob stateJob = new DecompressJob{
			data = stateScratch,
			readData = input,
			pallete = Compression.GetPallete(Pallete.METADATA),
			initialPos = statePos
		};
		CheckUniformJob hpCheck = new CheckUniformJob{
			data = hpScratch,
			result = hpUniform
		};
		CheckUniformJob stateCheck = new CheckUniformJob{
			data = stateScratch,
			result = stateUniform
		};

		NormalizeHPJob hpNormalize = new NormalizeHPJob{
			data = hpScratch
		};

		// These saves may mix both values of full HP. Normalized, an undamaged chunk keeps a uniform HP
		JobHandle hpHandle = hpCheck.Schedule(hpNormalize.Schedule(hpJob.Schedule()));
		JobHandle stateHandle = stateCheck.Schedule(stateJob.Schedule());

		return JobHandle.CombineDependencies(blockJob.Schedule(), hpHandle, stateHandle);
	}

	// Compresses blocks in Structures array
	public static ushort[] CompressStructureBlocks(ushort[] uncompressedBlocks, bool printOut=false){
		StringBuilder sb = new StringBuilder();

		Pallete p = Pallete.STRUCTUREBLOCKS;
		NativeList<ushort> outputData = new NativeList<ushort>(0, Allocator.TempJob);
		NativeArray<ushort> inputData = NativeTools.CopyToNative(uncompressedBlocks);

		CompressStructJob cbJob = new CompressStructJob{
			inputData = inputData,
			outputData = outputData,
			pallete = Compression.GetPallete(p)
		};

		JobHandle handle = cbJob.Schedule();
		handle.Complete();

		ushort[] output = NativeTools.CopyToManaged<ushort>(outputData.AsArray());

		inputData.Dispose();
		outputData.Dispose();

		if(printOut){
			for(int i=0; i < output.Length; i++){
				sb.Append(output[i]);
				if(i != output.Length-1)
					sb.Append(",");
			}

			Debug.Log(sb.ToString());
		}

		return output;
	}

	// Decompresses blocks in Structures array
	public static ushort[] DecompressStructureBlocks(ushort[] compressedBlocks, int sizeX, int sizeY, int sizeZ, bool printOut=false){
		Pallete p = Pallete.STRUCTUREBLOCKS;

		NativeArray<ushort> outputData = new NativeArray<ushort>(sizeX*sizeY*sizeZ, Allocator.TempJob);
		NativeList<ushort> swapData = new NativeList<ushort>(0, Allocator.TempJob);
		NativeArray<ushort> inputData = NativeTools.CopyToNative(compressedBlocks);

		DecompressStructJob dbJob = new DecompressStructJob{
			outputData = outputData,
			inputData = inputData,
			swapData = swapData,
			sizeX = sizeX,
			sizeY = sizeY,
			sizeZ = sizeZ,
			pallete = Compression.GetPallete(p)
		};
		JobHandle job = dbJob.Schedule();
		job.Complete();

		ushort[] output = NativeTools.CopyToManaged<ushort>(outputData);

		outputData.Dispose();
		inputData.Dispose();
		swapData.Dispose();

		if(printOut){
			StringBuilder sb = new StringBuilder();

			for(int i=0; i < output.Length; i++){
				sb.Append(output[i]);
				if(i != output.Length-1)
					sb.Append(",");
			}

			Debug.Log(sb.ToString());
		}

		return output;
	}

	// Compresses either hp or state in Structures array
	public static ushort[] CompressStructureMetadata(ushort[] uncompressedMeta, bool printOut=false){
		StringBuilder sb = new StringBuilder();

		Pallete p = Pallete.METADATA;

		NativeList<ushort> outputData = new NativeList<ushort>(0, Allocator.TempJob);
		NativeArray<ushort> inputData = NativeTools.CopyToNative(uncompressedMeta);

		CompressStructJob cbJob = new CompressStructJob{
			inputData = inputData,
			outputData = outputData,
			pallete = Compression.GetPallete(p)
		};

		JobHandle handle = cbJob.Schedule();
		handle.Complete();

		ushort[] output = NativeTools.CopyToManaged<ushort>(outputData.AsArray());

		inputData.Dispose();
		outputData.Dispose();

		if(printOut){
			for(int i=0; i < output.Length; i++){
				sb.Append(output[i]);
				if(i != output.Length-1)
					sb.Append(",");
			}

			Debug.Log(sb.ToString());
		}

		return output;
	}

	// Decompresses metadata in Structures array
	public static ushort[] DecompressStructureMetadata(ushort[] compressedMeta, int sizeX, int sizeY, int sizeZ, bool printOut=false){
		Pallete p = Pallete.METADATA;

		NativeArray<ushort> outputData = new NativeArray<ushort>(sizeX*sizeY*sizeZ, Allocator.TempJob);
		NativeList<ushort> swapData = new NativeList<ushort>(0, Allocator.TempJob);
		NativeArray<ushort> inputData = NativeTools.CopyToNative(compressedMeta);

		DecompressStructJob dbJob = new DecompressStructJob{
			outputData = outputData,
			inputData = inputData,
			swapData = swapData,
			sizeX = sizeX,
			sizeY = sizeY,
			sizeZ = sizeZ,
			pallete = Compression.GetPallete(p)
		};
		JobHandle job = dbJob.Schedule();
		job.Complete();

		ushort[] output = NativeTools.CopyToManaged<ushort>(outputData);

		outputData.Dispose();
		swapData.Dispose();
		inputData.Dispose();

		if(printOut){
			StringBuilder sb = new StringBuilder();

			for(int i=0; i < output.Length; i++){
				sb.Append(output[i]);
				if(i != output.Length-1)
					sb.Append(",");
			}

			Debug.Log(sb.ToString());
		}

		return output;
	}

	// Formats and compresses structure input from PreRead operation. HP and State are loaded with another palette than the blocks
	public static string FormatPrereadInformation(string st, bool isMetadata){
		StringBuilder sb = new StringBuilder();

		List<ushort> outputList = new List<ushort>();
		string[] splitted = st.Replace("{", "").Replace("}", "").Split(",");

		foreach(string s in splitted){
			if(s != "")
				outputList.Add(Convert.ToUInt16(s));
		}

		ushort[] compressedOutput = isMetadata ? Compression.CompressStructureMetadata(outputList.ToArray()) : Compression.CompressStructureBlocks(outputList.ToArray());

		sb.Append("{");
		for(int i=0; i < compressedOutput.Length; i++){
			sb.Append(compressedOutput[i]);
			if(i != compressedOutput.Length-1)
				sb.Append(",");
		}
		sb.Append("}");

		return sb.ToString();
	}


	// Converts Chunk Biome to Pallete (set by each biome's profile)
	private static Pallete BiomeToPallete(byte biome){
		return BiomeLoader.GetPalette(biome);
	}

	public static bool PalleteContains(Pallete p, ushort x){
		return Compression.GetPallete(p).Contains(x);
	}

	// Returns a Palleted list
	private static NativeParallelHashSet<ushort> GetPallete(Pallete p){
		switch(p){
			case Pallete.BASIC:
				return Compression.basicPallete;

			case Pallete.GRASSLANDS:
				return Compression.grasslandsPallete;

			case Pallete.OCEAN:
				return Compression.oceanPallete;

			case Pallete.FOREST:
				return Compression.forestPallete;

			case Pallete.ICELANDS:
				return Compression.icelandsPallete;

			case Pallete.TAIGA:
				return Compression.taigaPallete;

			case Pallete.SANDLANDS:
				return Compression.sandlandsPallete;

			case Pallete.SAVANNAH:
				return Compression.savannahPallete;

			case Pallete.HELL:
				return Compression.hellPallete;

			case Pallete.CORE:
				return Compression.corePallete;

			// Special Pallete used for Structure blocks Compression
			case Pallete.STRUCTUREBLOCKS:
				return Compression.structurePallete;

			// Special Pallete used for Metadata Compression
			case Pallete.METADATA:
				return Compression.metadataPallete;

			default:
				return Compression.basicPallete;
		}
	}

	// Writes a short block data to a buffer in a certain position
	private static void WriteShort(ushort data, byte[] buffer, int pos){
		buffer[pos] = (byte)(data >> 8);
		buffer[pos+1] = (byte)(data);		
	}

	// Reads ushort from a buffer
	private static ushort ReadShort(byte[] buffer, int pos){
		int a;
		a = buffer[pos];
		a = a << 8;
		a = a ^ buffer[pos+1];

		return (ushort)a;
	}

}

/*
Fixed palletes of structure files and of chunks saved before ChunkFormat.RUNS
*/
public enum Pallete
{
	BASIC,
	GRASSLANDS,
	OCEAN,
	FOREST,
	ICELANDS,
	TAIGA,
	SANDLANDS,
	SAVANNAH,
	HELL,
	CORE,
	STRUCTUREBLOCKS,
	METADATA
}



/*
MULTITHREADING
*/
// Compresses an array of a chunk (see the format at the top of this file)
[BurstCompile]
public struct CompressRunsJob : IJob{
	[ReadOnly]
	public NativeArray<ushort> data;
	public NativeArray<byte> output;
	public NativeArray<ushort> lookup; // Palette position + 1 of every value. Only has zeros before and after the job
	public NativeArray<int> writtenBytes;

	private int written;

	public void Execute(){
		NativeArray<ushort> palette = new NativeArray<ushort>(Compression.MAX_PALETTE, Allocator.Temp);
		NativeArray<int> runs = new NativeArray<int>(Compression.MAX_PALETTE, Allocator.Temp);
		int count = 0;
		bool fits = BuildPalette(palette, runs, ref count);

		this.written = 0;

		if(fits){
			SortPalette(palette, runs, count);
			WriteShort((ushort)count);

			for(int i=0; i < count; i++)
				WriteShort(palette[i]);

			if(count > 1)
				WriteRuns();
		}
		else{
			WriteShort(0);

			for(int i=0; i < data.Length; i++)
				WriteShort(data[DecompressRunsJob.GetIndex(i)]);
		}

		for(int i=0; i < count; i++)
			lookup[palette[i]] = 0;

		writtenBytes[0] = this.written;
	}

	// Finds the values of the array and how many runs each one has. Returns false if there are more values than a palette can have
	private bool BuildPalette(NativeArray<ushort> palette, NativeArray<int> runs, ref int count){
		ushort current = 0;
		ushort value;
		int position;

		for(int i=0; i < data.Length; i++){
			value = data[DecompressRunsJob.GetIndex(i)];

			if(i > 0 && value == current)
				continue;

			current = value;
			position = lookup[value];

			if(position == 0){
				if(count == Compression.MAX_PALETTE)
					return false;

				palette[count] = value;
				count++;
				position = count;
				lookup[value] = (ushort)position;
			}

			runs[position-1]++;
		}

		return true;
	}

	// Puts the values with the most runs first, since only the first 15 positions fit in a run's first byte
	private void SortPalette(NativeArray<ushort> palette, NativeArray<int> runs, int count){
		ushort value;
		int amount, j;

		for(int i=1; i < count; i++){
			value = palette[i];
			amount = runs[i];

			for(j=i-1; j >= 0 && runs[j] < amount; j--){
				palette[j+1] = palette[j];
				runs[j+1] = runs[j];
			}

			palette[j+1] = value;
			runs[j+1] = amount;
		}

		for(int i=0; i < count; i++)
			lookup[palette[i]] = (ushort)(i+1);
	}

	private void WriteRuns(){
		ushort current = data[0];
		int start = 0;
		ushort value;

		for(int i=1; i < data.Length; i++){
			value = data[DecompressRunsJob.GetIndex(i)];

			if(value == current)
				continue;

			WriteRun(lookup[current]-1, i - start);
			current = value;
			start = i;
		}

		WriteRun(lookup[current]-1, data.Length - start);
	}

	private void WriteRun(int position, int length){
		int rest = length - 1;
		int shortLength = rest < 15 ? rest : 15;

		if(position < 15)
			WriteByte(position << 4 | shortLength);
		else{
			WriteByte(15 << 4 | shortLength);
			WriteByte(position);
		}

		if(shortLength < 15)
			return;

		rest -= 15;

		while(rest > 127){
			WriteByte((rest & 127) | 128);
			rest = rest >> 7;
		}

		WriteByte(rest);
	}

	private void WriteByte(int value){
		output[this.written] = (byte)value;
		this.written++;
	}

	private void WriteShort(ushort value){
		WriteByte(value >> 8);
		WriteByte(value & 255);
	}
}


// Decompresses an array written by CompressRunsJob
[BurstCompile]
public struct DecompressRunsJob : IJob{
	[ReadOnly]
	public NativeArray<byte> input;
	public NativeArray<ushort> data;
	public NativeArray<int> uniform; // [isUniform, value]
	public int initialPos;
	public bool fillUniform; // Whether data is also filled when every voxel has the same value

	private int read;

	public void Execute(){
		int count;

		this.read = initialPos;
		count = ReadShort();
		uniform[0] = 0;
		uniform[1] = 0;

		if(count == 0){
			for(int i=0; i < data.Length; i++)
				data[GetIndex(i)] = ReadShort();
		}
		else if(count == 1){
			ushort value = ReadShort();

			uniform[0] = 1;
			uniform[1] = value;

			if(fillUniform){
				for(int i=0; i < data.Length; i++)
					data[i] = value;
			}
		}
		else
			ReadRuns(count);
	}

	private void ReadRuns(int count){
		int paletteStart = this.read;
		int voxel = 0;
		int first, position, length, amount, index;
		ushort value;

		this.read += count * 2;

		while(voxel < data.Length){
			first = ReadByte();
			position = first >> 4;
			length = (first & 15) + 1;

			if(position == 15)
				position = ReadByte();
			if(length == 16)
				length += ReadRestOfLength();

			value = (ushort)(input[paletteStart + position*2] << 8 | input[paletteStart + position*2 + 1]);

			// Damaged data can't write past the end
			if(length > data.Length - voxel)
				length = data.Length - voxel;

			// Voxels are only next to each other in memory along the Z axis
			while(length > 0){
				amount = Chunk.chunkWidth - voxel % Chunk.chunkWidth;

				if(amount > length)
					amount = length;

				index = GetIndex(voxel);

				for(int i=0; i < amount; i++)
					data[index + i] = value;

				voxel += amount;
				length -= amount;
			}
		}
	}

	private int ReadRestOfLength(){
		int length = 0;
		int shift = 0;
		int part;

		do{
			part = ReadByte();
			length |= (part & 127) << shift;
			shift += 7;
		} while(part > 127);

		return length;
	}

	// Index in the arrays of a chunk (X, Y, Z order) of the voxel written in a position (Y, X, Z order)
	public static int GetIndex(int position){
		int z = position % Chunk.chunkWidth;
		int x = position / Chunk.chunkWidth % Chunk.chunkWidth;
		int y = position / (Chunk.chunkWidth * Chunk.chunkWidth);

		return x*Chunk.chunkWidth*Chunk.chunkDepth + y*Chunk.chunkWidth + z;
	}

	private int ReadByte(){
		this.read++;
		return input[this.read - 1];
	}

	private ushort ReadShort(){
		int value = ReadByte() << 8;

		return (ushort)(value | ReadByte());
	}
}


/*
Full HP is ushort.MaxValue, but 0 also means full HP (a voxel at 0 HP breaks, so it's never a live value). Older saves and structure files use 0,
so both are turned into ushort.MaxValue: an undamaged chunk then has a single HP value, which compresses to a single run
*/
[BurstCompile]
public struct NormalizeHPJob : IJob{
	public NativeArray<ushort> data;

	public void Execute(){
		for(int i=0; i < data.Length; i++){
			if(data[i] == 0)
				data[i] = ushort.MaxValue;
		}
	}
}


// Finds out if every value of an array is the same. result = [isUniform, value]
[BurstCompile]
public struct CheckUniformJob : IJob{
	[ReadOnly]
	public NativeArray<ushort> data;

	public NativeArray<int> result;

	public void Execute(){
		ushort first = data[0];

		for(int i=1; i < data.Length; i++){
			if(data[i] != first){
				result[0] = 0;
				result[1] = 0;
				return;
			}
		}

		result[0] = 1;
		result[1] = first;
	}
}


// Decompresses an array of a chunk saved before ChunkFormat.RUNS: runs of 4 bytes for the values of a fixed pallete, and 2 bytes per voxel for the others
[BurstCompile]
public struct DecompressJob : IJob{
	[ReadOnly]
	public NativeParallelHashSet<ushort> pallete;
	[ReadOnly]
	public NativeArray<byte> readData;

	public NativeArray<ushort> data;

	[ReadOnly]
	public int initialPos; 


	public void Execute(){
		// Buffer Variables
		ushort bufferedCount = 0;
		ushort blockCode = 0;
		int readBytes = initialPos;

		// Block Data
		for(int y=0; y<Chunk.chunkDepth; y++){
			for(int x=0; x<Chunk.chunkWidth; x++){
				for(int z=0; z<Chunk.chunkWidth; z++){
					// If not buffered, read
					if(bufferedCount == 0){
						// Reads code
						blockCode = ReadShort(readBytes);
						readBytes += 2;

						// If code is contained in Pallete
						if(pallete.Contains(blockCode)){
							bufferedCount = (ushort)(ReadShort(readBytes) - 1);
							readBytes += 2;
						}

						data[x*Chunk.chunkWidth*Chunk.chunkDepth+y*Chunk.chunkWidth+z] = blockCode;

					}
					// If it's filling the buffered data
					else{
						data[x*Chunk.chunkWidth*Chunk.chunkDepth+y*Chunk.chunkWidth+z] = blockCode;
						bufferedCount--;
					}
				}
			}
		}	
	}

	// Reads ushort from a buffer
	private ushort ReadShort(int pos){
		int a;
		a = readData[pos];
		a = a << 8;
		a = a ^ readData[pos+1];

		return (ushort)a;
	}
}


[BurstCompile]
public struct CompressStructJob : IJob{
	[ReadOnly]
	public NativeArray<ushort> inputData;
	[ReadOnly]
	public NativeParallelHashSet<ushort> pallete;
	public NativeList<ushort> outputData;

	public void Execute(){
		ushort blockCode;
		ushort bufferedBlock = 0;
		int bufferedCount = 0;
		bool contains;

		for(int i=0; i < inputData.Length; i++){
			blockCode = inputData[i];
			contains = pallete.Contains(blockCode);

			// Case found block is not in Pallete and not buffered
			if(!contains && bufferedCount == 0){
				outputData.Add(blockCode);
			}
			// Case found block is not in Pallete and is buffered
			else if(!contains){
				outputData.Add(bufferedBlock);
				outputData.Add((ushort)bufferedCount);
				outputData.Add(blockCode);
				bufferedCount = 0;
			}
			// Case found block is in Pallete and is the buffered block
			else if(contains && bufferedBlock == blockCode && bufferedCount > 0){
				bufferedCount++;
			}
			// Case found block is in Pallete and is buffered by another block
			else if(contains && bufferedBlock != blockCode && bufferedCount > 0){
				outputData.Add(bufferedBlock);
				outputData.Add((ushort)bufferedCount);	
				bufferedBlock = blockCode;
				bufferedCount = 1;					
			}
			// General case of finding a palleted block that is not buffered
			else{
				bufferedBlock = blockCode;
				bufferedCount = 1;
			}
	
		}
		// Writes to buffer if chunk ends on a buffered stream
		if(bufferedCount > 0){
			outputData.Add(bufferedBlock);
			outputData.Add((ushort)bufferedCount);
		}
	}
}


[BurstCompile]
public struct DecompressStructJob : IJob{
	[ReadOnly]
	public int sizeX, sizeY, sizeZ;
	[ReadOnly]
	public NativeParallelHashSet<ushort> pallete;
	[ReadOnly]
	public NativeArray<ushort> inputData;
	public NativeList<ushort> swapData;
	public NativeArray<ushort> outputData;

	public void Execute(){
		ushort bufferedCount = 0;
		ushort blockCode = 0;

		// Block Data
		for(int i=0; i < inputData.Length; i++){
			blockCode = inputData[i];

			// If code is contained in Pallete
			if(pallete.Contains(blockCode)){
				i++;
				bufferedCount = inputData[i];

				for(; bufferedCount > 0; bufferedCount--){
					swapData.Add(blockCode);
				}
			}
			else{
				swapData.Add(blockCode);
			}
		}

        int j=0;
        for(int y=0; y < this.sizeY; y++){
            for(int x=0; x < this.sizeX; x++){
                for(int z=0; z < this.sizeZ; z++){
                    outputData[x*sizeZ*sizeY+y*sizeZ+z] = swapData[j];
                    j++;
                }
            }
        }
			
	}
}