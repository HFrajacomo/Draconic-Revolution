using System;

/*
"When trigger, do action and/or go to a state"
	action must be instant. Durative behaviour belongs to states
	Higher priorities are tested first. cooldownSeconds keeps the rule from firing again for a while (per entity)
	goto is the name of a state. A state with children enters its initialChild
*/
[Serializable]
public class TriggerRule{
	public string @goto;
	public int priority;
	public float cooldownSeconds;

	[NonSerialized] public AITrigger trigger;
	[NonSerialized] public AIAction action;
	[NonSerialized] public int gotoIndex = -1;
	[NonSerialized] public int cooldownTicks;
	[NonSerialized] public int ruleIndex;
}
