using System;
using UnityEngine;
using Unity.Mathematics;

// Drops an item when the voxel breaks. Without a dropChance it always drops
[Serializable]
public class VX_BreakDropItemBehaviour : VoxelBehaviour{
	public string droppedItem;
	public byte minDropQuantity;
	public byte maxDropQuantity;
	public float dropChance = 1f; // Above 0 and up to 1 (1 = always)

	private ushort droppedItemID;

	// Items are loaded before voxels run this, so a wrong codename fails on load instead of on every break
	public override void PostDeserializationSetup(bool isClient){
		if(!ItemLoader.Contains(this.droppedItem))
			throw new DeserializationErrorException($"[VX_BreakDropItemBehaviour] Dropped item '{this.droppedItem}' is not a registered item");

		if(!(this.dropChance > 0f && this.dropChance <= 1f))
			throw new DeserializationErrorException($"[VX_BreakDropItemBehaviour] dropChance of '{this.droppedItem}' must be above 0 and up to 1, but is {this.dropChance}");

		this.droppedItemID = ItemLoader.GetID(this.droppedItem);
	}

	public override int OnBreak(ChunkPos pos, int x, int y, int z, ChunkLoader_Server cl){
		if(!Item.RollDropChance(this.dropChance))
			return 0;

		CastCoord coord = new CastCoord(pos, x, y, z);
		cl.server.entityHandler.AddItem(new float3(coord.GetWorldX(), coord.GetWorldY()+Constants.ITEM_ENTITY_SPAWN_HEIGHT_BONUS, coord.GetWorldZ()), Item.GenerateForceVector(), ItemLoader.GetCopy(this.droppedItemID), Item.RandomizeDropQuantity(this.minDropQuantity, this.maxDropQuantity), cl);
		return 1;
	}
}