using Unity.Mathematics;

/*
Deterministic randomness of structure generation. Every value only depends on the world seed and a world position,
so the same seed always places the same structures, no matter the order in which chunks are generated.
Integer hashes are used instead of noise, so neighboring chunks get unrelated values
*/
public static class StructureHash{
	// Seed of the RNG that a chunk uses for one of its structure spawn entries. Never 0, as Unity.Mathematics.Random requires
	public static uint ChunkSeed(int worldSeed, ChunkPos pos, uint salt){
		uint hash = math.hash(new uint2(math.hash(new int4(pos.x, pos.z, pos.y, worldSeed)), salt));

		return hash == 0 ? 1u : hash;
	}

	// Random state in [0, maxState) of a structure voxel at a world position
	public static ushort RandomState(int x, int y, int z, int worldSeed, ushort maxState){
		if(maxState == 0)
			return 0;

		return (ushort)(math.hash(new int4(x, y, z, worldSeed)) % maxState);
	}

	// Salt of a structure spawn entry: its structure name mixed with its position in the biome's spawn list
	public static uint EntrySalt(string structureName, int index){
		uint hash = 2166136261u;

		for(int i=0; i < structureName.Length; i++){
			hash ^= structureName[i];
			hash *= 16777619u;
		}

		return math.hash(new uint2(hash, (uint)index));
	}
}
