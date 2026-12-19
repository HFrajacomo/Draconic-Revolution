using System;

/*
A state of a HierarchicalStateMachineBrain
	Only leaf states are ever current. A parent state gives its rules to its children and sends gotos to its initialChild
	perception lists the perceptions that scan while in this state. disableBody stops the body
	animation (a stance) and expression are shown by clients, through the model of the definition (ModelDescriptor). Empty ones are inherited from the parent
*/
[AIDoc("A state of the state machine. Only leaf states are ever current: a parent gives its rules to its children")]
[Serializable]
public class StateDef{
	[AIDoc("Name of the state, used by gotos")]
	public string name;
	[AIDoc("State whose rules this one inherits"), AIRef("STATE"), AIOptional]
	public string parent;
	[AIDoc("Child entered when a goto names this state"), AIRef("STATE"), AIOptional]
	public string initialChild;
	[AIDoc("Perceptions that scan while in this state"), AIRef("PERCEPTION"), AIOptional]
	public string[] perception;
	[AIDoc("Stops the body (no physics) while in this state"), AIOptional]
	public bool disableBody;
	[AIDoc("Stance shown by clients (model.stances). Empty: the parent's"), AIRef("STANCE"), AIOptional]
	public string animation;
	[AIDoc("Face shown by clients (model.expressions). Empty: the parent's"), AIRef("EXPRESSION"), AIOptional]
	public string expression;

	[AIDoc("Durative action run while in this state"), AIChild("action"), AIOptional]
	[NonSerialized] public AIAction action;
	[AIDoc("When trigger, do an instant action and/or go to a state"), AIChild, AIOptional]
	[NonSerialized] public TriggerRule[] rules;
	[NonSerialized] public int index;
	[NonSerialized] public int parentIndex = -1;
	[NonSerialized] public int initialChildIndex = -1;
	[NonSerialized] public uint perceptionMask;
	// Rules of this state, its parents and anyState, by EntityEventType, highest priority first. Null where no rule listens
	[NonSerialized] public TriggerRule[][] rulesByEvent;
}
