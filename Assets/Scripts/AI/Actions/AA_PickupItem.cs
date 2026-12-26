using System;
using UnityEngine;

/*
A player takes the dropped item it saw (a SEES_ENTITY event filtered by EF_PickupableDrop) into its inventory
	If the whole stack fits, the item is claimed right away, so no other player can take it in the same tick, and it's told to fly to the player
	Otherwise the remainder stays on the ground
	The inventory is sent once at the end of the player's tick (PlayerAI)
*/
[AIDoc("Instant: a player takes the dropped item it saw into its inventory, as much as fits")]
[Serializable]
public class AA_PickupItem : AIAction{
	public override void PostDeserialize(EntityDefinition definition){
		if(definition.type != EntityType.PLAYER)
			throw new DeserializationErrorException($"[AA_PickupItem] Entity {definition.name} isn't a PLAYER and can't use this action");
	}

	public override ActionStatus OnStart(AbstractAI ai, in EntityEvent cause){
		if(!cause.IsOtherValid())
			return ActionStatus.FAIL;

		PlayerAI player = (PlayerAI)ai;
		DroppedItemAI drop = cause.other as DroppedItemAI;

		if(drop == null || drop.IsClaimed())
			return ActionStatus.FAIL;

		ItemStack dropStack = drop.GetItemStack();
		byte taken = player.TakeItems(dropStack);

		if(taken == 0)
			return ActionStatus.FAIL;

		drop.SendPickup(ai);

		if(taken == dropStack.GetAmount()){
			drop.Claim();
			drop.PostEvent(new EntityEvent(EntityEventType.PICKED_UP, -cause.vector));
		}
		else{
			drop.SetItemStackAmount((byte)(dropStack.GetAmount() - taken));
		}

		return ActionStatus.SUCCESS;
	}
}
