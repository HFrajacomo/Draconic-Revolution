using System;

// Fires when another entity takes this one (AA_PickupItem)
[AIDoc("A player took the whole stack")]
[Serializable]
public class TR_PickedUp : AITrigger{
	public override EntityEventType GetEventType(){return EntityEventType.PICKED_UP;}
}
