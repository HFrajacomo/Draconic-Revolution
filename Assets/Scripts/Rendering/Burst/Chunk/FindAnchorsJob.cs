using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;
using Unity.Jobs;

/*
Finds the Anchor voxels of a chunk for every Anchor at once (see AnchorRegistration).
totals[a] is the exact amount of voxels of Anchor a, and samples[a*maxSamples ...] a uniform random sample of up to maxSamples of their
voxel indices (x*chunkWidth*chunkDepth + y*chunkWidth + z), picked by reservoir sampling.
Runs synchronously while the block and state arrays are pinned. states is null when the chunk's State is uniform
*/
[BurstCompile]
public unsafe struct FindAnchorsJob : IJob{
	[NativeDisableUnsafePtrRestriction]
	public ushort* blocks;
	[NativeDisableUnsafePtrRestriction]
	public ushort* states;
	public ushort stateUniform;

	[ReadOnly]
	public NativeArray<uint> blockAnchorMask;
	[ReadOnly]
	public NativeArray<byte> anchorFace;
	[ReadOnly]
	public NativeArray<bool> anchorNaturalOnly;
	[ReadOnly]
	public NativeArray<bool> blockSolid;

	public int maxSamples;
	public uint seed;

	public NativeArray<int> totals;
	public NativeArray<int> samples;

	public void Execute(){
		Random rng = new Random(seed == 0 ? 1u : seed);
		int width = Chunk.chunkWidth;
		int depth = Chunk.chunkDepth;
		int maskCount = blockAnchorMask.Length;
		int index, anchor, count, slot;
		ushort code, state;
		uint mask;

		for(int i=0; i < totals.Length; i++)
			totals[i] = 0;

		for(int x=0; x < width; x++){
			for(int y=0; y < depth; y++){
				for(int z=0; z < width; z++){
					index = x*width*depth + y*width + z;
					code = blocks[index];

					if(code >= maskCount)
						continue;

					mask = blockAnchorMask[code];

					if(mask == 0)
						continue;

					state = states == null ? stateUniform : states[index];

					while(mask != 0){
						anchor = math.tzcnt(mask);
						mask &= mask - 1;

						if(anchorNaturalOnly[anchor] && (state & 1) != 0)
							continue;
						if(!IsExposed(x, y, z, anchor, (AnchorFace)anchorFace[anchor]))
							continue;

						count = totals[anchor];

						if(count < maxSamples){
							samples[anchor*maxSamples + count] = index;
						}
						else{
							slot = rng.NextInt(0, count+1);

							if(slot < maxSamples)
								samples[anchor*maxSamples + slot] = index;
						}

						totals[anchor] = count + 1;
					}
				}
			}
		}
	}

	private bool IsExposed(int x, int y, int z, int anchor, AnchorFace face){
		switch(face){
			case AnchorFace.DOWN:
				return y > 0 && IsOpen(x, y-1, z, anchor);
			case AnchorFace.UP:
				return y < Chunk.chunkDepth-1 && IsOpen(x, y+1, z, anchor);
			case AnchorFace.SIDES:
				return IsSideOpen(x, y, z, anchor);
			case AnchorFace.ANY:
				return (y > 0 && IsOpen(x, y-1, z, anchor)) || (y < Chunk.chunkDepth-1 && IsOpen(x, y+1, z, anchor)) || IsSideOpen(x, y, z, anchor);
			default:
				return true;
		}
	}

	private bool IsSideOpen(int x, int y, int z, int anchor){
		int width = Chunk.chunkWidth;

		return (x > 0 && IsOpen(x-1, y, z, anchor)) ||
			(x < width-1 && IsOpen(x+1, y, z, anchor)) ||
			(z > 0 && IsOpen(x, y, z-1, anchor)) ||
			(z < width-1 && IsOpen(x, y, z+1, anchor));
	}

	// A neighbour is open if it's a block that isn't solid and isn't watched by the same Anchor. Objects are never open
	private bool IsOpen(int x, int y, int z, int anchor){
		ushort code = blocks[x*Chunk.chunkWidth*Chunk.chunkDepth + y*Chunk.chunkWidth + z];

		if(code > ushort.MaxValue/2 || code >= blockSolid.Length)
			return false;
		if(blockSolid[code])
			return false;
		if(code < blockAnchorMask.Length && (blockAnchorMask[code] & (1u << anchor)) != 0)
			return false;

		return true;
	}
}
