using Unity.Mathematics;

/*
Hashes of the light at a chunk's borders, used to rebuild the neighbors whose build snapshot holds a part of it that changed (see ChunkLoader.RebuildChangedBorders).
Kept apart from VoxelData on purpose: Burst jobs read the static arrays of VoxelData, and Burst rejects them if the class also has
static fields built by code, like NEIGHBORS
*/
public static class ChunkBorderLight{
	// Offsets of the 26 neighbors whose build snapshot copies a part of a chunk (see PaddedChunk), in the order of HashBorderLightJob, which calculates the hashes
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
}
