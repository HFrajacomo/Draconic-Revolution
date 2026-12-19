using System;

/*
Moves this dropped item's stack into the one that was seen (a SEES_ENTITY event filtered by EF_MergeableStack)
	The receiving stack has its age reset. This item despawns when its stack is emptied
*/
[AIDoc("Instant: moves this dropped item's stack into the one that was seen, despawning if emptied")]
[Serializable]
public class AA_MergeStack : AIAction{
	public override void PostDeserialize(EntityDefinition definition){
		if(definition.type != EntityType.DROP)
			throw new DeserializationErrorException($"[AA_MergeStack] Entity {definition.name} isn't a DROP and can't use this action");
	}

	public override ActionStatus OnStart(AbstractAI ai, in EntityEvent cause){
		if(!cause.IsOtherValid())
			return ActionStatus.FAIL;

		DroppedItemAI drop = (DroppedItemAI)ai;
		DroppedItemAI target = cause.other as DroppedItemAI;

		if(target == null || target.IsClaimed())
			return ActionStatus.FAIL;

		ItemStack own = drop.GetItemStack();
		// Measured again: another stack may have merged into the target since the scan (cause.meta)
		int room = own.GetStacksize() - target.GetItemStackAmount();

		if(room <= 0)
			return ActionStatus.FAIL;

		// Can fill the other stack and still has items
		if(own.GetAmount() >= room){
			own.SetAmount((byte)(own.GetAmount() - room));
			target.SetItemStackAmount(own.GetStacksize());
			target.SetAge(0);

			if(own.GetAmount() == 0)
				drop.Despawn();
		}
		else{
			target.SetItemStackAmount((byte)(target.GetItemStackAmount() + own.GetAmount()));
			target.SetAge(0);
			own.SetAmount(0);
			drop.Despawn();
		}

		return ActionStatus.SUCCESS;
	}
}
