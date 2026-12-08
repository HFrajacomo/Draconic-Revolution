using Unity.Collections;

/*
Shared by the decoration jobs (DecorateChunkJob and DecorateCavesJob). Static and allocation free, so Burst jobs can call it
*/
public static class DecorationHelper{
	// Whether a rule replaces a block: REPLACE, FLUID_RIM and CAVE_COVER list the blocks they replace in the rule block buffer
	public static bool Replaces(in DecorationRule rule, ushort block, NativeArray<ushort> ruleBlocks){
		for(int i=0; i < rule.blockCount; i++){
			if(ruleBlocks[rule.blockOffset + i] == block)
				return true;
		}
		return false;
	}

	// Whether a voxel is inside the rule's patch. The Y position shifts the patch noise along X, so patches change with depth too
	public static bool InVoxelPatch(in DecorationRule rule, ChunkPos pos, int x, int y, int z, NativeArray<byte> patchNoise){
		if(!rule.hasPatch)
			return true;

		float value = NoiseMaker.PatchNoise2D((pos.x*Chunk.chunkWidth+x)*rule.patchStep + (pos.y*Chunk.chunkDepth+y)*rule.patchYStep, (pos.z*Chunk.chunkWidth+z)*rule.patchStep, patchNoise);
		return value >= rule.patchMin && value <= rule.patchMax;
	}
}
