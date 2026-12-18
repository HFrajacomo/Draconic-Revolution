using System;

/*
The condition of a TriggerRule. Picked by the "trigger" of a rule (see AITypeRegistry)
	Every trigger listens to one EntityEventType, so brains only test the triggers of the event that happened
	Triggers are shared by every entity of a definition and keep nothing per entity
*/
[Serializable]
public abstract class AITrigger{
	public string type;

	public virtual void PostDeserialize(EntityDefinition definition){}

	public abstract EntityEventType GetEventType();

	public virtual bool Evaluate(AbstractAI ai, in EntityEvent e){return true;}
}
