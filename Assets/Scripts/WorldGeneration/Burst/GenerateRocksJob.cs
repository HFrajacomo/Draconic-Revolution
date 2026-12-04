using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

/*
Turns stone into deposits of other rocks (see ROCKS.json) on the Surface and Underground. Runs after decoration and caves, one slab of CELL voxels in X per index:
	1. Amounts: each column blends the rock amounts of the biomes at the 4 nearest chunk centers, so deposits taper at biome borders instead of being cut.
	   On the Surface, the Base value of the column scales them down, and the bottom of the layer blends into the Underground amounts
	2. Shape: voxels whose rock noise is above the threshold of their amount become that rock. The first matching rock wins
The noise is sampled on a lattice of CELL voxels and interpolated, since deposits are much bigger than that.
It only depends on world coordinates, the seed and chunk biomes, so deposits continue across chunks and layers.
On the Surface, voxels above the ground of the terrain (the ground map, before outcrops) are left as they are, so outcrops of stone stay pure
*/
[BurstCompile]
public struct GenerateRocksJob : IJobParallelFor{
	public static readonly int CELL = 4;

	[NativeDisableParallelForRestriction]
	public NativeArray<ushort> blockData;
	// Surface only: height map of the terrain before outcrops and caves (see GenerateSurfaceChunkJob)
	[ReadOnly]
	public NativeArray<float> groundMap;

	[ReadOnly]
	public NativeArray<byte> rockNoise;
	[ReadOnly]
	public NativeArray<byte> baseNoise;
	[ReadOnly]
	public NativeArray<byte> warpNoise;

	// Generation profiles (see WorldGenerationLoader)
	[ReadOnly]
	public NativeArray<RockData> rocks;
	[ReadOnly]
	public NativeArray<float> splines;
	public SurfaceTerrainData terrain;
	public ushort host;
	public int deepHeight;

	// Amount of every rock in every biome (see BiomeLoader)
	[ReadOnly]
	public NativeArray<float> biomeRocks;

	public ChunkPos pos;
	public bool isSurface;
	public BiomeNeighborhood surfaceBiomes;			// Only used on the Surface
	public BiomeNeighborhood undergroundBiomes;

	public void Execute(int slab){
		int latticeY = Chunk.chunkDepth/CELL + 1;
		int latticeZ = Chunk.chunkWidth/CELL + 1;
		NativeArray<float> lattice = new NativeArray<float>(rocks.Length*2*latticeY*latticeZ, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
		NativeArray<float> surfaceThresholds = new NativeArray<float>(rocks.Length, Allocator.Temp);
		NativeArray<float> deepThresholds = new NativeArray<float>(rocks.Length, Allocator.Temp);
		float4 corners = default(float4);

		FillLattice(slab, lattice, latticeY, latticeZ);

		if(this.isSurface)
			corners = SampleBaseCorners();

		for(int x=slab*CELL; x < (slab+1)*CELL; x++){
			for(int z=0; z < Chunk.chunkWidth; z++){
				SetThresholds(x, z, corners, surfaceThresholds, deepThresholds);
				ReplaceColumn(x, z, lattice, latticeY, latticeZ, surfaceThresholds, deepThresholds);
			}
		}

		lattice.Dispose();
		surfaceThresholds.Dispose();
		deepThresholds.Dispose();
	}

	// The lattice is indexed by ((rock*2 + x)*latticeY + y)*latticeZ + z
	private void FillLattice(int slab, NativeArray<float> lattice, int latticeY, int latticeZ){
		int index = 0;
		RockData rock;

		for(int r=0; r < rocks.Length; r++){
			rock = rocks[r];

			for(int x=0; x < 2; x++){
				for(int y=0; y < latticeY; y++){
					for(int z=0; z < latticeZ; z++){
						lattice[index] = RockNoiseDistribution.Sample(pos.x*Chunk.chunkWidth + (slab+x)*CELL, pos.y*Chunk.chunkDepth + y*CELL, pos.z*Chunk.chunkWidth + z*CELL, in rock, r, rockNoise);
						index++;
					}
				}
			}
		}
	}

	// Base values at the corners of the chunk. Base changes over thousands of blocks, so the columns between them are interpolated
	private float4 SampleBaseCorners(){
		int x0 = pos.x*Chunk.chunkWidth;
		int z0 = pos.z*Chunk.chunkWidth;
		int x1 = x0 + Chunk.chunkWidth;
		int z1 = z0 + Chunk.chunkWidth;

		return new float4(
			TerrainShape.SampleSurfaceBase(x0, z0, in terrain, baseNoise, warpNoise),
			TerrainShape.SampleSurfaceBase(x1, z0, in terrain, baseNoise, warpNoise),
			TerrainShape.SampleSurfaceBase(x0, z1, in terrain, baseNoise, warpNoise),
			TerrainShape.SampleSurfaceBase(x1, z1, in terrain, baseNoise, warpNoise)
		);
	}

	private void SetThresholds(int x, int z, float4 corners, NativeArray<float> surfaceThresholds, NativeArray<float> deepThresholds){
		float tx = x / (float)Chunk.chunkWidth;
		float tz = z / (float)Chunk.chunkWidth;
		float baseValue = math.lerp(math.lerp(corners.x, corners.y, tx), math.lerp(corners.z, corners.w, tx), tz);
		RockData rock;

		for(int r=0; r < rocks.Length; r++){
			deepThresholds[r] = RockNoiseDistribution.Threshold(BlendAmount(x, z, r, in undergroundBiomes));

			if(this.isSurface){
				rock = rocks[r];
				surfaceThresholds[r] = RockNoiseDistribution.Threshold(BlendAmount(x, z, r, in surfaceBiomes) * TerrainSpline.Evaluate(splines, in rock.baseWeight, baseValue));
			}
		}
	}

	// Bilinear interpolation of a rock's amount between the 4 nearest chunk centers
	private float BlendAmount(int x, int z, int rock, in BiomeNeighborhood biomes){
		float gx = x / (float)Chunk.chunkWidth - 0.5f;
		float gz = z / (float)Chunk.chunkWidth - 0.5f;
		int x0 = (int)math.floor(gx);
		int z0 = (int)math.floor(gz);

		return math.lerp(math.lerp(Amount(biomes.Get(x0, z0), rock), Amount(biomes.Get(x0+1, z0), rock), gx - x0),
						 math.lerp(Amount(biomes.Get(x0, z0+1), rock), Amount(biomes.Get(x0+1, z0+1), rock), gx - x0),
						 gz - z0);
	}

	private float Amount(byte biome, int rock){
		return biomeRocks[biome*rocks.Length + rock];
	}

	private void ReplaceColumn(int x, int z, NativeArray<float> lattice, int latticeY, int latticeZ, NativeArray<float> surfaceThresholds, NativeArray<float> deepThresholds){
		int index;
		float surfaceWeight;

		int top = this.isSurface ? math.min((int)groundMap[x*(Chunk.chunkWidth+1)+z], Chunk.chunkDepth) : Chunk.chunkDepth;

		for(int y=0; y < top; y++){
			index = x*Chunk.chunkWidth*Chunk.chunkDepth+y*Chunk.chunkWidth+z;

			if(blockData[index] != this.host)
				continue;

			surfaceWeight = this.isSurface ? math.smoothstep(0f, (float)this.deepHeight, (float)y) : 0f;

			for(int r=0; r < rocks.Length; r++){
				if(Interpolate(x, y, z, r, lattice, latticeY, latticeZ) > math.lerp(deepThresholds[r], surfaceThresholds[r], surfaceWeight)){
					blockData[index] = rocks[r].block;
					break;
				}
			}
		}
	}

	// Rock noise of a voxel, from the 8 lattice points around it
	private float Interpolate(int x, int y, int z, int rock, NativeArray<float> lattice, int latticeY, int latticeZ){
		float tx = (x % CELL) / (float)CELL;
		float ty = (y % CELL) / (float)CELL;
		float tz = (z % CELL) / (float)CELL;
		int x0 = (rock*2*latticeY + y/CELL)*latticeZ + z/CELL;
		int x1 = x0 + latticeY*latticeZ;

		return math.lerp(InterpolateFace(x0, ty, tz, lattice, latticeZ), InterpolateFace(x1, ty, tz, lattice, latticeZ), tx);
	}

	private float InterpolateFace(int index, float ty, float tz, NativeArray<float> lattice, int latticeZ){
		return math.lerp(math.lerp(lattice[index], lattice[index+1], tz), math.lerp(lattice[index+latticeZ], lattice[index+latticeZ+1], tz), ty);
	}
}
