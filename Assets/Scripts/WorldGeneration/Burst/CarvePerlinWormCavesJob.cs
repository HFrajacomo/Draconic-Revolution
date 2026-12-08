using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

/*
Digs the PerlinWormCaves that reach a chunk (see the PerlinWormCaves section of World_Generation.md). Runs one X column of the chunk per index.
The segments were drawn by the SimulatePerlinWormsJob and gathered for the chunk by the WorldGenerator. A segment is an ellipsoid, so the part of a column
inside it is found directly: a column at horizontal distance d from the center is dug from center - h*yScale*floor up to center + h*yScale, with h = sqrt(r² - d²).
Noise bumps the radius of each segment in each column, which roughens the walls. Segments use global heights, so a worm that crosses a layer border is
dug by the chunks of both layers, without a seam.
Never digs bedrock, nor into, right below or next to (inside the chunk) the keepAwayFrom voxels of its type (see CaveCarving)
*/
[BurstCompile(FloatPrecision.Standard, FloatMode.Fast)]
public struct CarvePerlinWormCavesJob : IJobParallelFor{
	private static readonly float ROUGHNESS_STEP = 0.21f;		// Frequency of the bumps on the walls

	public ChunkPos pos;

	[NativeDisableParallelForRestriction]
	public NativeArray<ushort> blockData;
	[NativeDisableParallelForRestriction]
	public NativeArray<float> heightMap;

	[ReadOnly]
	public NativeArray<PerlinWormSegment> segments;
	[ReadOnly]
	public NativeArray<PerlinWormCaveData> types;
	[ReadOnly]
	public NativeArray<ushort> blockBuffer;
	[ReadOnly]
	public NativeArray<byte> caveNoise;

	public LayerBlockData blocks;
	public bool updateHeightMap;		// The layer's noiseCaves.updateHeightMap: whether its height map follows its caves

	public void Execute(int x){
		float px = pos.x*Chunk.chunkWidth + x + 0.5f;
		float layerBase = pos.y*Chunk.chunkDepth;
		float pz;
		bool dug;

		for(int z=0; z < Chunk.chunkWidth; z++){
			pz = pos.z*Chunk.chunkWidth + z + 0.5f;
			dug = false;

			for(int i=0; i < segments.Length; i++){
				if(DigSegment(x, z, px, pz, layerBase, segments[i]))
					dug = true;
			}

			if(dug && this.updateHeightMap)
				CaveCarving.RecalculateHeight(blockData, heightMap, x, z, this.blocks.fluid);
		}
	}

	// Digs the part of a column inside a segment. Returns whether any voxel was dug
	private bool DigSegment(int x, int z, float px, float pz, float layerBase, in PerlinWormSegment segment){
		PerlinWormCaveData type = types[segment.type];
		float dx = px - segment.center.x;
		float dz = pz - segment.center.z;
		float distance = dx*dx + dz*dz;
		float reach = segment.radius*(1f + type.roughness);
		float radius, half, top, bottom;
		int y0, y1, index;
		ushort block;
		bool dug = false;

		if(distance >= reach*reach)
			return false;

		radius = segment.radius;

		if(type.roughness > 0f)
			radius *= 1f + type.roughness*NoiseMaker.Noise3D(px*ROUGHNESS_STEP, segment.center.y*ROUGHNESS_STEP, pz*ROUGHNESS_STEP, caveNoise);

		if(distance >= radius*radius)
			return false;

		half = math.sqrt(radius*radius - distance)*segment.yScale;
		top = segment.center.y + half - layerBase;
		bottom = segment.center.y - half*segment.floor - layerBase;

		// Voxel y is dug when its center (y + 0.5) is inside [bottom, top]
		y0 = math.max(0, (int)math.ceil(bottom - 0.5f));
		y1 = math.min(Chunk.chunkDepth-1, (int)math.floor(top - 0.5f));

		for(int y=y0; y <= y1; y++){
			index = x*Chunk.chunkWidth*Chunk.chunkDepth + y*Chunk.chunkWidth + z;
			block = blockData[index];

			if(block == 0)
				continue;
			if(this.blocks.hasBedrock && block == this.blocks.bedrock)
				continue;
			if(CaveCarving.IsKeptAway(blockData, blockBuffer, type.keepAwayOffset, type.keepAwayCount, x, y, z))
				continue;

			blockData[index] = 0;
			dug = true;
		}

		return dug;
	}
}
