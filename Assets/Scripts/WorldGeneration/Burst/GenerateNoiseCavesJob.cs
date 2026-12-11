using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

/*
Digs the NoiseCaves of a layer (see the NoiseCaves section of World_Generation.md). Runs one slab of CELL voxels in X per index.
A voxel is dug when any carver says so:
	- Cheese: chambers where an fBm noise is above a threshold that changes with height
	- Spaghetti: tubes where two independent noises are both close to 0. Each noise is 0 on a sheet, and two sheets meet along a curve.
	  The width of the tubes changes with a third noise
Every carver is scaled by a weight: the cave region (the cave mask, as much as the carver's regionInfluence), the depth below the top of the column
and the height. At weight 0 nothing is dug, so caves taper out instead of ending in flat cuts.
The noises are sampled on a lattice of CELL voxels and interpolated, since they change much slower than that. The carver tests run per voxel, so walls stay sharp.
Everything only depends on world coordinates and the seed, so caves continue across chunks, whatever order they are generated in.
Caves never dig into, right below or next to the keepAwayFrom voxels, so seas and lava lakes don't drain into them (see CaveCarving)
*/
[BurstCompile(FloatPrecision.Standard, FloatMode.Fast)]
public struct GenerateNoiseCavesJob : IJobParallelFor{
	public static readonly int CELL = 4;
	private static readonly int CHANNEL_REGION = 0;
	private static readonly int CHANNEL_CHEESE = 1;
	private static readonly int CHANNEL_SPAGHETTI = 2;		// Spaghetti carver i uses channels 2+3i (A), 3+3i (B) and 4+3i (width)

	public ChunkPos pos;

	[NativeDisableParallelForRestriction]
	public NativeArray<ushort> blockData;
	[NativeDisableParallelForRestriction]
	public NativeArray<float> heightMap;

	[ReadOnly]
	public NativeArray<byte> caveNoise;
	[ReadOnly]
	public NativeArray<byte> cavemaskNoise;

	// Generation profile (see WorldGenerationLoader)
	public NoiseCaveData caves;
	public LayerBlockData blocks;
	[ReadOnly]
	public NativeArray<NoiseCaveSpaghettiData> spaghetti;
	[ReadOnly]
	public NativeArray<ushort> blockBuffer;
	[ReadOnly]
	public NativeArray<float> splines;

	public void Execute(int slab){
		int x0 = slab*CELL;
		int minY = math.max(this.caves.bottomLimit+1, 0);
		int maxY = -1;

		for(int x=x0; x < x0+CELL; x++){
			for(int z=0; z < Chunk.chunkWidth; z++){
				maxY = math.max(maxY, Top(x, z));
			}
		}

		if(maxY < minY)
			return;

		Lattice lattice = new Lattice(minY/CELL, maxY/CELL - minY/CELL + 2, CHANNEL_SPAGHETTI + 3*this.caves.spaghettiCount);
		NativeArray<float> cheeseThresholds = new NativeArray<float>(Chunk.chunkDepth, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
		NativeArray<float> heightWeights = new NativeArray<float>(Chunk.chunkDepth, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
		NativeArray<float> depthWeights = new NativeArray<float>(Chunk.chunkDepth, Allocator.Temp, NativeArrayOptions.UninitializedMemory);

		FillLattice(slab, ref lattice);
		FillTables(minY, maxY, cheeseThresholds, heightWeights, depthWeights);

		for(int x=x0; x < x0+CELL; x++){
			for(int z=0; z < Chunk.chunkWidth; z++){
				if(DigColumn(x, z, x0, minY, in lattice, cheeseThresholds, heightWeights, depthWeights) && this.caves.updateHeightMap)
					CaveCarving.RecalculateHeight(blockData, heightMap, x, z, this.blocks.fluid);
			}
		}

		lattice.Dispose();
		cheeseThresholds.Dispose();
		heightWeights.Dispose();
		depthWeights.Dispose();
	}

	// Highest voxel caves may dig in a column
	private int Top(int x, int z){
		int top;

		if(this.caves.fromGround)
			top = (int)heightMap[x*(Chunk.chunkWidth+1)+z] + this.caves.topOffset;
		else
			top = Chunk.chunkDepth-1 + this.caves.topOffset;

		return math.min(top, Chunk.chunkDepth-1);
	}

	// Voxel at depth 0: the top voxel of the ground, or the top of the layer
	private int Surface(int x, int z){
		if(this.caves.fromGround)
			return (int)heightMap[x*(Chunk.chunkWidth+1)+z] - 1;
		return Chunk.chunkDepth-1;
	}

	private void FillLattice(int slab, ref Lattice lattice){
		int wx, wy, wz;
		int point;
		NoiseCaveSpaghettiData s;

		for(int px=0; px < 2; px++){
			wx = pos.x*Chunk.chunkWidth + (slab+px)*CELL;

			for(int ry=0; ry < lattice.rows; ry++){
				wy = (lattice.y0+ry)*CELL;

				for(int lz=0; lz < lattice.sizeZ; lz++){
					wz = pos.z*Chunk.chunkWidth + lz*CELL;
					point = px*lattice.planeSize + ry*lattice.sizeZ + lz;

					lattice.Set(CHANNEL_REGION, point, CaveNoise.Region(wx, wy, wz, in this.caves, cavemaskNoise));

					if(this.caves.hasCheese)
						lattice.Set(CHANNEL_CHEESE, point, CaveNoise.Cheese(wx, wy, wz, in this.caves, caveNoise));

					for(int i=0; i < this.caves.spaghettiCount; i++){
						s = spaghetti[this.caves.spaghettiOffset + i];

						lattice.Set(CHANNEL_SPAGHETTI + 3*i, point, CaveNoise.SpaghettiA(wx, wy, wz, in s, i, caveNoise));
						lattice.Set(CHANNEL_SPAGHETTI + 3*i + 1, point, CaveNoise.SpaghettiB(wx, wy, wz, in s, i, cavemaskNoise));
						lattice.Set(CHANNEL_SPAGHETTI + 3*i + 2, point, CaveNoise.SpaghettiWidth(wx, wy, wz, in s, i, caveNoise));
					}
				}
			}
		}
	}

	// Splines of height and depth, evaluated once per slab instead of once per voxel
	private void FillTables(int minY, int maxY, NativeArray<float> cheeseThresholds, NativeArray<float> heightWeights, NativeArray<float> depthWeights){
		for(int y=minY; y <= maxY; y++){
			heightWeights[y] = this.caves.hasHeightFade ? math.saturate(TerrainSpline.Evaluate(splines, in this.caves.heightFade, y)) : 1f;

			if(this.caves.hasCheese)
				cheeseThresholds[y] = TerrainSpline.Evaluate(splines, in this.caves.cheeseThreshold, y);
		}

		for(int depth=0; depth < Chunk.chunkDepth; depth++)
			depthWeights[depth] = this.caves.hasDepthFade ? math.saturate(TerrainSpline.Evaluate(splines, in this.caves.depthFade, depth)) : 1f;
	}

	// Digs the caves of a column. Returns whether any voxel was dug
	private bool DigColumn(int x, int z, int x0, int minY, in Lattice lattice, NativeArray<float> cheeseThresholds, NativeArray<float> heightWeights, NativeArray<float> depthWeights){
		int top = Top(x, z);
		int surface = Surface(x, z);
		int columnIndex = x*Chunk.chunkWidth*Chunk.chunkDepth + z;
		float tx = (x - x0)/(float)CELL;
		float tz = (z % CELL)/(float)CELL;
		int lz = z/CELL;
		float baseWeight, regionWeight, weight;
		float ty;
		int corner;
		float a, b, width;
		bool dig;
		bool dugAny = false;
		NoiseCaveSpaghettiData s;

		for(int y=top; y >= minY; y--){
			// Voxels above the surface (positive topOffset) use the weight of depth 0
			baseWeight = heightWeights[y] * depthWeights[math.clamp(surface - y, 0, Chunk.chunkDepth-1)];

			if(baseWeight <= 0f)
				continue;

			ty = (y % CELL)/(float)CELL;
			corner = (y/CELL - lattice.y0)*lattice.sizeZ + lz;
			regionWeight = math.smoothstep(this.caves.regionThreshold, this.caves.regionThreshold + this.caves.regionFade, lattice.Sample(CHANNEL_REGION, corner, tx, ty, tz));
			dig = false;

			// Cheese: the threshold rises to 1 as the weight goes to 0, so chambers shrink away
			if(this.caves.hasCheese){
				weight = baseWeight * math.lerp(1f, regionWeight, this.caves.cheeseRegionInfluence);

				if(weight > 0f && lattice.Sample(CHANNEL_CHEESE, corner, tx, ty, tz) > math.lerp(1f, cheeseThresholds[y], weight))
					dig = true;
			}

			// Spaghetti: the distance to the curve where both noises are 0 must be below the tube's width
			for(int i=0; i < this.caves.spaghettiCount && !dig; i++){
				s = spaghetti[this.caves.spaghettiOffset + i];
				weight = baseWeight * math.lerp(1f, regionWeight, s.regionInfluence);

				if(weight <= 0f)
					continue;

				width = math.lerp(s.widthMin, s.widthMax, lattice.Sample(CHANNEL_SPAGHETTI + 3*i + 2, corner, tx, ty, tz)) * weight;
				a = lattice.Sample(CHANNEL_SPAGHETTI + 3*i, corner, tx, ty, tz);
				b = lattice.Sample(CHANNEL_SPAGHETTI + 3*i + 1, corner, tx, ty, tz);

				if(a*a + b*b < width*width)
					dig = true;
			}

			if(!dig || CaveCarving.IsKeptAway(blockData, blockBuffer, this.caves.keepAwayOffset, this.caves.keepAwayCount, x, y, z))
				continue;

			blockData[columnIndex + y*Chunk.chunkWidth] = 0;
			dugAny = true;
		}

		return dugAny;
	}

	/*
	Noise of every channel at the lattice points of a slab: its 2 X planes, the rows of CELL voxels from y0 up, and every CELL voxels in Z.
	Indexed by ((channel*2 + x)*rows + row)*sizeZ + z
	*/
	private struct Lattice{
		public NativeArray<float> values;
		public int y0;
		public int rows;
		public int sizeZ;
		public int planeSize;
		public int channelSize;

		public Lattice(int y0, int rows, int channels){
			this.y0 = y0;
			this.rows = rows;
			this.sizeZ = Chunk.chunkWidth/CELL + 1;
			this.planeSize = rows*this.sizeZ;
			this.channelSize = 2*this.planeSize;
			this.values = new NativeArray<float>(channels*this.channelSize, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
		}

		// point is the index of a lattice point inside a channel
		public void Set(int channel, int point, float value){
			this.values[channel*this.channelSize + point] = value;
		}

		// Trilinear interpolation of a channel from the 8 lattice points around a voxel. corner is the lower point in the first X plane
		public float Sample(int channel, int corner, float tx, float ty, float tz){
			int index = channel*this.channelSize + corner;

			return math.lerp(SampleFace(index, ty, tz), SampleFace(index + this.planeSize, ty, tz), tx);
		}

		private float SampleFace(int index, float ty, float tz){
			return math.lerp(math.lerp(this.values[index], this.values[index+1], tz),
							 math.lerp(this.values[index+this.sizeZ], this.values[index+this.sizeZ+1], tz), ty);
		}

		public void Dispose(){
			this.values.Dispose();
		}
	}
}
