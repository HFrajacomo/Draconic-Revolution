using UnityEngine;

/*
Something that happened to an entity, handled by its brain
	Events are structs kept in the EntityEventQueue of the entity, so posting one never allocates
	other is the entity that caused it (if any). otherIncarnation tells if that slot still holds the same entity
*/
public struct EntityEvent{
	public EntityEventType type;
	public int meta;
	public int sub;
	public Vector3 vector;
	public AbstractAI other;
	public uint otherIncarnation;

	public EntityEvent(EntityEventType type, int meta=0, int sub=0){
		this.type = type;
		this.meta = meta;
		this.sub = sub;
		this.vector = Vector3.zero;
		this.other = null;
		this.otherIncarnation = 0;
	}

	public EntityEvent(EntityEventType type, Vector3 vector, int meta=0){
		this.type = type;
		this.meta = meta;
		this.sub = 0;
		this.vector = vector;
		this.other = null;
		this.otherIncarnation = 0;
	}

	public EntityEvent(EntityEventType type, AbstractAI other, Vector3 vector, int meta, int sub){
		this.type = type;
		this.meta = meta;
		this.sub = sub;
		this.vector = vector;
		this.other = other;
		this.otherIncarnation = other.incarnation;
	}

	// Whether the entity that caused the event is still the same living entity
	public bool IsOtherValid(){
		return this.other != null && this.other.incarnation == this.otherIncarnation && !this.other.markedForDelete;
	}
}

/*
Types of events. COUNT must stay last: brains index their rule tables with these values
	BODY_LANDED: the body came to rest
	BODY_AIRBORNE: the body stopped resting
	SEES_ENTITY: a perception found an entity. other = entity, meta = filter value, sub = perception index, vector = entity position - eyes
	PICKED_UP: an entity took this one. vector = offset to the taker
	TIMER: an age timer fired. meta = timer index of the EntityDefinition
	ACTION_FINISHED: the durative action of the state ended. meta = 1 if it succeeded
	TARGET_LOST: the remembered target (BrainState.target) died, left, or wasn't seen for the memorySeconds of a tracking perception
	PATH_READY: a path asked to the PathScheduler arrived. meta = 1 if it reaches the goal, 0 if it only gets closer to it
	PATH_FAILED: a path asked to the PathScheduler couldn't be found
	HURT: attacks hit the entity in the last tick (CombatSystem). other = the attacker (none for console damage), meta = health it lost,
		vector = the knockback it got (blocks/s)
	STAGGER: its poise broke (CombatSystem). Its durative action stopped, and restarts when the stagger ends (AIBrain.Stagger)
*/
public enum EntityEventType : ushort {
	NONE,
	BODY_LANDED,
	BODY_AIRBORNE,
	SEES_ENTITY,
	PICKED_UP,
	TIMER,
	ACTION_FINISHED,
	TARGET_LOST,
	PATH_READY,
	PATH_FAILED,
	HURT,
	STAGGER,
	COUNT
}
