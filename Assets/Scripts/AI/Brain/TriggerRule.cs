using System;

/*
"When trigger, do action and/or go to a state"
	action must be instant. Durative behaviour belongs to states
	Higher priorities are tested first. cooldownSeconds keeps the rule from firing again for a while (per entity)
	goto is the name of a state. A state with children enters its initialChild
*/
[AIDoc("When trigger, do an instant action and/or go to a state")]
[Serializable]
public class TriggerRule{
	[AIDoc("State to go to. Left out: stays in the current state"), AIRef("STATE"), AIOptional]
	public string @goto;
	[AIDoc("Rules with higher priority are tested first"), AIOptional]
	public int priority;
	[AIDoc("Keeps the rule from firing again for this long (per entity)"), AIOptional]
	public float cooldownSeconds;

	[AIDoc("What makes the rule fire"), AIChild("trigger")]
	[NonSerialized] public AITrigger trigger;
	[AIDoc("Instant action done when it fires"), AIChild("action"), AIOptional]
	[NonSerialized] public AIAction action;
	[NonSerialized] public int gotoIndex = -1;
	[NonSerialized] public int cooldownTicks;
	[NonSerialized] public int ruleIndex;
}
