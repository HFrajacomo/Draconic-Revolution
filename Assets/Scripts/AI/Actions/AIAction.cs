using System;

public enum ActionStatus : byte {
	RUNNING,
	SUCCESS,
	FAIL
}

/*
Something an entity does. Picked by the "action" of a state or of a TriggerRule (see AITypeRegistry)
	Instant actions do everything in OnStart and are fired by rules
	Durative actions (IsDurative) are the action of a state: they return RUNNING and continue in OnTick every tick until they finish
	Actions are shared by every entity of a definition: progress is kept in AbstractAI.actionContext
*/
[Serializable]
public abstract class AIAction{
	public string type;

	public virtual void PostDeserialize(EntityDefinition definition){}

	public abstract ActionStatus OnStart(AbstractAI ai, in EntityEvent cause);

	public virtual ActionStatus OnTick(AbstractAI ai){return ActionStatus.SUCCESS;}

	public virtual void OnEnd(AbstractAI ai){}

	// Whether the action continues over many ticks. Only states can run these
	public virtual bool IsDurative(){return false;}

	// Whether a running action needs the entity awake. Actions that only wait for events let it sleep
	public virtual bool KeepsAwake(){return true;}
}
