using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

/*
Covers the floors, walls and ceilings of caves with the CAVE_COVER rules of the biomes' caveDecoration (see the Cave Decoration section of World_Generation.md).
Runs after both cave systems (NoiseCaves and PerlinWormCaves), so it sees their final shape, and runs one X column per index.
A voxel is covered when one of the rules of its column's biome replaces it and it touches cave air on one of the rule's faces:
	- FLOOR: cave air above it, up to the rule's depth through solid voxels
	- CEILING: cave air below it, up to the rule's depth through solid voxels
	- WALL: cave air on one of its 4 sides, inside the chunk
The first matching rule wins, like REPLACE rules. On the Surface, cave air is air below the top voxel of its column, so shafts open to the sky aren't covered.
In other layers every air voxel is cave air. Fluids are never cave air, so flooded caves aren't covered.
Only solid voxels are swapped for other solid voxels, so which voxels are air never changes: reading the columns of other indices doesn't depend on timing,
and the height map stays the same
*/
[BurstCompile]
public struct DecorateCavesJob : IJobParallelFor{
	public const int MAX_DEPTH = 4;			// Deepest a floor or ceiling cover can be

	[NativeDisableParallelForRestriction]
	public NativeArray<ushort> blockData;
	[ReadOnly]
	public NativeArray<byte> patchNoise;
	[ReadOnly]
	public NativeArray<byte> blendNoise;

	// Rules of every biome (see BiomeLoader). biomeCaveRules has the range of the CAVE_COVER rules of each biome
	[ReadOnly]
	public NativeArray<DecorationRule> rules;
	[ReadOnly]
	public NativeArray<int2> biomeCaveRules;
	[ReadOnly]
	public NativeArray<ushort> ruleBlocks;

	public ChunkPos pos;
	public BiomeNeighborhood biomes;
	public bool blendBiomes;
	public bool requireCover;			// Surface: only air below the top voxel of its column is cave air
	public ushort fluid;				// Fluid of the layer, which covers stop at

	public void Execute(int x){
		NativeArray<int> tops = default(NativeArray<int>);
		byte columnBiome;
		int2 range;

		// Top voxel of the columns x-1, x and x+1, which the voxels of this column look at
		if(this.requireCover){
			tops = new NativeArray<int>(3*Chunk.chunkWidth, Allocator.Temp, NativeArrayOptions.UninitializedMemory);

			for(int dx=-1; dx <= 1; dx++){
				if(x+dx < 0 || x+dx >= Chunk.chunkWidth)
					continue;

				for(int z=0; z < Chunk.chunkWidth; z++)
					tops[(dx+1)*Chunk.chunkWidth + z] = Top(x+dx, z);
			}
		}

		for(int z=0; z < Chunk.chunkWidth; z++){
			if(this.blendBiomes)
				columnBiome = BiomeBlend.GetColumnBiome(pos.x*Chunk.chunkWidth+x, pos.z*Chunk.chunkWidth+z, pos, in biomes, blendNoise);
			else
				columnBiome = biomes.xz;

			range = biomeCaveRules[columnBiome];

			if(range.y > 0)
				DecorateColumn(x, z, range, tops);
		}

		if(this.requireCover)
			tops.Dispose();
	}

	private void DecorateColumn(int x, int z, int2 range, NativeArray<int> tops){
		int maxDepth = 1;
		int index, up, down;
		bool wall;
		ushort block;
		DecorationRule rule;

		for(int i=range.x; i < range.x+range.y; i++)
			maxDepth = math.max(maxDepth, rules[i].caveDepth);

		for(int y=1; y < Chunk.chunkDepth; y++){
			index = x*Chunk.chunkWidth*Chunk.chunkDepth + y*Chunk.chunkWidth + z;
			block = blockData[index];

			if(block == 0 || block == this.fluid || !AnyReplaces(range, block))
				continue;

			up = CaveAirAbove(x, y, z, maxDepth, tops);
			down = CaveAirBelow(x, y, z, maxDepth, tops);
			wall = IsWall(x, y, z, tops);

			if(up == 0 && down == 0 && !wall)
				continue;

			for(int i=range.x; i < range.x+range.y; i++){
				rule = rules[i];

				if(!DecorationHelper.Replaces(in rule, block, ruleBlocks))
					continue;
				if(!Faces(in rule, up, down, wall))
					continue;
				if(!DecorationHelper.InVoxelPatch(in rule, pos, x, y, z, patchNoise))
					continue;

				blockData[index] = rule.block;
				break;
			}
		}
	}

	// Whether the voxel touches cave air on one of the rule's faces
	private bool Faces(in DecorationRule rule, int up, int down, bool wall){
		if((rule.caveFaces & (byte)CaveFace.FLOOR) != 0 && up > 0 && up <= rule.caveDepth)
			return true;
		if((rule.caveFaces & (byte)CaveFace.CEILING) != 0 && down > 0 && down <= rule.caveDepth)
			return true;
		return (rule.caveFaces & (byte)CaveFace.WALL) != 0 && wall;
	}

	private bool AnyReplaces(int2 range, ushort block){
		for(int i=range.x; i < range.x+range.y; i++){
			if(DecorationHelper.Replaces(rules[i], block, ruleBlocks))
				return true;
		}
		return false;
	}

	// Voxels up to the nearest cave air above, through solid voxels (1 is right above), or 0 if there is none within depth
	private int CaveAirAbove(int x, int y, int z, int depth, NativeArray<int> tops){
		ushort block;

		for(int k=1; k <= depth && y+k < Chunk.chunkDepth; k++){
			block = blockData[x*Chunk.chunkWidth*Chunk.chunkDepth + (y+k)*Chunk.chunkWidth + z];

			if(block == 0)
				return IsCovered(x, x, y+k, z, tops) ? k : 0;
			if(block == this.fluid)
				return 0;
		}

		return 0;
	}

	// Same as CaveAirAbove, below the voxel
	private int CaveAirBelow(int x, int y, int z, int depth, NativeArray<int> tops){
		ushort block;

		for(int k=1; k <= depth && y-k >= 0; k++){
			block = blockData[x*Chunk.chunkWidth*Chunk.chunkDepth + (y-k)*Chunk.chunkWidth + z];

			if(block == 0)
				return IsCovered(x, x, y-k, z, tops) ? k : 0;
			if(block == this.fluid)
				return 0;
		}

		return 0;
	}

	// Whether a side neighbour inside the chunk is cave air. Neighbours in other chunks aren't known here, so they never count
	private bool IsWall(int x, int y, int z, NativeArray<int> tops){
		if(x > 0 && IsCaveAir(x, x-1, y, z, tops))
			return true;
		if(x < Chunk.chunkWidth-1 && IsCaveAir(x, x+1, y, z, tops))
			return true;
		if(z > 0 && IsCaveAir(x, x, y, z-1, tops))
			return true;
		return z < Chunk.chunkWidth-1 && IsCaveAir(x, x, y, z+1, tops);
	}

	// cx is the column of the job index, which tops are relative to
	private bool IsCaveAir(int cx, int x, int y, int z, NativeArray<int> tops){
		return blockData[x*Chunk.chunkWidth*Chunk.chunkDepth + y*Chunk.chunkWidth + z] == 0 && IsCovered(cx, x, y, z, tops);
	}

	// Whether an air voxel is under the top voxel of its column. Always true outside the Surface
	private bool IsCovered(int cx, int x, int y, int z, NativeArray<int> tops){
		if(!this.requireCover)
			return true;

		return y < tops[(x - cx + 1)*Chunk.chunkWidth + z];
	}

	// Highest voxel of a column that isn't air, or -1 if it has none
	private int Top(int x, int z){
		for(int y=Chunk.chunkDepth-1; y >= 0; y--){
			if(blockData[x*Chunk.chunkWidth*Chunk.chunkDepth + y*Chunk.chunkWidth + z] != 0)
				return y;
		}

		return -1;
	}
}
