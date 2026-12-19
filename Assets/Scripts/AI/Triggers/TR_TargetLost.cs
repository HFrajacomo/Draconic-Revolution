using System;

// Fires when the remembered target (SetTarget) dies, leaves, or isn't seen by a perception with tracksTarget for its memorySeconds
[AIDoc("The brain's target left, died or wasn't seen for the perception's memorySeconds")]
[Serializable]
public class TR_TargetLost : AITrigger{
	public override EntityEventType GetEventType(){return EntityEventType.TARGET_LOST;}
}
