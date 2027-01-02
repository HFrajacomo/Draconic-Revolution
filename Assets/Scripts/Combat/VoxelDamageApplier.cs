using UnityEngine;

/*
Server only. Applies a VOXEL packet to its voxel, at the end of the entity tick (CombatSystem.Resolve)
	The damage comes from DamageResolver.ResolveVoxel. The voxel's HP lives in its chunk's metadata (0 or ushort.MaxValue: undamaged,
	so it starts at the voxel's maxHP). At 0 HP the voxel breaks (Server.ApplyBreak: its OnBreak drops, block updates). Otherwise clients
	get its new HP (BLOCKDAMAGE), and redraw its chunk when the crack decal changed
	Voxels in a skill tree only drop for players with their node (Server.ApplyBreak), so it's told who broke them. Players without it deal less damage
	(voxelMissingLevelMultiplier) and are warned on every hit (Server.WarnExtract)
	Apply returns whether the voxel was damaged, which wears out the weapon of the player who did it (CombatSystem)
		broken: the code of the voxel if it broke, which SerialMining goes on from. 0 if it didn't
	This is the only way voxels take damage: players mine by attacking (see Game Details/Combat.md)
*/
public static class VoxelDamageApplier{
	public static bool Apply(ChunkLoader_Server cl, in DamagePacket packet, out ushort broken){
		CastCoord voxel = packet.voxel;
		ChunkPos pos;
		Chunk chunk;
		ushort block;
		int currentHP, damage, decalBefore, decalAfter;
		NetMessage message;
		AbstractAI attacker;
		bool missingLevel;

		broken = 0;

		if(cl == null || !voxel.active)
			return false;

		pos = voxel.GetChunkPos();

		if(!cl.Contains(pos))
			return false;

		chunk = cl.GetChunk(pos);
		block = chunk.data.GetCell(voxel.blockX, voxel.blockY, voxel.blockZ);
		attacker = packet.IsAttackerValid() ? packet.attacker : null;
		missingLevel = cl.server.IsMissingNode(block, attacker);
		damage = DamageResolver.ResolveVoxel(in packet, block, missingLevel);

		if(damage == 0)
			return false;
		if(missingLevel)
			cl.server.WarnExtract(block, attacker);

		currentHP = chunk.metadata.GetHP(voxel.blockX, voxel.blockY, voxel.blockZ);

		if(currentHP == 0 || currentHP == ushort.MaxValue)
			currentHP = GetMaxHP(block);

		decalBefore = cl.server.GetDecalCode(block, currentHP);
		currentHP -= damage;

		if(currentHP <= 0){
			cl.server.ApplyBreak(pos, voxel.blockX, voxel.blockY, voxel.blockZ, attacker);
			broken = block;
			return true;
		}

		decalAfter = cl.server.GetDecalCode(block, currentHP);
		chunk.metadata.SetHP(voxel.blockX, voxel.blockY, voxel.blockZ, (ushort)currentHP);

		message = new NetMessage(NetCode.BLOCKDAMAGE);
		message.BlockHP(pos, voxel.blockX, voxel.blockY, voxel.blockZ, (ushort)currentHP, decalBefore != decalAfter);
		cl.server.SendToClients(pos, message);
		cl.regionHandler.SaveChunk(chunk);
		return true;
	}

	public static int GetMaxHP(ushort block){
		if(block <= ushort.MaxValue/2)
			return BlockEncyclopediaECS.blockHP[block];

		return BlockEncyclopediaECS.objectHP[ushort.MaxValue - block];
	}

	// The voxel at absolute world block coordinates (voxels are centered on integers)
	public static CastCoord ToCoord(int x, int y, int z){
		int chunkX = FloorDiv(x, Chunk.chunkWidth);
		int chunkZ = FloorDiv(z, Chunk.chunkWidth);
		int chunkY = Mathf.Clamp(y / Chunk.chunkDepth, 0, Chunk.chunkMaxY);

		return new CastCoord(new ChunkPos(chunkX, chunkZ, chunkY), x - chunkX * Chunk.chunkWidth, y - chunkY * Chunk.chunkDepth, z - chunkZ * Chunk.chunkWidth);
	}

	private static int FloorDiv(int value, int divisor){
		return value >= 0 ? value / divisor : (value - divisor + 1) / divisor;
	}
}
