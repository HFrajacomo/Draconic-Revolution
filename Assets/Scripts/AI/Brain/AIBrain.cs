using System;

/*
Decides what an entity does from the events that happen to it. Picked by the "brain" of an EntityDefinition (see AITypeRegistry)
	Brains are shared by every entity of a definition: everything that changes lives in AbstractAI.brainState and AbstractAI.actionContext
*/
[Serializable]
public abstract class AIBrain{
	public string type;

	// Reads the polymorphic parts of the brain's JSON (comments already removed). context names the file for error messages
	public abstract void Parse(string json, string context);

	public abstract void PostDeserialize(EntityDefinition definition);

	// Starts a new entity
	public abstract void Initialize(AbstractAI ai);

	// Handles every queued event of the entity
	public abstract void ProcessEvents(AbstractAI ai);

	// Runs one tick of the current durative action
	public abstract void TickAction(AbstractAI ai);

	// Bit i set means perception i of the definition scans in this tick
	public abstract uint GetPerceptionMask(AbstractAI ai);

	public abstract bool IsBodyEnabled(AbstractAI ai);

	// Whether the brain has something to do in the next tick even with no events (scans or a running action)
	public abstract bool HasActiveWork(AbstractAI ai);

	/*
	Health reached 0 (CombatSystem). Marks the entity dead and starts its death (a deathState). Returns false when the brain
	has no death of its own: the entity is then despawned at once
	*/
	public virtual bool Kill(AbstractAI ai){return false;}

	// The entity's poise broke: its durative action stops until untilTick (CombatSystem). Brains without actions ignore it
	public virtual void Stagger(AbstractAI ai, long untilTick){}
}
