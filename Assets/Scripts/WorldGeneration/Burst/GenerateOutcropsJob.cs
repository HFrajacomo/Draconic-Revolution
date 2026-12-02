using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

/*
Raises a rock outcrop over the ground of the Surface (see OutcropSite, OutcropShape and OUTCROPS.json). Only scheduled for chunks an outcrop reaches.
Runs after decoration and before caves, one X per index:
	1. Shape: the rock above the ground, by the style of the outcrop
	2. Root: the ground right under the rock becomes the same rock, so it looks like exposed bedrock
	3. Cover: some of the tops get the voxel that was on top of the column, like grass or snow
The height map is updated, so caves and structures use the top of the outcrop as ground. Submerged columns are skipped
*/
[BurstCompile]
public struct GenerateOutcropsJob : IJobParallelFor{
	[NativeDisableParallelForRestriction]
	public NativeArray<ushort> blockData;
	[NativeDisableParallelForRestriction]
	public NativeArray<float> heightMap;

	[ReadOnly]
	public NativeArray<byte> rockNoise;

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

			if(height-1 < this.seaLevel || height >= this.maxHeight || math.lengthsq(offset) > site.reach*site.reach)
				continue;

			ground = blockData[GetIndex(x, height-1, z)];

			if(outcrop.style == OutcropStyle.BEDDED)
				top = PlaceBedded(x, z, height, offset);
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
