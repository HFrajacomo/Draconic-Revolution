using System;

// Fires when the body stops resting
[Serializable]
public class TR_BodyAirborne : AITrigger{
	public override EntityEventType GetEventType(){return EntityEventType.BODY_AIRBORNE;}
}
