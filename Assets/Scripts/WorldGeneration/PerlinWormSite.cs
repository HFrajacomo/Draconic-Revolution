using Unity.Mathematics;

/*
Start of a PerlinWormCave worm: everything the SimulatePerlinWormsJob needs to draw its path. Blittable.

Every PerlinWormCave type splits its start layer into its own grid of square cells (its cellSize in PERLIN_WORM_CAVES.json), and each cell rolls how many worms
it has. The position, angle and length of each worm are hashes of the world seed, the cell, the type and the worm. Whether a worm exists is then decided by the
chance of the biome at its start and, for GROUND worms, by the ground there (see WorldGenerator.CreatePerlinWormSite).
Everything only depends on the world seed and the cell, so the same seed always gives the same worms, whatever order the chunks are generated in
*/
public struct PerlinWormSite{
	// Salts of the hashes. The cell salt is offset by the type, so each type rolls its own worms in the same cell
	public const uint SALT_CELL = 2000;
	public const uint SALT_COUNT = 1;
	public const uint SALT_WORM = 2;
	public const uint SALT_X = 3;
	public const uint SALT_Z = 4;
	public const uint SALT_ROLL = 5;
	public const uint SALT_HEIGHT = 6;
	public const uint SALT_YAW = 7;
	public const uint SALT_LENGTH = 8;

	public int type;				// Index in WorldGenerationLoader.perlinWormCaves
	public uint seed;				// Seeds the path's random choices (branches, rooms and noise offsets). Never 0
	public float3 start;			// World X and Z, and the global height (layer*Chunk.chunkDepth + height in the layer)
	public float yaw;
	public float length;
	public float low;				// Global heights the path is steered back between (soft bounds)
	public float high;
	public float minY;				// Global heights no voxel of the worm may pass (hard bounds): the layers the type may dig
	public float maxY;


	// Seed of a cell of a type's grid, from which its worm count and every worm's seed come
	public static uint CellSeed(int2 cell, int type, int worldSeed){
		return OutcropShape.Hash(cell.x, cell.y, (uint)worldSeed, SALT_CELL + (uint)type);
	}

	// Worms the cell rolls, before the biome chance
	public static int Count(uint cellSeed, in PerlinWormCaveData data){
		int range = data.count.y - data.count.x + 1;

		return math.min(data.count.x + (int)(OutcropShape.Random(0, 0, cellSeed, SALT_COUNT) * range), data.count.y);
	}

	// Seed of one worm of a cell. Never 0, as Unity.Mathematics.Random requires
	public static uint WormSeed(uint cellSeed, int index){
		uint seed = OutcropShape.Hash(index, 0, cellSeed, SALT_WORM);

		return seed == 0 ? 1u : seed;
	}

	// Uniform value in [0, 1) of a worm, for one of the salts above
	public static float Random(uint wormSeed, uint salt){
		return OutcropShape.Random(0, 0, wormSeed, salt);
	}
}
