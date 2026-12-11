using Unity.Collections;

/*
Places the foliage of a Surface chunk, like grass blades, with the foliage rules of its biomes (see FoliageRule).
Runs in WorldGenerator.FinishChunk after every structure was applied, so foliage only grows where the final ground is one of the voxels a rule grows on
and the voxel above it is air: gravel patches, tree trunks, bushes and seas never get any.
Every column uses its own biome (see BiomeBlend), so the foliage changes through biome borders like the decoration does.
Only the top ground voxel of a column (its height map, after outcrops and caves) gets foliage, so cave floors never do.
Rolls only depend on the world seed and the world position, so the same seed always gives the same foliage, whatever order chunks are generated in
*/
public static class FoliageGenerator{
	public static void Apply(ChunkPos pos, ushort[] blocks, float[] heightMap, in BiomeNeighborhood biomes, NativeArray<byte> blendNoise, int worldSeed){
		if(pos.y != (byte)ChunkDepthID.SURFACE || !HasFoliage(in biomes))
			return;

		bool blend = WorldGenerationLoader.BlendsBiomeBorders(ChunkDepthID.SURFACE);
		FoliageRule[] rules;
		FoliageRule rule;
		ushort ground;
		byte biome;
		int height, index, worldX, worldZ;

		for(int x=0; x < Chunk.chunkWidth; x++){
			worldX = pos.x*Chunk.chunkWidth + x;

			for(int z=0; z < Chunk.chunkWidth; z++){
				height = (int)heightMap[x*(Chunk.chunkWidth+1)+z];

				// The foliage goes in the voxel at height, right above the top ground voxel
				if(height < 2 || height >= Chunk.chunkDepth)
					continue;

				index = x*Chunk.chunkWidth*Chunk.chunkDepth + height*Chunk.chunkWidth + z;

				if(blocks[index] != 0)
					continue;

				ground = blocks[index - Chunk.chunkWidth];
				worldZ = pos.z*Chunk.chunkWidth + z;
				biome = blend ? BiomeBlend.GetColumnBiome(worldX, worldZ, pos, in biomes, blendNoise) : biomes.xz;
				rules = BiomeLoader.GetBiome(biome).foliage;

				if(rules == null)
					continue;

				// The first rule that places its block wins
				for(int i=0; i < rules.Length; i++){
					rule = rules[i];

					if(!rule.GrowsOn(ground))
						continue;
					if(!rule.Places(worldX, height, worldZ, worldSeed))
						continue;

					blocks[index] = rule.block;
					break;
				}
			}
		}
	}

	// Whether any biome a column of the chunk can take has foliage
	private static bool HasFoliage(in BiomeNeighborhood biomes){
		for(int dx=-1; dx <= 1; dx++){
			for(int dz=-1; dz <= 1; dz++){
				if(BiomeLoader.GetBiome(biomes.Get(dx, dz)).foliage != null)
					return true;
			}
		}
		return false;
	}
}
