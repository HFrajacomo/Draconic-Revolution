using System;

// Fires when the remembered target (SetTarget) dies, leaves, or isn't seen by a perception with tracksTarget for its memorySeconds
[Serializable]
public class TR_TargetLost : AITrigger{
	public override EntityEventType GetEventType(){return EntityEventType.TARGET_LOST;}
}
