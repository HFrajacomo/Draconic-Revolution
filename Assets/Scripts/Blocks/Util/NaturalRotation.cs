/*
Direction the top face texture of naturallyRotated blocks is turned to, picked from the world (X, Z) of the block.
It doesn't use the World Seed, so a position looks the same in every world. Every block of a column shares it.
0 to 3 are turns of 0, 90, 180 and 270 degrees (see MergeChunkMeshJob.RotateTopTexture)

Unity.Mathematics' math.hash isn't used: it's linear on its inputs, so its low bits draw diagonal stripes on the ground.
This hash belongs to the project, so a package update can never change how the world looks
Used by Burst jobs
*/
public static class NaturalRotation{
	public static int Get(int worldX, int worldZ){
		uint h = ((uint)worldX * 0x8DA6B343u) ^ ((uint)worldZ * 0xD8163841u);

		// MurmurHash3 finalizer: every input bit affects every output bit
		h ^= h >> 16;
		h *= 0x85EBCA6Bu;
		h ^= h >> 13;
		h *= 0xC2B2AE35u;
		h ^= h >> 16;

		return (int)(h >> 30);
	}
}
