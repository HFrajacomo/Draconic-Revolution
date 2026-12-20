using System;

// Fires when the body stops resting
[AIDoc("The body left the ground (the voxel under it was removed)")]
[Serializable]
public class TR_BodyAirborne : AITrigger{
	public override EntityEventType GetEventType(){return EntityEventType.BODY_AIRBORNE;}
}
