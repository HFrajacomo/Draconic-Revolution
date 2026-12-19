using System;

// Accepts dropped items that nobody is taking, except the ones this entity dropped while their owner cooldown lasts
[AIDoc("Items no one is taking, except the ones this player just dropped")]
[Serializable]
public class EF_PickupableDrop : EntityFilter{
	public override bool Accept(AbstractAI self, AbstractAI other, ref int meta){
		DroppedItemAI drop = other as DroppedItemAI;

		if(drop == null)
			return false;
		if(drop.IsClaimed())
			return false;
		if(drop.IsCreatedByPlayer() && drop.playerCode == self.entityCode)
			return false;

		return true;
	}
}
