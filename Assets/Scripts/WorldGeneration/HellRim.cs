/*
Fluid rims of Hell (FLUID_RIM decoration rules), like basalt around lava lakes.
A rim reaches up to MAX_WIDTH blocks from the fluid, which can be in the neighbouring chunks. Fluid is decided by the biome of the chunk
that owns a column (FLUID_FILL) and by the column's height, so the GenerateHellChunkJob rebuilds the heights of a band of PAD columns
around the chunk (the rim height map) from the same world-aligned pivots its neighbours use, and the DecorateChunkJob reads it.
Used by Burst jobs
*/
public static class HellRim{
	// Highest reach of a rim, in blocks
	public const int MAX_WIDTH = 4;

	// Columns of the rim height map on each side of the chunk. Must be a multiple of the pivot step of Hell (4), and at least MAX_WIDTH
	public const int PAD = 4;

	// Columns per side of the rim height map. It keeps one more column on the high sides for the last pivots, like the height map
	public static int Side(){
		return Chunk.chunkWidth + 2*PAD + 1;
	}

	public static int MapSize(){
		return Side()*Side();
	}

	// Index of a column of the rim height map, in local coordinates of the chunk (-PAD to chunkWidth+PAD)
	public static int Index(int x, int z){
		return (x+PAD)*Side() + z+PAD;
	}
}
