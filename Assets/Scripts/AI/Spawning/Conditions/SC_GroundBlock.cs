using System;
using System.Collections.Generic;

/*
Ground block (type "GroundBlock"): passes when the voxel under the feet is one of blocks (codenames of blocks or objects)
	Only GROUND and SURFACE placements stand on something: AIR and LIQUID spots never pass
*/
[AIDoc("Passes when the voxel under the feet is one of blocks. Only GROUND and SURFACE placements stand on something")]
[Serializable]
public class SC_GroundBlock : SpawnCondition{
	[AIDoc("Codenames of blocks or objects"), AIRef("VOXEL")]
	public string[] blocks;

	[NonSerialized] private HashSet<ushort> codes;


	public override void PostDeserialize(string context){
		if(this.blocks == null || this.blocks.Length == 0)
			throw new DeserializationErrorException($"[SC_GroundBlock] {context}: blocks is empty");

		this.codes = new HashSet<ushort>();

		foreach(string block in this.blocks){
			if(!VoxelLoader.HasVoxel(block))
				throw new DeserializationErrorException($"[SC_GroundBlock] {context}: {block} isn't a voxel");

			this.codes.Add(VoxelLoader.GetBlockID(block));
		}
	}

	public override int GetCost(){return COST_VOXEL;}

	public override bool Test(SpawnContext candidate){
		if(candidate.placement != SpawnPlacement.GROUND && candidate.placement != SpawnPlacement.SURFACE)
			return false;

		return this.codes.Contains(candidate.groundBlock);
	}
}
