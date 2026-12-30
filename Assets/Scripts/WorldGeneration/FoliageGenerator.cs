using Unity.Collections;

/*
Places the foliage of a chunk, like grass blades, the sticks under trees and the pebbles around rocks, with the foliage rules of its biomes (see FoliageRule).
Runs in WorldGenerator.FinishChunk after every structure was applied, so foliage only grows where the final ground is one of the voxels a rule grows on
and the voxel above it is air: gravel patches, tree trunks, bushes and seas never get any.
Every column uses its own biome (see BiomeBlend), so the foliage changes through biome borders like the decoration does.
On the Surface, only the top ground voxel of a column (its height map, after outcrops and caves) gets foliage, so cave floors never do.
The other layers have no open ground, so there every floor of a column gets it.
Rolls only depend on the world seed and the world position, so the same seed always gives the same foliage, whatever order chunks are generated in
*/
public static class FoliageGenerator{
	// nearMaps are the maps of the 3x3 chunks around the chunk (see BuildNearMap), indexed by (x+1)*3 + (z+1). Null when none has any
	public static void Apply(ChunkPos pos, ushort[] blocks, float[] heightMap, in BiomeNeighborhood biomes, NativeArray<byte> blendNoise, int[][] nearMaps, int worldSeed){
		if(!HasFoliage(in biomes))
			return;

		bool isSurface = pos.y == (byte)ChunkDepthID.SURFACE;
		bool blend = WorldGenerationLoader.BlendsBiomeBorders((ChunkDepthID)pos.y);
		FoliageRule[] rules;
		byte biome;
		int height, column, worldX, worldZ;

		for(int x=0; x < Chunk.chunkWidth; x++){
			worldX = pos.x*Chunk.chunkWidth + x;

			for(int z=0; z < Chunk.chunkWidth; z++){
				worldZ = pos.z*Chunk.chunkWidth + z;
				biome = blend ? BiomeBlend.GetColumnBiome(worldX, worldZ, pos, in biomes, blendNoise) : biomes.xz;
				rules = BiomeLoader.GetBiome(biome).foliage;

				if(rules == null)
					continue;

				column = x*Chunk.chunkWidth*Chunk.chunkDepth + z;

				if(isSurface){
					// The foliage goes in the voxel at height, right above the top ground voxel
					height = (int)heightMap[x*(Chunk.chunkWidth+1)+z];

					if(height >= 2 && height < Chunk.chunkDepth)
						Place(rules, blocks, column, nearMaps, x, height, z, worldX, worldZ, worldSeed);

					continue;
				}

				for(int y=2; y < Chunk.chunkDepth; y++)
					Place(rules, blocks, column, nearMaps, x, y, z, worldX, worldZ, worldSeed);
			}
		}
	}

	// Places foliage in the voxel at y of a column (the index of its lowest voxel), if it's air with ground below it. The first rule that places its block wins
	private static void Place(FoliageRule[] rules, ushort[] blocks, int column, int[][] nearMaps, int x, int y, int z, int worldX, int worldZ, int worldSeed){
		int index = column + y*Chunk.chunkWidth;
		ushort ground = blocks[index - Chunk.chunkWidth];
		FoliageRule rule;

		if(blocks[index] != 0 || ground == 0)
			return;

		for(int i=0; i < rules.Length; i++){
			rule = rules[i];

			if(!rule.GrowsOn(ground))
				continue;
			if(!rule.Places(worldX, y, worldZ, worldSeed))
				continue;
			// Last, since they go through many voxels
			if(!rule.IsUnder(blocks, index, y) || !rule.IsNear(nearMaps, x, z, y))
				continue;

			blocks[index] = rule.block;
			return;
		}
	}

	/*
	Where the terrain of a Surface chunk has voxels that the "near" of any foliage rule looks for, like the rock of outcrops and bare mountains.
	Has one entry per column (x*Chunk.chunkWidth + z), with the voxel (GetNearVoxel) and the height its ground ends at (GetNearHeight), or 0 without any.
	Null when no column has any. The StructurePlanner keeps it with the structures of the chunk, so the chunks next to it can read it
	*/
	public static int[] BuildNearMap(ProtoChunk proto){
		if(proto.pos.y != (byte)ChunkDepthID.SURFACE || !BiomeLoader.HasNearVoxels())
			return null;

		int[] map = null;
		ushort voxel;
		int height, index, heightIndex;

		for(int x=0; x < Chunk.chunkWidth; x++){
			for(int z=0; z < Chunk.chunkWidth; z++){
				heightIndex = x*(Chunk.chunkWidth+1)+z;
				height = (int)proto.heightMap[heightIndex];

				if(height < 2 || height >= Chunk.chunkDepth)
					continue;

				index = x*Chunk.chunkWidth*Chunk.chunkDepth + (height-1)*Chunk.chunkWidth + z;
				voxel = proto.voxels[index];

				// Outcrops can have a layer of grass or snow on top (see GenerateOutcropsJob)
				if(!BiomeLoader.IsNearVoxel(voxel) && height > (int)proto.groundMap[heightIndex])
					voxel = proto.voxels[index - Chunk.chunkWidth];

				if(!BiomeLoader.IsNearVoxel(voxel))
					continue;

				if(map == null)
					map = new int[Chunk.chunkWidth*Chunk.chunkWidth];

				map[x*Chunk.chunkWidth+z] = voxel | (height << 16);
			}
		}

		return map;
	}

	public static ushort GetNearVoxel(int entry){return (ushort)(entry & 0xFFFF);}
	public static int GetNearHeight(int entry){return entry >> 16;}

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
