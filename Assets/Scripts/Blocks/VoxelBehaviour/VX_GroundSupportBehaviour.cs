using System;
using UnityEngine;
using Unity.Mathematics;

/*
Voxels that stand on the block below them (like Grass Blades)
	They can only be placed on top of a full block (solid and not transparent)
	They break once the block below them gets a BREAK or CHANGE and isn't a full block anymore
	Supports in chunks that aren't loaded never break them, so they never break because of what the server can't see
*/

[Serializable]
public class VX_GroundSupportBehaviour : VoxelBehaviour{
	private VoxelReader_Server reader = new VoxelReader_Server();

	private static readonly int3 SUPPORT_OFFSET = new int3(0,-1,0);


	public override bool PlacementRule(ChunkPos pos, int x, int y, int z, int direction, ChunkLoader_Server cl){
		ushort support, supportState;

		this.reader.Begin(cl);

		if(!this.reader.TryRead(VoxelReader_Server.ToWorld(pos, x, y, z) + SUPPORT_OFFSET, out support, out supportState))
			return false;

		return IsFullBlock(support);
	}

	// Breaks the voxel if the block below it was broken or changed into something that isn't a full block
	public override void OnBlockUpdate(BUDCode type, int x, int y, int z, int budX, int budY, int budZ, int facing, ChunkLoader_Server cl){
		int3 world = new int3(x, y, z);
		int3 supportPos = world + SUPPORT_OFFSET;
		ushort block, state, support, supportState;

		if(type != BUDCode.BREAK && type != BUDCode.CHANGE)
			return;

		if(!supportPos.Equals(new int3(budX, budY, budZ)))
			return;

		this.reader.Begin(cl);

		if(!this.reader.TryRead(world, out block, out state) || block == 0)
			return;

		if(!this.reader.TryRead(supportPos, out support, out supportState) || IsFullBlock(support))
			return;

		BreakVoxel(world, block, cl);
	}

	private void BreakVoxel(int3 world, ushort block, ChunkLoader_Server cl){
		int3 local;
		ChunkPos pos = VoxelReader_Server.ToChunkPos(world, out local);
		Chunk chunk = cl.GetChunk(pos);

		chunk.data.SetCell(local.x, local.y, local.z, 0);
		chunk.metadata.Reset(local.x, local.y, local.z);

		if(block <= ushort.MaxValue/2)
			VoxelLoader.GetBlock(block).OnBreak(pos, local.x, local.y, local.z, cl);
		else
			VoxelLoader.GetObject(block).OnBreak(pos, local.x, local.y, local.z, cl);

		EmitBlockUpdate(BUDCode.BREAK, world.x, world.y, world.z, 0, cl);

		cl.server.SendBlockUpdate(BUDCode.BREAK, pos, local.x, local.y, local.z, 0, ushort.MaxValue, ushort.MaxValue);
		cl.server.entityHandler.SetRefreshVision(EntityType.DROP, pos);
		cl.budscheduler.ScheduleSave(pos);
	}

	private static bool IsFullBlock(ushort code){
		if(code == (ushort)(ushort.MaxValue/2))
			return false;

		return VoxelLoader.CheckSolid(code) && !VoxelLoader.CheckTransparent(code);
	}
}
