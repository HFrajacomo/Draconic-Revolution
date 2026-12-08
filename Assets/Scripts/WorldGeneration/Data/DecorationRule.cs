public enum DecorationRuleType : byte{
	LAYERS,			// Replaces the top voxels of a column with a stack of blocks
	CEILING_LAYERS,	// Replaces the bottom voxels of the ceiling (Hell) with a stack of blocks
	SEA_SURFACE,	// Places a block at sea level over columns whose ground is below it
	REPLACE,		// Swaps some blocks of a column for another one where the patch noise allows
	FLUID_FILL,		// Fills a chunk with a fluid up to a level. Decided by the chunk's own biome, which may seal its neighbours with a barrier
	LAYERS_RANDOM,	// Same as LAYERS, but each voxel of a layer picks its block from a weighted list with the patch noise
	FLUID_RIM,		// Turns the voxels near the layer's fluid into a block, like basalt around lava (Hell only, see HellRim)
	FLUID_BARRIER,	// Walls the biome's chunks off from the layer's fluid of neighbouring chunks with a block
	CAVE_COVER		// Swaps the voxels on the floors, walls and ceilings of caves for another one, after the caves are dug (caveDecoration, see DecorateCavesJob)
}

public enum DecorationWhere : byte{
	ANY,
	ABOVE_SEA,		// Only columns whose ground is at or above sea level
	BELOW_SEA,		// Only columns whose ground is below sea level
	ABOVE_HEIGHT	// Only columns whose ground is at or above the rule's height
}

// Faces of a cave a CAVE_COVER rule covers, as flags: voxels with cave air above (floors), below (ceilings) or on a side (walls)
public enum CaveFace : byte{
	FLOOR = 1,
	CEILING = 2,
	WALL = 4
}

public enum FluidFillMode : byte{
	FROM_FLOOR,		// Every voxel from the ground up to the level, like lava lakes
	ALL_AIR			// Every air voxel up to the level, flooding caves
}

/*
A decoration rule of a biome, flattened from its JSON for the Burst decoration job (see DecorateChunkJob).
Block lists (layer stacks and replaced blocks) live in a shared block buffer, one entry per voxel of a stack
*/
public struct DecorationRule{
	public DecorationRuleType type;

	// Patch condition: when hasPatch, the rule only applies where the patch noise is within [patchMin, patchMax].
	// LAYERS_RANDOM also uses patchStep and patchYStep as the frequencies of the noise that picks the block of each voxel
	public bool hasPatch;
	public float patchMin;
	public float patchMax;
	public float patchStep;
	public float patchYStep;

	public DecorationWhere where;
	public int whereHeight;

	// LAYERS and CEILING_LAYERS: stack from the surface down (or the ceiling up). REPLACE and FLUID_RIM: blocks that are replaced.
	// LAYERS_RANDOM: layers in the random layer buffer, from the surface down
	public int blockOffset;
	public int blockCount;
	public bool skipFluid;

	// SEA_SURFACE block, REPLACE and FLUID_RIM result and FLUID_FILL fluid
	public ushort block;

	// REPLACE
	public bool exposedOnly;
	public int maxDepth;            // Voxels at most this far below the top ground voxel of the column. -1 has no limit

	// FLUID_FILL
	public int level;
	public FluidFillMode fillMode;
	public bool onlyAtBorders;

	// FLUID_FILL barrier (ALL_AIR only): neighbouring chunks that don't fill the fluid as high turn their air near the border into barrierBlock, below the level,
	// so the fluid never meets air from the side. Each voxel picks its reach between min and max with the patch noise (patchStep and patchYStep). 0 has no barrier.
	// FLUID_BARRIER uses the same fields for the wall its own chunks build, which wins over the barrier of the neighbour's fill
	public ushort barrierBlock;
	public float barrierMinWidth;
	public float barrierMaxWidth;

	// FLUID_RIM: horizontal reach from the fluid, in blocks. Each voxel picks its reach between min and max with the patch noise (patchStep and patchYStep)
	public float rimMinWidth;
	public float rimMaxWidth;
	public int rimAbove;            // Voxels above the fluid surface the rim climbs
	public int rimBelow;            // Voxels below the floor of the fluid that become rim

	// CAVE_COVER: faces covered (CaveFace flags), and how many voxels deep floors and ceilings are covered. Walls are always one voxel deep.
	// Uses blockOffset and blockCount for the replaced blocks and block for the result, like REPLACE
	public byte caveFaces;
	public int caveDepth;
}

// A layer of a LAYERS_RANDOM rule: depth voxels, each picking one of its entries in the random entry buffer
public struct RandomLayer{
	public int depth;
	public int entryOffset;
	public int entryCount;
}

// A block a random layer can pick. Thresholds are cumulative chances: an entry is picked when the roll is below its threshold and above the previous one
public struct RandomLayerEntry{
	public ushort block;
	public float threshold;
}
