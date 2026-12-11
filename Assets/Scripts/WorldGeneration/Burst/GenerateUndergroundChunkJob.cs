using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;

/*
Fills an Underground chunk with the layer's fill block. The Underground has no terrain shape: its caves are dug afterwards by the
GenerateNoiseCavesJob, which also updates the height map
*/
[BurstCompile]
public struct GenerateUndergroundChunkJob: IJobParallelFor{
	[NativeDisableParallelForRestriction]
	public NativeArray<ushort> blockData;
	[NativeDisableParallelForRestriction]
	public NativeArray<float> heightMap;

	// Generation profile (see WorldGenerationLoader)
	public LayerBlockData blocks;

	public void Execute(int x){
		int columnIndex;

		for(int z=0; z < Chunk.chunkWidth; z++){
			columnIndex = x*Chunk.chunkWidth*Chunk.chunkDepth + z;

			for(int y=0; y < Chunk.chunkDepth; y++)
				blockData[columnIndex + y*Chunk.chunkWidth] = this.blocks.fill;

			heightMap[x*(Chunk.chunkWidth+1)+z] = Chunk.chunkDepth;
		}
	}
}
