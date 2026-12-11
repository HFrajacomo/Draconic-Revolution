using Unity.Mathematics;

/*
A foliage rule of a biome, like grass blades (see FoliageGenerator). Built by the BiomeLoader from the biome's "foliage" section. Server only.
The rule places its block over "density" (0 to 1) of the ground voxels it grows on, spread evenly: every voxel rolls on its own, with no patches or clumps
*/
public class FoliageRule{
	public ushort block;
	public ushort[] growsOn;
	public float density;

	// Position of the rule in the biome's foliage list. Shifts its rolls, so rules of a biome don't follow each other
	public int index;

	public bool GrowsOn(ushort ground){
		for(int i=0; i < this.growsOn.Length; i++){
			if(this.growsOn[i] == ground)
				return true;
		}
		return false;
	}

	// Whether the rule places its block in a voxel. Only depends on the world seed and the world position
	public bool Places(int worldX, int worldY, int worldZ, int worldSeed){
		return Roll(worldX, worldY, worldZ, worldSeed) < this.density;
	}

	/*
	Uniform roll in [0, 1) of a voxel. math.hash is only a weighted sum of its inputs, so neighbouring voxels get related values and its rolls
	draw regular lines. Every input goes through a full avalanche mix (lowbias32), so each voxel rolls independently of its neighbours
	*/
	private float Roll(int worldX, int worldY, int worldZ, int worldSeed){
		uint hash = Mix((uint)worldSeed ^ ((uint)this.index * 0x9E3779B9u));
		hash = Mix(hash ^ (uint)worldX);
		hash = Mix(hash ^ (uint)worldY);
		hash = Mix(hash ^ (uint)worldZ);

		return (hash >> 8) * (1f/16777216f);
	}

	private static uint Mix(uint hash){
		hash ^= hash >> 16;
		hash *= 0x7FEB352Du;
		hash ^= hash >> 15;
		hash *= 0x846CA68Bu;
		hash ^= hash >> 16;
		return hash;
	}
}
