using Unity.Collections;

/*
Shared by the cave systems (GenerateNoiseCavesJob and CarvePerlinWormCavesJob). Static and allocation free, so Burst jobs can call it.
	- IsKeptAway: caves never dig into, right below or next to (inside the chunk) a list of voxels, so seas and lava lakes don't drain into them
	- RecalculateHeight: height map of a column after digging, ignoring the layer's fluid
Jobs that run one column (or slab) per index may read the neighbour columns of other indices here: the voxels compared are never dug, so the result doesn't depend on timing
*/
public static class CaveCarving{
	// Whether a voxel must be left as it is, because it or a neighbour inside the chunk is one of the keepAway voxels of the block buffer
	public static bool IsKeptAway(NativeArray<ushort> blockData, NativeArray<ushort> blockBuffer, int keepAwayOffset, int keepAwayCount, int x, int y, int z){
		if(keepAwayCount == 0)
			return false;

		int index = x*Chunk.chunkWidth*Chunk.chunkDepth + y*Chunk.chunkWidth + z;
		int xStride = Chunk.chunkWidth*Chunk.chunkDepth;

		if(IsKeepAwayBlock(blockData[index], blockBuffer, keepAwayOffset, keepAwayCount))
			return true;
		if(y < Chunk.chunkDepth-1 && IsKeepAwayBlock(blockData[index + Chunk.chunkWidth], blockBuffer, keepAwayOffset, keepAwayCount))
			return true;
		if(x > 0 && IsKeepAwayBlock(blockData[index - xStride], blockBuffer, keepAwayOffset, keepAwayCount))
			return true;
		if(x < Chunk.chunkWidth-1 && IsKeepAwayBlock(blockData[index + xStride], blockBuffer, keepAwayOffset, keepAwayCount))
			return true;
		if(z > 0 && IsKeepAwayBlock(blockData[index - 1], blockBuffer, keepAwayOffset, keepAwayCount))
			return true;
		if(z < Chunk.chunkWidth-1 && IsKeepAwayBlock(blockData[index + 1], blockBuffer, keepAwayOffset, keepAwayCount))
			return true;

		return false;
	}

	public static bool IsKeepAwayBlock(ushort block, NativeArray<ushort> blockBuffer, int keepAwayOffset, int keepAwayCount){
		for(int i=0; i < keepAwayCount; i++){
			if(blockBuffer[keepAwayOffset + i] == block)
				return true;
		}
		return false;
	}

	// Height of a column: one above its highest voxel that isn't air or the layer's fluid, or 0 if it has none
	public static void RecalculateHeight(NativeArray<ushort> blockData, NativeArray<float> heightMap, int x, int z, ushort fluid){
		ushort block;

		for(int y = Chunk.chunkDepth-1; y > 0; y--){
			block = blockData[x*Chunk.chunkWidth*Chunk.chunkDepth+y*Chunk.chunkWidth+z];

			if(block != 0 && block != fluid){
				heightMap[x*(Chunk.chunkWidth+1)+z] = y+1;
				return;
			}
		}

		heightMap[x*(Chunk.chunkWidth+1)+z] = 0;
	}
}
