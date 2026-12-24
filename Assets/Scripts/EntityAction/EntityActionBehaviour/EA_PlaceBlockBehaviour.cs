using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Unity.Mathematics;

[Serializable]
public class EA_PlaceBlockBehaviour : EntityActionBehaviour {
	public string blockName;

	// Keeps blockName: every action slot gets a copy made after the item's actionArguments were injected (IT_GetItemActionBehaviour)
	public override EntityActionBehaviour Copy(){return new EA_PlaceBlockBehaviour(){blockName = this.blockName};}

	public override void SetArguments(DualString[] arguments){
		for(int i=0; i < arguments.Length; i++){
			if(arguments[i].key == "blockName"){
				this.blockName = arguments[i].value;
				continue;
			}
		}
	}

	public override void OnPrimaryPlayer(ChunkLoader cl, EntityAction ea, ItemStack its, ulong code){
		ItemStack connectedStack = ea.GetItemStack(cl.playerInventoryManager);
		Item it = connectedStack.GetItem();
		ushort blockID;

		if(this.blockName == null || this.blockName == ""){
			blockID = VoxelLoader.GetBlockID(it.codename);
		}
		else{
			blockID = VoxelLoader.GetBlockID(this.blockName);
		}

		if(this.PlaceBlock(cl, blockID, it.GetID(), (byte)(connectedStack.GetAmount()-1), ea)){
			cl.playerInventoryManager.SubToCounter(it.GetID(), 1);

			if(connectedStack.Decrement()){
				if(ea.GetConnectedStackInventory() == 1)
					cl.hotbarHandler.hotbar.SetNull(ea.GetConnectedStackSlot());

				cl.playerInventoryManager.SetNull(ea.GetConnectedStackInventory(), ea.GetConnectedStackSlot());
				
				if(cl.playerInventoryManager.GetItemCount(it.GetID()) <= 0){
					cl.hotbarHandler.actionHotbar.SetNull(PlayerHotbarHandler.attackHotbarSlot);
				}
				connectedStack = null;
			}

			if(ea.GetConnectedStackInventory() == 1)
				cl.hotbarHandler.DrawHotbarSlot(ea.GetConnectedStackSlot());

			cl.hotbarHandler.DrawActionHotbar();
			cl.hotbarHandler.playerInventoryManager.SendInventoryDataToServer();
		}
	}

	// Place: named after the block it places (blockName, or the block of the connected item). No tooltip while no stack is connected
	public override bool OnTooltip(ChunkLoader cl, EntityAction ea, ItemStack its, ref ActionTooltip tooltip){
		string block;

		if(this.blockName != null && this.blockName != "")
			block = this.blockName;
		else if(its != null)
			block = its.GetItem().codename;
		else
			return false;

		tooltip.type = ActionTooltipType.PLACE;
		tooltip.name = GetBlockDisplayName(block);
		return true;
	}

	/*
	Blocks have no translated names of their own: the item of the same codename (the one that places it) gives it, like the item tooltip shows it
		Falls back to the voxel's name for blocks no item places
	*/
	private static string GetBlockDisplayName(string block){
		if(ItemLoader.Contains(block))
			return ItemLoader.GetItem(block).GetDisplayName();
		if(VoxelLoader.HasVoxel(block))
			return VoxelLoader.GetName(VoxelLoader.GetBlockID(block));
		return block;
	}

	public override void OnSecondaryPlayer(ChunkLoader cl, EntityAction ea, ItemStack its, ulong code){OnPrimaryPlayer(cl, ea, its, code);}

	// Origin of the placed item is sent so the server can echo it back in case of a PlacementDenied
	private bool PlaceBlock(ChunkLoader cl, ushort blockCode, ushort itemID, byte newQuantity, EntityAction ea){
		PlayerRaycast raycast = cl.playerRaycast;
		CastCoord targetBlock = raycast.GetLastHitCoords();
		int x = targetBlock.GetWorldX();
		int y = targetBlock.GetWorldY();
		int z = targetBlock.GetWorldZ();

		// Won't happen if not raycasting something
		if(!raycast.GetCurrentHitCoords().active)
			return false;

		if(cl.GetBlock(targetBlock) != 0 || cl.placementPredictor.Has(targetBlock))
			return false;

		// Voxels that add to the terrain collider can't be placed inside players or MOBs
		if(VoxelLoader.CheckAddsToCollider(blockCode) && (cl.playerMovement.OccupiesVoxel(x, y, z) || cl.client.entityHandler.IsVoxelOccupiedByPlayer(x, y, z) || cl.client.entityHandler.IsVoxelOccupiedByMob(x, y, z)))
			return false;

		NetMessage message = new NetMessage(NetCode.PLACEBLOCK);
		message.PlaceBlock(targetBlock.GetChunkPos(), targetBlock.blockX, targetBlock.blockY, targetBlock.blockZ, cl.playerRaycast.facing, blockCode, ea.GetConnectedStackSlot(), newQuantity, ea.GetConnectedStackInventory(), itemID, cl.playerMovement.IsInJump(), actionSlot:PlayerHotbarHandler.attackHotbarSlot, actionID:ea.GetID());
		cl.client.Send(message);
		cl.placementPredictor.Predict(targetBlock, blockCode);
		return true;
	}
}