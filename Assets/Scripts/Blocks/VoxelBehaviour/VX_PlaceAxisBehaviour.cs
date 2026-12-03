using System;
using UnityEngine;

/*
Blocks only. Chooses the axis the top of a block points along when a player places it. The axis is kept in the state (see BlockAxis)
	It points up if the player is looking steeply up or down, or lies along their view otherwise. The clicked face doesn't matter

Must be used in onPlayerPlace, with the Block's needsRotation on. It runs after onPlace and keeps the rest of the state set by it
*/
[Serializable]
public class VX_PlaceAxisBehaviour : VoxelBehaviour{
	public float uprightPitch = 45f; // Degrees above or below the horizon from which the player is looking steeply


	public override int OnPlayerPlace(ChunkPos pos, int x, int y, int z, int facing, ulong playerID, ChunkLoader_Server cl){
		VoxelMetadata metadata = cl.GetChunk(pos).metadata;
		ushort state = metadata.GetState(x, y, z);

		if(state == ushort.MaxValue)
			state = 0;

		metadata.SetState(x, y, z, BlockAxis.SetAxis(state, ChooseAxis(playerID, cl)));
		return 0;
	}

	// Up if the placer is unknown
	private int ChooseAxis(ulong playerID, ChunkLoader_Server cl){
		PlayerData placer;
		float yaw;

		if(!cl.regionHandler.allPlayerData.TryGetValue(playerID, out placer))
			return BlockAxis.Y;

		// dirX holds the pitch of the camera and dirY the yaw of the player
		if(Mathf.Abs(Mathf.DeltaAngle(0f, placer.dirX)) >= this.uprightPitch)
			return BlockAxis.Y;

		yaw = placer.dirY * Mathf.Deg2Rad;

		return Mathf.Abs(Mathf.Sin(yaw)) > Mathf.Abs(Mathf.Cos(yaw)) ? BlockAxis.X : BlockAxis.Z;
	}
}
