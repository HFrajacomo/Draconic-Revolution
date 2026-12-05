using Unity.Mathematics;

/*
Hashes of the light at a chunk's borders, used to rebuild the neighbors whose build snapshot holds a part of it that changed (see ChunkLoader.RebuildChangedBorders).
Kept apart from VoxelData on purpose: Burst jobs read the static arrays of VoxelData, and Burst rejects them if the class also has
static fields built by code, like NEIGHBORS
*/
public static class ChunkBorderLight{
	// Offsets of the 26 neighbors whose build snapshot copies a part of a chunk (see PaddedChunk), in the order of Hash
	public static readonly int3[] NEIGHBORS = BuildNeighbors();
	public static readonly int COUNT = 26;

	private static int3[] BuildNeighbors(){
		int3[] neighbors = new int3[26];
		int i = 0;

		for(int y=-1; y <= 1; y++){
			for(int x=-1; x <= 1; x++){
				for(int z=-1; z <= 1; z++){
					if(x != 0 || y != 0 || z != 0)
						neighbors[i++] = new int3(x, y, z);
				}
			}
		}

		return neighbors;
	}

	/*
	FNV-1a hash of the light (natural and extra) of every part of a chunk's light map that a neighbor copies into its build snapshot:
	a face for the 6 side neighbors, an edge for the 12 edge neighbors and a voxel for the 8 corner neighbors.
	The parts are the ranges of CopyPaddedRegionJob, whose source is this chunk, offset by the opposite of the neighbor's offset
	*/
	public static void Hash(byte[] lightMap, uint[] hashes){
		int3 offset;
		int xStart, xEnd, yStart, yEnd, zStart, zEnd, index;
		uint hash;

		for(int i=0; i < NEIGHBORS.Length; i++){
			offset = NEIGHBORS[i];
			CopyPaddedRegionJob.GetRange(-offset.x, Chunk.chunkWidth, out xStart, out xEnd);
			CopyPaddedRegionJob.GetRange(-offset.y, Chunk.chunkDepth, out yStart, out yEnd);
			CopyPaddedRegionJob.GetRange(-offset.z, Chunk.chunkWidth, out zStart, out zEnd);
			hash = 2166136261;

			for(int x=xStart; x < xEnd; x++){
				for(int y=yStart; y < yEnd; y++){
					index = x*Chunk.chunkWidth*Chunk.chunkDepth+y*Chunk.chunkWidth;

					for(int z=zStart; z < zEnd; z++)
						hash = unchecked((hash ^ lightMap[index+z]) * 16777619);
				}
			}

			hashes[i] = hash;
		}
	}
}
