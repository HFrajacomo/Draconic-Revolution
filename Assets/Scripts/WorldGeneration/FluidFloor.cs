using Unity.Collections;

/*
Voxels of the floor under fluids: sand with patches of clay (see "fluidFloor" in SURFACE.json and FluidFloorData).
Shared by the floor of the seas (DecorateChunkJob) and the floor of the oases (GenerateOutcropsJob), so both look the same. Used by Burst jobs
*/
public static class FluidFloor{
	// Whether a column is in a clay patch. Coordinates are in the world
	public static bool HasClayPatch(int worldX, int worldZ, float threshold, in FluidFloorData floor, NativeArray<byte> patchNoise){
		return floor.hasClay && NoiseMaker.PatchNoise2D(worldX*floor.clayPatchStep, worldZ*floor.clayPatchStep, patchNoise) >= threshold;
	}

	// Whether a floor voxel of a column in a clay patch is clay. Coordinates are inside the chunk
	public static bool IsClayVoxel(int x, int y, int z, in FluidFloorData floor, NativeArray<byte> patchNoise){
		return NoiseMaker.PatchNoise1D((x ^ z)*y*floor.clayVoxelStep, patchNoise) >= floor.clayVoxelThreshold;
	}
}
