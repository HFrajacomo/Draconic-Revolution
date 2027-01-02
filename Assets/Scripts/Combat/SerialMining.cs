using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

/*
Server only. The ability of the Prodigy Serial Mining: a player who breaks a voxel with its key held also breaks the voxels of the same type connected to it
	Diagonals count, and the nearest ones go first, up to the maxBlocks of the Prodigy with the first one (Resources/Skills/MINING.json)
	Every voxel breaks like the first one (Server.ApplyBreak), so it drops its items and gives its EXP
	Each extra voxel takes its maximum HP x wearMultiplier of durability. It stops before the one that would leave the tool without any, so it never breaks a tool
	It needs a tool that works (VOXEL_BREAK), and the skill level of the voxel: without it, it would destroy ores that drop nothing
	Voxels that break in their own way (customBreak, like logs) and objects (chests, doors...) only break one by one
*/
public class SerialMining{
	private static readonly int3[] NEIGHBORS = GetNeighbors();

	private VoxelReader_Server reader = new VoxelReader_Server();
	private HashSet<int3> visited = new HashSet<int3>();
	private List<int3> queue = new List<int3>();


	/*
	Called after the voxel of the packet broke. Returns the durability that the extra voxels take
		block: what the voxel was
		usedWear: durability already taken from the tool in this tick, and not yet counted in it
	*/
	public uint Mine(ChunkLoader_Server cl, in DamagePacket packet, ushort block, uint usedWear){
		ulong player = packet.attacker.entityCode;
		BaseWeaponPlayerInventorySlot slot;
		CharacterSheet sheet;
		Prodigy prodigy;
		uint durability, cost;
		uint total = 0;
		int count = 1;
		int3 origin;

		if(cl == null || packet.element != Element.VOXEL_BREAK || !CanMine(block) || !cl.server.entityHandler.ContainsSheet(player))
			return 0;

		sheet = cl.server.entityHandler.GetSheet(player);
		prodigy = sheet.FindAbility(ProdigyAbility.SERIAL_MINING);
		slot = BattleStyleDeterminator.GetMainWeaponSlot(cl, player);

		if(prodigy == null || slot == null || cl.server.IsMissingNode(block, packet.attacker))
			return 0;

		durability = GetDurability(slot, usedWear);
		cost = slot.GetWeapon().WearsOut() ? (uint)Mathf.CeilToInt(VoxelDamageApplier.GetMaxHP(block) * prodigy.wearMultiplier) : 0;
		origin = VoxelReader_Server.ToWorld(packet.voxel.GetChunkPos(), packet.voxel.blockX, packet.voxel.blockY, packet.voxel.blockZ);

		this.reader.Begin(cl);
		this.visited.Clear();
		this.queue.Clear();
		this.visited.Add(origin);
		this.queue.Add(origin);

		// Voxels join the queue in the order they break, so each one starts from the nearest ones
		for(int head=0; head < this.queue.Count; head++){
			for(int i=0; i < NEIGHBORS.Length; i++){
				int3 voxel = this.queue[head] + NEIGHBORS[i];
				ushort code, state;

				if(!this.visited.Add(voxel) || !this.reader.TryRead(voxel, out code, out state) || code != block)
					continue;
				if(count >= prodigy.maxBlocks || total + cost >= durability)
					return total;

				Break(cl, voxel, packet.attacker);
				this.queue.Add(voxel);
				total += cost;
				count++;
			}
		}

		return total;
	}

	private static void Break(ChunkLoader_Server cl, int3 voxel, AbstractAI attacker){
		int3 local;
		ChunkPos pos = VoxelReader_Server.ToChunkPos(voxel, out local);

		cl.server.ApplyBreak(pos, local.x, local.y, local.z, attacker);
	}

	private static bool CanMine(ushort block){
		return block <= ushort.MaxValue/2 && !VoxelLoader.CheckCustomBreak(block) && !VoxelLoader.IsIndestructible(block);
	}

	// What's left in the tool. Tools that don't wear out always have some
	private static uint GetDurability(BaseWeaponPlayerInventorySlot slot, uint usedWear){
		BaseWeapon weapon = slot.GetWeapon();
		uint left;

		if(!weapon.WearsOut())
			return uint.MaxValue;

		left = weapon.GetDurabilityAt(slot.GetWear());
		return left > usedWear ? left - usedWear : 0;
	}

	// The 26 voxels around one, from the ones that share a face to the ones that only share a corner
	private static int3[] GetNeighbors(){
		List<int3> neighbors = new List<int3>();

		for(int distance=1; distance <= 3; distance++){
			for(int x=-1; x <= 1; x++){
				for(int y=-1; y <= 1; y++){
					for(int z=-1; z <= 1; z++){
						if(math.abs(x) + math.abs(y) + math.abs(z) == distance)
							neighbors.Add(new int3(x, y, z));
					}
				}
			}
		}

		return neighbors.ToArray();
	}
}
