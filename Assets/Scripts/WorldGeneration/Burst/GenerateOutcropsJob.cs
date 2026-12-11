using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

/*
Raises a rock outcrop over the ground of the Surface (see OutcropSite, OutcropShape and OUTCROPS.json). Only scheduled for chunks an outcrop reaches.
Runs after decoration and before caves, one X per index:
	1. Shape: the rock above the ground, by the style of the outcrop (BEDDED, BLOCKY or BOULDER)
	2. Root: the ground right under the rock becomes the same rock, so it looks like exposed bedrock
	3. Cover: some of the tops get the voxel that was on top of the column, like grass or snow
The height map is updated, so caves and structures use the top of the outcrop as ground. Submerged columns are skipped

OASIS outcrops dig a pond into the ground instead (see PlaceOasis). Caves don't dig under its water, since they keep away from fluids
*/
[BurstCompile]
public struct GenerateOutcropsJob : IJobParallelFor{
	[NativeDisableParallelForRestriction]
	public NativeArray<ushort> blockData;
	[NativeDisableParallelForRestriction]
	public NativeArray<float> heightMap;

	[ReadOnly]
	public NativeArray<byte> rockNoise;
	[ReadOnly]
	public NativeArray<byte> patchNoise;

	// Floor of the seas of the Surface, also used under the water of the oases
	public FluidFloorData fluidFloor;

	public OutcropData outcrop;
	public OutcropSite site;
	public ChunkPos pos;

	// Generation profile of the Surface (see WorldGenerationLoader)
	public int seaLevel;
	public int maxHeight;
	public ushort fill;
	public ushort fluid;

	private const float COVER_STEP = 0.13f;

	public void Execute(int x){
		float2 offset;
		ushort ground;
		int height, top;

		for(int z=0; z < Chunk.chunkWidth; z++){
			height = (int)heightMap[x*(Chunk.chunkWidth+1)+z];
			offset = new float2(pos.x*Chunk.chunkWidth+x - site.center.x, pos.z*Chunk.chunkWidth+z - site.center.y);

			// Oases also reshape submerged columns, so their shore never has a gap
			if(outcrop.style == OutcropStyle.OASIS){
				if(height < this.maxHeight && math.lengthsq(offset) <= site.reach*site.reach)
					heightMap[x*(Chunk.chunkWidth+1)+z] = PlaceOasis(x, z, height, offset);

				continue;
			}

			if(height-1 < this.seaLevel || height >= this.maxHeight || math.lengthsq(offset) > site.reach*site.reach)
				continue;

			ground = blockData[GetIndex(x, height-1, z)];

			if(outcrop.style == OutcropStyle.BEDDED)
				top = PlaceBedded(x, z, height, offset);
			else if(outcrop.style == OutcropStyle.BOULDER)
				top = PlaceBoulder(x, z, height, offset);
			else
				top = PlaceBlocky(x, z, height, offset);

			if(top <= height)
				continue;

			if(HasCover(offset, ground))
				blockData[GetIndex(x, top-1, z)] = ground;

			heightMap[x*(Chunk.chunkWidth+1)+z] = top;
		}
	}

	// Returns the height of the column with the outcrop
	private int PlaceBedded(int x, int z, int height, float2 offset){
		BeddedColumn column = OutcropShape.GetBeddedColumn(site.ToLocal(offset), height, in site, in outcrop, rockNoise);
		int top = height;
		int end = math.min(column.top, this.maxHeight);
		int support = -1;
		bool inRun = false;
		bool supported = false;

		for(int y=height; y < end; y++){
			if(!OutcropShape.IsBeddedSolid(y, ref column, in site, in outcrop)){
				inRun = false;
				continue;
			}

			// Voxels with nothing below them must rest against a neighbor column
			if(!inRun){
				inRun = true;
				supported = y == height;

				if(!supported){
					if(support < 0)
						support = GetSupport(height, offset);

					supported = support > y;
				}
			}

			if(!supported)
				continue;

			if(y == height)
				PlaceRoot(x, z, height);

			// The band around the top bed and the lines between beds can be other blocks. The band wins, so it stays closed
			if(outcrop.bedded.rimWidth > 0f && OutcropShape.IsBeddedRim(y, ref column, in site, in outcrop))
				blockData[GetIndex(x, y, z)] = outcrop.bedded.rimBlock;
			else if(outcrop.bedded.hasInsetBlock && OutcropShape.IsBedLine(y, in column, in site, in outcrop))
				blockData[GetIndex(x, y, z)] = outcrop.bedded.insetBlock;
			else
				blockData[GetIndex(x, y, z)] = outcrop.block;

			top = y+1;
		}

		return top;
	}

	// Height up to which at least one of the neighbor columns is solid from the ground
	private int GetSupport(int height, float2 offset){
		int support = OutcropShape.BeddedSupport(site.ToLocal(offset + new float2(1f, 0f)), height, in site, in outcrop, rockNoise);

		support = math.max(support, OutcropShape.BeddedSupport(site.ToLocal(offset + new float2(-1f, 0f)), height, in site, in outcrop, rockNoise));
		support = math.max(support, OutcropShape.BeddedSupport(site.ToLocal(offset + new float2(0f, 1f)), height, in site, in outcrop, rockNoise));
		support = math.max(support, OutcropShape.BeddedSupport(site.ToLocal(offset + new float2(0f, -1f)), height, in site, in outcrop, rockNoise));

		return math.max(support, 0);
	}

	// Returns the height of the column with the outcrop
	private int PlaceBlocky(int x, int z, int height, float2 offset){
		BlockyColumn column = OutcropShape.GetBlockyColumn(site.ToLocal(offset), in site, in outcrop, rockNoise);
		int top = height;

		if(column.height > 0 || column.slab || (column.boulderEnd > 0 && column.boulderStart == 0))
			PlaceRoot(x, z, height);

		for(int y=height; y < math.min(height + column.height, this.maxHeight); y++){
			blockData[GetIndex(x, y, z)] = outcrop.block;
			top = y+1;
		}

		for(int y=height + column.boulderStart; y < math.min(height + column.boulderEnd, this.maxHeight); y++){
			blockData[GetIndex(x, y, z)] = outcrop.block;
			top = math.max(top, y+1);
		}

		return top;
	}

	// Returns the height of the column with the outcrop. Columns under the rim of the boulder keep their ground, without a root
	private int PlaceBoulder(int x, int z, int height, float2 offset){
		BoulderColumn column = OutcropShape.GetBoulderColumn(site.ToLocal(offset), height, in site, in outcrop, rockNoise);
		int end = math.min(column.end, this.maxHeight);

		if(end <= column.start)
			return height;

		if(column.start == height)
			PlaceRoot(x, z, height);

		for(int y=column.start; y < end; y++)
			blockData[GetIndex(x, y, z)] = outcrop.block;

		return end;
	}

	/*
	OASIS: water below the water level of the site, a shore one voxel above it, and a ring whose ground rises back to the terrain around it.
	Every column only depends on itself and the site, so chunks agree on their borders. Returns the height of the column, without the water
	*/
	private int PlaceOasis(int x, int z, int height, float2 offset){
		OasisData data = outcrop.oasis;
		float distance = OutcropShape.OasisDistance(offset, in site, in outcrop, rockNoise);
		int shore = site.waterLevel + 1;
		ushort ground, under;
		float t;
		int top;

		if(distance < 0f)
			return PlaceWater(x, z, height, distance);

		// Columns touching the water are always shore, so it never reaches lower ground and flows out
		if(distance < data.shoreWidth || OutcropShape.TouchesOasisWater(offset, in site, in outcrop, rockNoise)){
			SetGround(x, z, height, shore, data.shoreBlock, data.shoreBlock, data.shoreDepth);
			return shore;
		}

		if(distance >= data.shoreWidth + data.ringWidth)
			return height;

		// The ring rises from the shore back to the ground around the oasis
		t = (distance - data.shoreWidth) / data.ringWidth;
		top = (int)math.round(math.lerp(shore, height, math.smoothstep(0f, 1f, t)));

		if(HasRing(offset, t)){
			SetGround(x, z, height, top, data.ringBlock, data.soilBlock, data.soilDepth);
			return top;
		}

		ground = blockData[GetIndex(x, height-1, z)];
		under = height > 1 ? blockData[GetIndex(x, height-2, z)] : ground;
		SetGround(x, z, height, top, ground, under, 0);

		return top;
	}

	// The pond is deepest in its middle. Its floor is the floor of the seas, without their height limits for clay, which are below the sea level
	private int PlaceWater(int x, int z, int height, float distance){
		float middle = math.saturate(-distance / (site.radius*site.elongation));
		int depth = 1 + (int)math.round((site.height - 1f) * math.smoothstep(0f, 0.6f, middle));
		int floor = site.waterLevel - depth;
		ushort floorBlock = this.fluidFloor.enabled ? this.fluidFloor.floorBlock : outcrop.oasis.shoreBlock;
		bool hasClay = this.fluidFloor.enabled && FluidFloor.HasClayPatch(pos.x*Chunk.chunkWidth+x, pos.z*Chunk.chunkWidth+z, outcrop.oasis.clayPatchThreshold, in this.fluidFloor, patchNoise);

		for(int y=height; y < floor; y++)
			blockData[GetIndex(x, y, z)] = floorBlock;

		for(int y=floor; y < math.max(height, site.waterLevel); y++)
			blockData[GetIndex(x, y, z)] = y < site.waterLevel ? outcrop.block : (ushort)0;

		for(int y=floor-1; y > 0 && y >= floor - math.max(this.fluidFloor.depth, 1); y--)
			blockData[GetIndex(x, y, z)] = hasClay && FluidFloor.IsClayVoxel(x, y, z, in this.fluidFloor, patchNoise) ? this.fluidFloor.clayBlock : floorBlock;

		return floor;
	}

	// Moves the ground of a column to a height, with a top voxel and some voxels of another one under it. Raised ground is made of that other voxel
	private void SetGround(int x, int z, int height, int top, ushort topBlock, ushort fillBlock, int depth){
		int index;

		for(int y=top; y < height; y++)
			blockData[GetIndex(x, y, z)] = 0;
		for(int y=height; y < top; y++)
			blockData[GetIndex(x, y, z)] = fillBlock;

		blockData[GetIndex(x, top-1, z)] = topBlock;

		for(int y=top-2; y > 0 && y >= top-1-depth; y--){
			index = GetIndex(x, y, z);

			if(blockData[index] != 0 && blockData[index] != this.fluid)
				blockData[index] = fillBlock;
		}
	}

	// The ring covers its inner part, and frays into the ground around it with noise
	private bool HasRing(float2 offset, float t){
		float cover = outcrop.oasis.ringCover;

		if(t < cover)
			return true;

		float2 p = offset*COVER_STEP + site.offset;

		return TerrainNoise.Fbm(p.x + 7.7f, p.y + 3.3f, rockNoise, 2)*0.5f + 0.5f > (t - cover)/(1f - cover);
	}

	private void PlaceRoot(int x, int z, int height){
		int index;

		for(int y=height-1; y > 0 && y >= height - outcrop.root; y--){
			index = GetIndex(x, y, z);

			if(blockData[index] != 0 && blockData[index] != this.fluid)
				blockData[index] = outcrop.block;
		}
	}

	// Bare ground has nothing to cover the rock with
	private bool HasCover(float2 offset, ushort ground){
		if(outcrop.cover <= 0f || ground == 0 || ground == this.fill || ground == this.fluid)
			return false;

		float2 p = offset*COVER_STEP + site.offset;

		return TerrainNoise.Fbm(p.x + 7.7f, p.y + 3.3f, rockNoise, 2)*0.5f + 0.5f < outcrop.cover;
	}

	private int GetIndex(int x, int y, int z){
		return x*Chunk.chunkWidth*Chunk.chunkDepth+y*Chunk.chunkWidth+z;
	}
}
