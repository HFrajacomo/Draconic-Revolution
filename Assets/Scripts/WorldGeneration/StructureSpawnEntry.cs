// A structure that a biome may spawn in its chunks, from its structure groups (see StructSpawn)
public struct StructureSpawnEntry{
	public ushort structure;
	public int quantity;		// Attempts per chunk
	public float chance;		// Chance of each attempt
	public int depth;			// Voxels below the height map
	public int hardSetDepth;	// Fixed height when non-negative
	public bool hasRange;		// Whether the height is picked from a range instead of fixed
	public int minHeight;
	public bool onWater;		// Spawns resting on open river or lake water, in the row right over it (see ProtoChunk.waterMap). Ignores depth, hardSetDepth, hasRange and minHeight
	public uint salt;			// Makes the RNG of each entry of a chunk independent (see StructureHash)
}
