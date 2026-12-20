using System;

/*
Picks the top-level state of a HierarchicalStateMachineBrain. Picked by the "selector" of the brain (see AITypeRegistry)
	Triggers: states only change through the goto of rules (monsters)
	Schedule (later): the in-game time picks the state (NPC routines). Utility (later): scores pick it
	OnEvent runs before the rules of every event. Returning a state index changes to it, -1 lets the rules decide
*/
[Serializable]
public abstract class StateSelector{
	public string type;

	public virtual void PostDeserialize(EntityDefinition definition, HierarchicalStateMachineBrain brain){}

	public abstract int OnEvent(AbstractAI ai, HierarchicalStateMachineBrain brain, in EntityEvent e);
}
