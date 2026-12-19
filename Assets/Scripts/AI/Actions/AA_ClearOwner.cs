using System;

// Lets the player that dropped this item pick it up again
[AIDoc("Instant: the player who dropped the item can pick it up from now on")]
[Serializable]
public class AA_ClearOwner : AIAction{
	public override void PostDeserialize(EntityDefinition definition){
		if(definition.type != EntityType.DROP)
			throw new DeserializationErrorException($"[AA_ClearOwner] Entity {definition.name} isn't a DROP and can't use this action");
	}

	public override ActionStatus OnStart(AbstractAI ai, in EntityEvent cause){
		((DroppedItemAI)ai).ClearOwner();
		return ActionStatus.SUCCESS;
	}
}
