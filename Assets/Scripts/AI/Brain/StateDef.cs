using System;

/*
A state of a HierarchicalStateMachineBrain
	Only leaf states are ever current. A parent state gives its rules to its children and sends gotos to its initialChild
	perception lists the perceptions that scan while in this state. disableBody stops the body
	animation (a stance) and expression are shown by clients, through the model of the definition (ModelDescriptor). Empty ones are inherited from the parent
*/
[Serializable]
public class StateDef{
	public string name;
	public string parent;
	public string initialChild;
	public string[] perception;
	public bool disableBody;
	public string animation;
	public string expression;

	[NonSerialized] public AIAction action;
	[NonSerialized] public TriggerRule[] rules;
	[NonSerialized] public int index;
	[NonSerialized] public int parentIndex = -1;
	[NonSerialized] public int initialChildIndex = -1;
	[NonSerialized] public uint perceptionMask;
	// Rules of this state, its parents and anyState, by EntityEventType, highest priority first. Null where no rule listens
	[NonSerialized] public TriggerRule[][] rulesByEvent;
}
