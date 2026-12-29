using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;

/*
FNV-1a hash of the light (natural and extra) of every part of a chunk's light map that a neighbor copies into its build snapshot:
a face for the 6 side neighbors, an edge for the 12 edge neighbors and a voxel for the 8 corner neighbors.
The parts are the ranges of CopyPaddedRegionJob, whose source is this chunk, offset by the opposite of the neighbor's offset.
hashes has one entry per neighbor, in the order of ChunkBorderLight.NEIGHBORS. That array can't be read here (see ChunkBorderLight), so the
same loops are used: change both together
*/
[BurstCompile]
public struct HashBorderLightJob : IJob{
	[ReadOnly]
	public NativeArray<byte> light;
	[WriteOnly]
	public NativeArray<uint> hashes;

	public void Execute(){
		int i = 0;

		for(int y=-1; y <= 1; y++){
			for(int x=-1; x <= 1; x++){
				for(int z=-1; z <= 1; z++){
					if(x != 0 || y != 0 || z != 0)
						hashes[i++] = Hash(x, y, z);
				}
			}
		}
	}

	private uint Hash(int offsetX, int offsetY, int offsetZ){
		int xStart, xEnd, yStart, yEnd, zStart, zEnd, index;
		uint hash = 2166136261;

		CopyPaddedRegionJob.GetRange(-offsetX, Chunk.chunkWidth, out xStart, out xEnd);
		CopyPaddedRegionJob.GetRange(-offsetY, Chunk.chunkDepth, out yStart, out yEnd);
		CopyPaddedRegionJob.GetRange(-offsetZ, Chunk.chunkWidth, out zStart, out zEnd);

		for(int x=xStart; x < xEnd; x++){
			for(int y=yStart; y < yEnd; y++){
				index = x*Chunk.chunkWidth*Chunk.chunkDepth+y*Chunk.chunkWidth;

				for(int z=zStart; z < zEnd; z++)
					hash = unchecked((hash ^ light[index+z]) * 16777619);
			}
		}

		return hash;
	}
}
