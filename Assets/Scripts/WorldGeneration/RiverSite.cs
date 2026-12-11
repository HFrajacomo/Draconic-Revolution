using Unity.Mathematics;

/*
Source of a river: everything the SimulateRiverPathsJob needs to walk its path. Blittable.

Every river type splits its layer into its own grid of square cells (its cellSize in RIVERS.json), and each cell rolls how many sources it has. The position,
heading and length of each source are hashes of the world seed, the cell, the type and the source. Whether a river exists is then decided by the chance of the
biome at its source and by the ground there, which also decides whether it is a mountain source (see WorldGenerator.CreateRiverSite).
Everything only depends on the world seed and the cell, so the same seed always gives the same rivers, whatever order the chunks are generated in
*/
public struct RiverSite{
	// Salts of the hashes. The cell salt is offset by the type, so each type rolls its own sources in the same cell
	public const uint SALT_CELL = 3000;
	public const uint SALT_COUNT = 1;
	public const uint SALT_RIVER = 2;
	public const uint SALT_X = 3;
	public const uint SALT_Z = 4;
	public const uint SALT_ROLL = 5;
	public const uint SALT_MODE = 6;
	public const uint SALT_YAW = 7;
	public const uint SALT_LENGTH = 8;
	public const uint SALT_DEPTH = 9;
	public const uint SALT_HEADROOM = 10;
	public const uint SALT_CHAMBER = 11;
	public const uint SALT_NOISE = 12;
	public const uint SALT_LAKE_SOURCE = 13;	// Whether a source is a standalone lake
	public const uint SALT_OUTLET = 14;			// Whether a standalone lake overflows into a river
	public const uint SALT_LAKE = 15;			// Chance rolls of the lakes along a river, offset by the lake's index

	public int type;				// Index in WorldGenerationLoader.rivers
	public uint seed;
	public float2 start;			// World X and Z
	public float yaw;				// Heading the walk starts with, before it turns downhill
	public float length;
	public RiverSourceMode mode;
	public float sourceGround;		// Top voxel of the ground at the source
	public float startDepth;		// Mountain sources: blocks below sourceGround where the water starts
	public float headroom;			// SPRING: air above the water in the middle of the tunnel
	public float chamberRadius;		// SPRING: radius of the flooded chamber at the source
	public float2 noiseOffset;		// Where the river reads the river noise, so rivers don't share their meanders and widths


	public static uint CellSeed(int2 cell, int type, int worldSeed){
		return OutcropShape.Hash(cell.x, cell.y, (uint)worldSeed, SALT_CELL + (uint)type);
	}

	// Sources the cell rolls, before the biome chance
	public static int Count(uint cellSeed, in RiverTypeData data){
		int range = data.count.y - data.count.x + 1;

		return math.min(data.count.x + (int)(OutcropShape.Random(0, 0, cellSeed, SALT_COUNT) * range), data.count.y);
	}

	public static uint RiverSeed(uint cellSeed, int index){
		uint seed = OutcropShape.Hash(index, 0, cellSeed, SALT_RIVER);

		return seed == 0 ? 1u : seed;
	}

	// Uniform value in [0, 1) of a river, for one of the salts above
	public static float Random(uint riverSeed, uint salt){
		return OutcropShape.Random(0, 0, riverSeed, salt);
	}
}
