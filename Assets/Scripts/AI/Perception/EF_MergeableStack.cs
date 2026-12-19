using System;

/*
Accepts resting dropped items of the same item as this one that still have room in their stack
	meta = amount the other stack can still take
*/
[AIDoc("Only resting stacks of the same item that aren't full nor being picked up")]
[Serializable]
public class EF_MergeableStack : EntityFilter{
	public override void PostDeserialize(EntityDefinition definition){
		if(definition.type != EntityType.DROP)
			throw new DeserializationErrorException($"[EF_MergeableStack] Entity {definition.name} isn't a DROP and can't use this filter");
	}

	public override bool Accept(AbstractAI self, AbstractAI other, ref int meta){
		DroppedItemAI drop = self as DroppedItemAI;
		DroppedItemAI target = other as DroppedItemAI;

		if(drop == null || target == null)
			return false;
		if(target.IsClaimed())
			return false;

		ItemStack own = drop.GetItemStack();
		ItemStack theirs = target.GetItemStack();

		if(own.GetID() != theirs.GetID())
			return false;
		if(!target.IsStanding())
			return false;
		if(theirs.IsFull())
			return false;

		meta = own.GetStacksize() - theirs.GetAmount();
		return true;
	}
}
