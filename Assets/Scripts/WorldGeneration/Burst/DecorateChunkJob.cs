using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

/*
Decorates a chunk with the decoration rules of its biomes (see DecorationRule and BiomeLoader). Runs one column per index:
	1. Column rules use the column's own biome, which blends the biome borders on layers that blend them (see BiomeBlend).
	   The first matching LAYERS or LAYERS_RANDOM rule and the first matching CEILING_LAYERS rule apply, every matching SEA_SURFACE rule applies,
	   and REPLACE rules run last, where the first matching rule replaces a voxel
	2. The fluid floor of the layer (sand and clay under seas and lakes), or the riverbed of the column's biome under rivers (see RiverBed).
	   Columns under a river count as submerged for the column rules, but only columns under the sea get SEA_SURFACE rules
	3. FLUID_FILL rules use the chunk's own biome, so fluid bodies don't get walls where a column without the fluid meets them
	   3b. Fluid barriers: when a side neighbour fills the layer's fluid higher than this chunk, and this chunk's biome has a FLUID_BARRIER rule or the
	       neighbour's fill has a barrier, the air of this chunk's columns near that border becomes the barrier block, from above this chunk's own level
	       up to the neighbour's. Fluids flood tunnels and chasms that cross chunk borders, so this keeps them from meeting air from the side.
	       Every chunk seals its own side, so no chunk needs another one's voxels
	4. The FLUID_RIM rule of the column's own biome turns the voxels near the fluid into its block. The fluid can be in the neighbouring chunks,
	   so it is found with the rim height map and the fluid level of the biome of the chunk that owns each column (see HellRim)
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

	// Rivers carved into the chunk (see CarveRiversJob): surface+1 of the open river water over every column (0 for none) and its river type, indexed by x*Chunk.chunkWidth + z,
	// and the riverbed of every river type in every biome, indexed by biome*riverTypeCount + type
	[ReadOnly]
	public NativeArray<int2> riverMap;
	[ReadOnly]
	public NativeArray<RiverBedData> biomeRiverBeds;
	public int riverTypeCount;

	// Fluid rims (see HellRim): whether the chunk has any and the heights around the chunk
	public bool buildRim;
	[ReadOnly]
	public NativeArray<float> rimHeightMap;

	// Index in rules of the FLUID_FILL rule of every biome that fills the layer's fluid (-1 without one). Rims follow its level, and barriers come from it
	[ReadOnly]
	public NativeArray<int> fluidRules;

	// Shifts the patch noise of LAYERS_RANDOM picks away from the patch noise of the rule's own patch condition, which uses the same steps
	private const float PICK_OFFSET_X = 101.37f;
	private const float PICK_OFFSET_Z = 57.71f;

	// Same for the reach of the FLUID_RIM voxels
	private const float RIM_OFFSET_X = 43.19f;
	private const float RIM_OFFSET_Z = 211.53f;

	// Same for the width of the fluid barriers
	private const float BARRIER_OFFSET_X = 167.29f;
	private const float BARRIER_OFFSET_Z = 89.41f;

	public void Execute(int x){
		int2 chunkRules = biomeRules[biomes.xz];
		byte columnBiome;
		int ownBarrier = OwnBarrierRule(chunkRules);
		bool hasBarrier = HasBarrier(ownBarrier);
		NativeArray<float> rimDistance = default(NativeArray<float>);

		if(this.buildRim)
			rimDistance = new NativeArray<float>(Chunk.chunkDepth, Allocator.Temp, NativeArrayOptions.UninitializedMemory);

		for(int z=0; z < Chunk.chunkWidth; z++){
			if(this.blendBiomes)
				columnBiome = BiomeBlend.GetColumnBiome(pos.x*Chunk.chunkWidth+x, pos.z*Chunk.chunkWidth+z, pos, in biomes, blendNoise);
			else
				columnBiome = biomes.xz;

			DecorateColumn(x, z, biomeRules[columnBiome]);

			if(riverMap[x*Chunk.chunkWidth+z].x > 0)
				ApplyRiverBed(x, z, columnBiome, riverMap[x*Chunk.chunkWidth+z].y);
			else if(this.fluidFloor.enabled)
				ApplyFluidFloor(x, z);

			FillFluids(x, z, chunkRules);

			if(hasBarrier)
				ApplyFluidBarrier(x, z, ownBarrier);

			if(this.buildRim)
				ApplyFluidRim(x, z, biomeRules[columnBiome], rimDistance);
		}

		if(this.buildRim)
			rimDistance.Dispose();
	}

	private void DecorateColumn(int x, int z, int2 range){
		int height = (int)heightMap[x*(Chunk.chunkWidth+1)+z];
		bool underSea = height-1 < this.seaLevel;
		bool submerged = underSea || height-1 < riverMap[x*Chunk.chunkWidth+z].x - 1;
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
					// River water whose surface isn't the sea's is frozen by the rivers themselves (see CarveRiversJob.FreezeWater)
					if(underSea && (riverMap[x*Chunk.chunkWidth+z].x == 0 || riverMap[x*Chunk.chunkWidth+z].x - 1 == this.seaLevel) && InColumnPatch(in rule, x, z))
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

				if(rule.type != DecorationRuleType.REPLACE || !IsWhere(in rule, submerged, height) || !DecorationHelper.Replaces(in rule, block, ruleBlocks))
					continue;
				if(rule.maxDepth >= 0 && height-1-y > rule.maxDepth)
					continue;
				if(rule.exposedOnly && !IsExposed(index, y))
					continue;
				if(!DecorationHelper.InVoxelPatch(in rule, pos, x, y, z, patchNoise))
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

	// Bed of the column's biome under the open water of a river, which CarveRiversJob dug down to the column's height
	private void ApplyRiverBed(int x, int z, byte columnBiome, int type){
		int height = (int)heightMap[x*(Chunk.chunkWidth+1)+z];

		if(height <= 0 || height >= Chunk.chunkDepth)
			return;
		if(blockData[x*Chunk.chunkWidth*Chunk.chunkDepth+height*Chunk.chunkWidth+z] != this.fluid)
			return;

		RiverBed.Apply(blockData, x, z, height-1, pos.x*Chunk.chunkWidth+x, pos.z*Chunk.chunkWidth+z, biomeRiverBeds[columnBiome*this.riverTypeCount + type], in this.fluidFloor, patchNoise, this.fluid);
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

	/*
	Voxels of the column within the rule's reach of a fluid column become the rim block. A fluid column c reaches the voxels from rimBelow under its floor
	up to rimAbove over its fluid surface, and distance holds, for every height, how far the nearest fluid column reaching it is.
	Voxels above the column's own ground are fluid or air and never become rim, so only the walls of a shore have long spans
	*/
	private void ApplyFluidRim(int x, int z, int2 range, NativeArray<float> distance){
		int ruleIndex = -1;

		for(int i=range.x; i < range.x+range.y; i++){
			if(rules[i].type == DecorationRuleType.FLUID_RIM){
				ruleIndex = i;
				break;
			}
		}

		if(ruleIndex < 0)
			return;

		DecorationRule rule = rules[ruleIndex];
		int ownTop = (int)heightMap[x*(Chunk.chunkWidth+1)+z] - 1;
		int reach = (int)rule.rimMaxWidth;
		int spanBottom = 0;
		int spanTop = -1;
		int level, floor, bottom, top, index;
		float d;

		if(ownTop < 1)
			return;

		for(int dx=-reach; dx <= reach; dx++){
			for(int dz=-reach; dz <= reach; dz++){
				d = math.sqrt(dx*dx + dz*dz);

				if(d > rule.rimMaxWidth)
					continue;

				level = FluidLevel(x+dx, z+dz);

				if(level < 0)
					continue;

				floor = (int)rimHeightMap[HellRim.Index(x+dx, z+dz)];

				if(floor > level)
					continue;

				bottom = math.max(floor - rule.rimBelow, 1);
				top = math.min(level + rule.rimAbove, ownTop);

				if(bottom > top)
					continue;

				// Heights the span didn't cover yet start out of reach
				if(spanTop < spanBottom){
					for(int y=bottom; y <= top; y++)
						distance[y] = float.MaxValue;

					spanBottom = bottom;
					spanTop = top;
				}
				else{
					for(int y=bottom; y < spanBottom; y++)
						distance[y] = float.MaxValue;
					for(int y=spanTop+1; y <= top; y++)
						distance[y] = float.MaxValue;

					spanBottom = math.min(spanBottom, bottom);
					spanTop = math.max(spanTop, top);
				}

				for(int y=bottom; y <= top; y++)
					distance[y] = math.min(distance[y], d);
			}
		}

		for(int y=spanBottom; y <= spanTop; y++){
			d = distance[y];

			if(d > rule.rimMaxWidth)
				continue;

			index = x*Chunk.chunkWidth*Chunk.chunkDepth+y*Chunk.chunkWidth+z;

			if(!DecorationHelper.Replaces(in rule, blockData[index], ruleBlocks))
				continue;
			if(!DecorationHelper.InVoxelPatch(in rule, pos, x, y, z, patchNoise))
				continue;
			// Within the smallest width is always rim, so the reach noise is only sampled at the frayed edge
			if(d > rule.rimMinWidth && d > RimReach(in rule, x, y, z))
				continue;

			blockData[index] = rule.block;
		}
	}

	// FLUID_FILL level of the chunk that owns a column, in local coordinates (-HellRim.PAD to chunkWidth+HellRim.PAD), if the column holds the fluid
	private int FluidLevel(int x, int z){
		int dx = x < 0 ? -1 : (x >= Chunk.chunkWidth ? 1 : 0);
		int dz = z < 0 ? -1 : (z >= Chunk.chunkWidth ? 1 : 0);

		return BiomeFluidLevel(biomes.Get(dx, dz));
	}

	// FLUID_FILL level of a biome, or -1 if it doesn't fill the layer's fluid
	private int BiomeFluidLevel(byte biome){
		int index = fluidRules[biome];

		return index < 0 ? -1 : rules[index].level;
	}

	// Index in rules of the FLUID_BARRIER rule of the chunk's own biome, or -1 without one
	private int OwnBarrierRule(int2 range){
		for(int i=range.x; i < range.x+range.y; i++){
			if(rules[i].type == DecorationRuleType.FLUID_BARRIER)
				return i;
		}

		return -1;
	}

	// Whether this chunk builds a fluid barrier against any side neighbour
	private bool HasBarrier(int ownBarrier){
		int ownLevel = BiomeFluidLevel(biomes.xz);
		int level;
		DecorationRule rule;

		for(int side=0; side < 4; side++){
			if(SideBarrier(side, ownLevel, ownBarrier, out rule, out level))
				return true;
		}

		return false;
	}

	/*
	Side neighbours, in order: -X, +X, -Z and +Z. Water only meets another chunk across a face, so a chunk diagonal to one that fills its fluid
	doesn't need a barrier: the two chunks between them seal that corner from their own sides.
	A neighbour that fills the layer's fluid higher than this chunk (level) is sealed with this chunk's own FLUID_BARRIER rule if its biome has one,
	which lets the dry biome pick how its walls look, or else with the barrier of the neighbour's fill
	*/
	private bool SideBarrier(int side, int ownLevel, int ownBarrier, out DecorationRule rule, out int level){
		int dx = side == 0 ? -1 : (side == 1 ? 1 : 0);
		int dz = side == 2 ? -1 : (side == 3 ? 1 : 0);
		int index = fluidRules[biomes.Get(dx, dz)];

		rule = default(DecorationRule);
		level = -1;

		if(index < 0)
			return false;

		level = rules[index].level;

		if(level <= ownLevel)
			return false;

		rule = ownBarrier >= 0 ? rules[ownBarrier] : rules[index];
		return rule.barrierBlock != 0;
	}

	/*
	Air of the column near a side neighbour with a barrier becomes the barrier block, from above this chunk's own fluid level up to the neighbour's level.
	d is the distance from the column's centre to that border, so the border column (0.5) is always within the smallest width and the fluid never meets air.
	Sealed voxels are no longer air, so the other sides skip them
	*/
	private void ApplyFluidBarrier(int x, int z, int ownBarrier){
		int ownLevel = BiomeFluidLevel(biomes.xz);
		int index, level;
		float d;
		DecorationRule rule;

		for(int side=0; side < 4; side++){
			if(!SideBarrier(side, ownLevel, ownBarrier, out rule, out level))
				continue;

			if(side == 0)
				d = x + 0.5f;
			else if(side == 1)
				d = Chunk.chunkWidth - (x + 0.5f);
			else if(side == 2)
				d = z + 0.5f;
			else
				d = Chunk.chunkWidth - (z + 0.5f);

			if(d >= rule.barrierMaxWidth)
				continue;

			for(int y=math.max(ownLevel+1, 1); y <= level; y++){
				index = x*Chunk.chunkWidth*Chunk.chunkDepth+y*Chunk.chunkWidth+z;

				if(blockData[index] != 0)
					continue;
				// Within the smallest width is always sealed, so the width noise is only sampled at the frayed edge
				if(d >= rule.barrierMinWidth && d >= BarrierWidth(in rule, x, y, z))
					continue;

				blockData[index] = rule.barrierBlock;
			}
		}
	}

	private float BarrierWidth(in DecorationRule rule, int x, int y, int z){
		float noise = NoiseMaker.PatchNoise2D((pos.x*Chunk.chunkWidth+x)*rule.patchStep + (pos.y*Chunk.chunkDepth+y)*rule.patchYStep + BARRIER_OFFSET_X, (pos.z*Chunk.chunkWidth+z)*rule.patchStep + BARRIER_OFFSET_Z, patchNoise);
		float roll = PatchNoiseDistribution.ToUniform(noise, in patchDistribution);

		return math.lerp(rule.barrierMinWidth, rule.barrierMaxWidth, roll);
	}

	private float RimReach(in DecorationRule rule, int x, int y, int z){
		float noise = NoiseMaker.PatchNoise2D((pos.x*Chunk.chunkWidth+x)*rule.patchStep + (pos.y*Chunk.chunkDepth+y)*rule.patchYStep + RIM_OFFSET_X, (pos.z*Chunk.chunkWidth+z)*rule.patchStep + RIM_OFFSET_Z, patchNoise);
		float roll = PatchNoiseDistribution.ToUniform(noise, in patchDistribution);

		return math.lerp(rule.rimMinWidth, rule.rimMaxWidth, roll);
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

	// Whether the voxel touches air right above or below it
	private bool IsExposed(int index, int y){
		if(y < Chunk.chunkDepth-1 && blockData[index + Chunk.chunkWidth] == 0)
			return true;
		return blockData[index - Chunk.chunkWidth] == 0;
	}
}
