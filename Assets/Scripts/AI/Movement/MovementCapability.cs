using System;

/*
A way an entity's body can move (an element of "movement" in an EntityDefinition, see AITypeRegistry)
	Each capability teaches the same rule to the two sides that need it, so an entity never plans a move it can't make:
		the pathfinder (FindPathJob) gets the moves it may use, and the body (WalkerBody) learns how to make them
	Walk: moving on flat ground. Jump: climbing ledges. Fall: dropping down into holes
	An entity without Jump can't climb at all, and one without Fall never walks off an edge
	The EntityDefinition keeps the capability of each kind in walk, jump and fall (null when missing)
*/
[Serializable]
public abstract class MovementCapability{
	public string type;

	public virtual void PostDeserialize(EntityDefinition definition){}
}
