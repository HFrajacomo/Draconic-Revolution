using Unity.Mathematics;

/*
A foliage rule of a biome, like grass blades (see FoliageGenerator). Built by the BiomeLoader from the biome's "foliage" section. Server only.
The rule places its block over "density" (0 to 1) of the ground voxels it grows on, spread evenly: every voxel rolls on its own, with no patches or clumps.
Rules with "under" only count the ground that has one of its voxels above it, so sticks are only found under trees.
Rules with "near" only count the ground close to rock that shows on the surface, so pebbles are only found around it
*/
public class FoliageRule{
	// How far up the voxels of "under" are looked for. Higher than any tree
	private static readonly int UNDER_SEARCH_HEIGHT = 64;
	// The voxels of "near" are only looked for in the chunk and the ones next to it
	public static readonly int MAX_NEAR_DISTANCE = Chunk.chunkWidth;
	// How far below the ground the voxels of "near" can be. Pebbles fall from rocks, so they aren't found above them
	private static readonly int NEAR_MAX_DROP = 1;

	public ushort block;
	public ushort[] growsOn;
	public ushort[] under; // Null in rules that grow anywhere
	public ushort[] near; // Null in rules that grow anywhere
	public int nearDistance; // Blocks, up to MAX_NEAR_DISTANCE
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

	// Whether the column has a voxel of "under" above the voxel at index, which is at height. Always true without "under"
	public bool IsUnder(ushort[] blocks, int index, int height){
		if(this.under == null)
			return true;

		int top = height + UNDER_SEARCH_HEIGHT;
		ushort voxel;

		if(top >= Chunk.chunkDepth)
			top = Chunk.chunkDepth - 1;

		for(int y=height+1; y <= top; y++){
			index += Chunk.chunkWidth;
			voxel = blocks[index];

			// Most of the column is air
			if(voxel == 0)
				continue;

			for(int i=0; i < this.under.Length; i++){
				if(this.under[i] == voxel)
					return true;
			}
		}
		return false;
	}

	/*
	Whether a voxel of "near" is on the surface up to nearDistance from a column whose ground ends at height. Always true without "near".
	nearMaps are the maps of the 3x3 chunks around it (see FoliageGenerator.BuildNearMap), or null when none of them has any
	*/
	public bool IsNear(int[][] nearMaps, int x, int z, int height){
		if(this.near == null)
			return true;
		if(nearMaps == null)
			return false;

		int[] map;
		int nearX, nearZ, entry;

		for(int dx=-this.nearDistance; dx <= this.nearDistance; dx++){
			for(int dz=-this.nearDistance; dz <= this.nearDistance; dz++){
				if(dx*dx + dz*dz > this.nearDistance*this.nearDistance)
					continue;

				// From 0 to 3 chunks, where the chunk itself is the one in the middle
				nearX = x + dx + Chunk.chunkWidth;
				nearZ = z + dz + Chunk.chunkWidth;
				map = nearMaps[(nearX / Chunk.chunkWidth)*3 + nearZ / Chunk.chunkWidth];

				if(map == null)
					continue;

				entry = map[(nearX % Chunk.chunkWidth)*Chunk.chunkWidth + nearZ % Chunk.chunkWidth];

				if(entry == 0 || FoliageGenerator.GetNearHeight(entry) < height - NEAR_MAX_DROP)
					continue;

				for(int i=0; i < this.near.Length; i++){
					if(this.near[i] == FoliageGenerator.GetNearVoxel(entry))
						return true;
				}
			}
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
