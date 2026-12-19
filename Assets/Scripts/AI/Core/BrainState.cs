using UnityEngine;

/*
Per-entity state of an AIBrain
	state is the index of the current (leaf) state in the brain's definition
	ruleCooldowns is only allocated if a rule of the definition has a cooldown, and keeps the tick each rule can fire again

	Target memory (SetTarget, ClearTarget, GoToEntity and the perceptions with tracksTarget):
		target and targetIncarnation are the remembered entity. targetLastSeenPosition and targetLastSeenTick are where and when it was last seen
		targetLostPosted keeps TARGET_LOST from being posted more than once for the same target
*/
public struct BrainState{
	public int state;
	public long stateEnterTick;
	public bool actionRunning;
	public long[] ruleCooldowns;

	public AbstractAI target;
	public uint targetIncarnation;
	public Vector3 targetLastSeenPosition;
	public long targetLastSeenTick;
	public bool targetLostPosted;


	public void SetTarget(AbstractAI other, long tick){
		this.target = other;
		this.targetIncarnation = other.incarnation;
		this.targetLastSeenPosition = other.position;
		this.targetLastSeenTick = tick;
		this.targetLostPosted = false;
	}

	public void ClearTarget(){
		this.target = null;
		this.targetIncarnation = 0;
		this.targetLostPosted = false;
	}

	public bool HasTarget(){
		return this.target != null;
	}

	// The remembered target, or null if there is none or it died (its slot may hold another entity by now)
	public AbstractAI GetValidTarget(){
		if(this.target == null)
			return null;
		if(this.target.incarnation != this.targetIncarnation || this.target.markedForDelete)
			return null;

		return this.target;
	}
}
