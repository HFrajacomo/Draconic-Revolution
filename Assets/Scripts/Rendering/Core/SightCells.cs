/*
A chunk is split into 16 cells of 16x16x16 voxels, stacked from bottom to top, only to know what can be seen through it (see ChunkVisibility).
Each cell is a ushort with one bit per pair of its 6 sides: the bit is on if open space inside the cell connects both sides.
Sides: 0 = -X, 1 = +X, 2 = -Y, 3 = +Y, 4 = -Z, 5 = +Z
*/
public static class SightCells{
	public const int SIZE = 16; // Voxels on each side of a cell. Chunk.chunkWidth
	public const int COUNT = 16; // Cells in a chunk. Chunk.chunkDepth / SIZE
	public const int SIDES = 6;
	public const ushort OPEN = 0x7FFF; // Every side sees every other side
	public const ushort CLOSED = 0;

	// Bit of a pair of different sides
	public static int Pair(int a, int b){
		if(a > b){
			int swap = a;
			a = b;
			b = swap;
		}

		return 1 << (a*(11-a)/2 + (b-a-1));
	}
}
