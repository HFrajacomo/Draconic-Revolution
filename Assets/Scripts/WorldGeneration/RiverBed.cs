using Unity.Collections;

/*
Voxels of the riverbed: the floor block of the river's bed, with clay patches (see "bed" in RIVERS.json and RiverBedData).
Shared by the open river columns (DecorateChunkJob) and the tunnels and chambers of the springs (CarveRiversJob), so both look the same.
The clay uses the noise steps of the layer's fluidFloor, so river clay looks like sea clay, but has no height limits. Used by Burst jobs
*/
public static class RiverBed{
	// Lays the bed under the water of a column, from the voxel at "top" down. Air and fluid voxels are skipped, so the bed always lies on solid ground
	public static void Apply(NativeArray<ushort> blockData, int x, int z, int top, int worldX, int worldZ, in RiverBedData bed, in FluidFloorData floor, NativeArray<byte> patchNoise, ushort fluid){
		bool hasClay = bed.hasClay && NoiseMaker.PatchNoise2D(worldX*floor.clayPatchStep, worldZ*floor.clayPatchStep, patchNoise) >= bed.clayPatchThreshold;
		int depth = 0;
		int index;
		ushort block;

		for(int y=top; y > 0 && depth < bed.depth; y--){
			index = x*Chunk.chunkWidth*Chunk.chunkDepth + y*Chunk.chunkWidth + z;
			block = blockData[index];

			if(block == 0 || block == fluid)
				continue;

			if(hasClay && NoiseMaker.PatchNoise1D((x ^ z)*y*floor.clayVoxelStep, patchNoise) >= bed.clayVoxelThreshold)
				blockData[index] = bed.clayBlock;
			else
				blockData[index] = bed.floorBlock;

			depth++;
		}
	}
}
