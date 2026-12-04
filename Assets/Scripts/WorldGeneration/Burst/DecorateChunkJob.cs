using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

/*
Decorates a chunk with the decoration rules of its biomes (see DecorationRule and BiomeLoader). Runs one column per index:
	1. Column rules use the column's own biome, which blends the biome borders on layers that blend them (see BiomeBlend).
	   The first matching LAYERS or LAYERS_RANDOM rule and the first matching CEILING_LAYERS rule apply, every matching SEA_SURFACE rule applies,
	   and REPLACE rules run last, where the first matching rule replaces a voxel
	2. The fluid floor of the layer (sand and clay under seas and lakes)
	3. FLUID_FILL rules use the chunk's own biome, so fluid bodies don't get walls where a column without the fluid meets them
*/
[BurstCompile]
public struct DecorateChunkJob : IJobParallelFor{
	[NativeDisableParallelForRestriction]
	public NativeArray<ushort> blockData;
	[ReadOnly]
	public NativeArray<float> heightMap;
	[ReadOnly]
	public NativeArray<float> ceilingMap;
	[ReadOnly]
	public NativeArray<byte> patchNoise;
	[ReadOnly]
	public NativeArray<byte> blendNoise;

	// Decoration rules of every biome (see BiomeLoader)
	[ReadOnly]
	public NativeArray<DecorationRule> rules;
	[ReadOnly]
	public NativeArray<int2> biomeRules;
	[ReadOnly]
	public NativeArray<ushort> ruleBlocks;
	[ReadOnly]
	public NativeArray<RandomLayer> randomLayers;
	[ReadOnly]
	public NativeArray<RandomLayerEntry> randomEntries;
	[ReadOnly]
	public NativeArray<float> patchDistribution;

	public ChunkPos pos;
	public BiomeNeighborhood biomes;

	// Generation profile of the layer (see WorldGenerationLoader)
	public bool blendBiomes;
	public bool hasCeiling;
	public int seaLevel;
	public ushort fluid;
	public FluidFloorData fluidFloor;

	// Shifts the patch noise of LAYERS_RANDOM picks away from the patch noise of the rule's own patch condition, which uses the same steps
	private const float PICK_OFFSET_X = 101.37f;
	private const float PICK_OFFSET_Z = 57.71f;

	public void Execute(int x){
		int2 chunkRules = biomeRules[biomes.xz];
		byte columnBiome;

		for(int z=0; z < Chunk.chunkWidth; z++){
			if(this.blendBiomes)
				columnBiome = BiomeBlend.GetColumnBiome(pos.x*Chunk.chunkWidth+x, pos.z*Chunk.chunkWidth+z, pos, in biomes, blendNoise);
			else
				columnBiome = biomes.xz;

			DecorateColumn(x, z, biomeRules[columnBiome]);

			if(this.fluidFloor.enabled)
				ApplyFluidFloor(x, z);

			FillFluids(x, z, chunkRules);
		}
	}

	private void DecorateColumn(int x, int z, int2 range){
		int height = (int)heightMap[x*(Chunk.chunkWidth+1)+z];
		bool submerged = height-1 < this.seaLevel;
		bool layersDone = false;
		bool ceilingDone = false;
		bool hasReplace = false;
		int replaceBottom = Chunk.chunkDepth;       // Lowest height any REPLACE rule of the column reaches
		DecorationRule rule;

		for(int i=range.x; i < range.x+range.y; i++){
			rule = rules[i];

			switch(rule.type){
				case DecorationRuleType.LAYERS:
					if(layersDone || !IsWhere(in rule, submerged, height) || !InColumnPatch(in rule, x, z))
						break;

					ApplyLayers(x, z, in rule, height);
					layersDone = true;
					break;

				case DecorationRuleType.LAYERS_RANDOM:
					if(layersDone || !IsWhere(in rule, submerged, height) || !InColumnPatch(in rule, x, z))
						break;

					ApplyRandomLayers(x, z, in rule, height);
					layersDone = true;
					break;

				case DecorationRuleType.CEILING_LAYERS:
					if(ceilingDone || !this.hasCeiling || !IsWhere(in rule, submerged, height) || !InColumnPatch(in rule, x, z))
						break;

					ApplyCeilingLayers(x, z, in rule);
					ceilingDone = true;
					break;

				case DecorationRuleType.SEA_SURFACE:
					if(submerged && InColumnPatch(in rule, x, z))
						blockData[x*Chunk.chunkWidth*Chunk.chunkDepth+this.seaLevel*Chunk.chunkWidth+z] = rule.block;
					break;

				case DecorationRuleType.REPLACE:
					hasReplace = true;
					replaceBottom = math.min(replaceBottom, rule.maxDepth < 0 ? 1 : height-1-rule.maxDepth);
					break;
			}
		}

		if(hasReplace)
			ApplyReplace(x, z, range, height, submerged, replaceBottom);
	}

	// Stack from the top voxel of the column down. Fluid voxels may count as stack voxels without being replaced
	private void ApplyLayers(int x, int z, in DecorationRule rule, int height){
		int depth = 0;
		int index;

		for(int y=height-1; y > 0; y--){
			index = x*Chunk.chunkWidth*Chunk.chunkDepth+y*Chunk.chunkWidth+z;

			if(!(rule.skipFluid && blockData[index] == this.fluid))
				blockData[index] = ruleBlocks[rule.blockOffset + depth];

			depth++;

			if(depth >= rule.blockCount)
				break;
		}
	}

	// Same stack as ApplyLayers, but every voxel picks the block of its layer with a uniform roll made from the patch noise
	private void ApplyRandomLayers(int x, int z, in DecorationRule rule, int height){
		int layer = 0;
		int depth = 0;
		int index;
		RandomLayer current = randomLayers[rule.blockOffset];

		for(int y=height-1; y > 0; y--){
			index = x*Chunk.chunkWidth*Chunk.chunkDepth+y*Chunk.chunkWidth+z;

			if(!(rule.skipFluid && blockData[index] == this.fluid))
				blockData[index] = PickRandomBlock(in rule, in current, x, y, z);

			depth++;

			if(depth >= current.depth){
				layer++;
				depth = 0;

				if(layer >= rule.blockCount)
					break;

				current = randomLayers[rule.blockOffset + layer];
			}
		}
	}

	private ushort PickRandomBlock(in DecorationRule rule, in RandomLayer layer, int x, int y, int z){
		if(layer.entryCount == 1)
			return randomEntries[layer.entryOffset].block;

		float noise = NoiseMaker.PatchNoise2D((pos.x*Chunk.chunkWidth+x)*rule.patchStep + (pos.y*Chunk.chunkDepth+y)*rule.patchYStep + PICK_OFFSET_X, (pos.z*Chunk.chunkWidth+z)*rule.patchStep + PICK_OFFSET_Z, patchNoise);
		float roll = PatchNoiseDistribution.ToUniform(noise, in patchDistribution);

		for(int i=0; i < layer.entryCount-1; i++){
			if(roll < randomEntries[layer.entryOffset + i].threshold)
				return randomEntries[layer.entryOffset + i].block;
		}

		return randomEntries[layer.entryOffset + layer.entryCount-1].block;
	}

	// Stack from the bottom voxel of the ceiling up
	private void ApplyCeilingLayers(int x, int z, in DecorationRule rule){
		int depth = 0;
		int index;

		for(int y=(int)ceilingMap[x*(Chunk.chunkWidth+1)+z]; y < Chunk.chunkDepth; y++){
			index = x*Chunk.chunkWidth*Chunk.chunkDepth+y*Chunk.chunkWidth+z;

			if(!(rule.skipFluid && blockData[index] == this.fluid))
				blockData[index] = ruleBlocks[rule.blockOffset + depth];

			depth++;

			if(depth >= rule.blockCount)
				break;
		}
	}

	// Only visits the voxels down to the lowest one a rule can reach (bottom), so rules with a depth limit skip the rest of the column
	private void ApplyReplace(int x, int z, int2 range, int height, bool submerged, int bottom){
		int index;
		ushort block;
		DecorationRule rule;

		for(int y=height-1; y >= math.max(bottom, 1); y--){
			index = x*Chunk.chunkWidth*Chunk.chunkDepth+y*Chunk.chunkWidth+z;
			block = blockData[index];

			for(int i=range.x; i < range.x+range.y; i++){
				rule = rules[i];

				if(rule.type != DecorationRuleType.REPLACE || !IsWhere(in rule, submerged, height) || !Replaces(in rule, block))
					continue;
				if(rule.maxDepth >= 0 && height-1-y > rule.maxDepth)
					continue;
				if(rule.exposedOnly && !IsExposed(index, y))
					continue;
				if(!InVoxelPatch(in rule, x, y, z))
					continue;

				blockData[index] = rule.block;
				break;
			}
		}
	}

	// Sand and clay under the fluid bodies of the layer
	private void ApplyFluidFloor(int x, int z){
		int height = (int)heightMap[x*(Chunk.chunkWidth+1)+z];
		int depth = 0;
		int index;
		bool hasClay;

		if(height >= Chunk.chunkDepth)
			return;
		if(blockData[x*Chunk.chunkWidth*Chunk.chunkDepth+height*Chunk.chunkWidth+z] != this.fluid)
			return;

		hasClay = FluidFloor.HasClayPatch(pos.x*Chunk.chunkWidth+x, pos.z*Chunk.chunkWidth+z, fluidFloor.clayPatchThreshold, in fluidFloor, patchNoise);

		for(int y=height-1; y > 0; y--){
			index = x*Chunk.chunkWidth*Chunk.chunkDepth+y*Chunk.chunkWidth+z;

			if(blockData[index] != this.fluid){
				depth++;
				blockData[index] = fluidFloor.floorBlock;

				if(hasClay && y >= fluidFloor.clayMinHeight && y <= fluidFloor.clayMaxHeight && FluidFloor.IsClayVoxel(x, y, z, in fluidFloor, patchNoise))
					blockData[index] = fluidFloor.clayBlock;
			}

			if(depth == fluidFloor.depth)
				break;
		}
	}

	private void FillFluids(int x, int z, int2 range){
		DecorationRule rule;
		int height;

		for(int i=range.x; i < range.x+range.y; i++){
			rule = rules[i];

			if(rule.type != DecorationRuleType.FLUID_FILL)
				continue;
			if(rule.onlyAtBorders && biomes.IsUniform())
				continue;

			if(rule.fillMode == FluidFillMode.FROM_FLOOR){
				height = (int)heightMap[x*(Chunk.chunkWidth+1)+z];

				for(int y=height; y <= rule.level; y++)
					blockData[x*Chunk.chunkWidth*Chunk.chunkDepth+y*Chunk.chunkWidth+z] = rule.block;
			}
			else{
				for(int y=rule.level; y > 0; y--){
					if(blockData[x*Chunk.chunkWidth*Chunk.chunkDepth+y*Chunk.chunkWidth+z] == 0)
						blockData[x*Chunk.chunkWidth*Chunk.chunkDepth+y*Chunk.chunkWidth+z] = rule.block;
				}
			}
		}
	}

	// height is the column's height map value: its top ground voxel is at height-1
	private bool IsWhere(in DecorationRule rule, bool submerged, int height){
		if(rule.where == DecorationWhere.ABOVE_SEA)
			return !submerged;
		if(rule.where == DecorationWhere.BELOW_SEA)
			return submerged;
		if(rule.where == DecorationWhere.ABOVE_HEIGHT)
			return height-1 >= rule.whereHeight;
		return true;
	}

	private bool InColumnPatch(in DecorationRule rule, int x, int z){
		if(!rule.hasPatch)
			return true;

		float value = NoiseMaker.PatchNoise2D((pos.x*Chunk.chunkWidth+x)*rule.patchStep, (pos.z*Chunk.chunkWidth+z)*rule.patchStep, patchNoise);
		return value >= rule.patchMin && value <= rule.patchMax;
	}

	// The Y position shifts the patch noise along X, so patches change with depth too
	private bool InVoxelPatch(in DecorationRule rule, int x, int y, int z){
		if(!rule.hasPatch)
			return true;

		float value = NoiseMaker.PatchNoise2D((pos.x*Chunk.chunkWidth+x)*rule.patchStep + (pos.y*Chunk.chunkDepth+y)*rule.patchYStep, (pos.z*Chunk.chunkWidth+z)*rule.patchStep, patchNoise);
		return value >= rule.patchMin && value <= rule.patchMax;
	}

	private bool Replaces(in DecorationRule rule, ushort block){
		for(int i=0; i < rule.blockCount; i++){
			if(ruleBlocks[rule.blockOffset + i] == block)
				return true;
		}
		return false;
	}

	// Whether the voxel touches air right above or below it
	private bool IsExposed(int index, int y){
		if(y < Chunk.chunkDepth-1 && blockData[index + Chunk.chunkWidth] == 0)
			return true;
		return blockData[index - Chunk.chunkWidth] == 0;
	}
}
