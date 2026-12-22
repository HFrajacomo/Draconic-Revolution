using System;
using UnityEngine;

/*
Fires when a perception sees the brain's target (SetTarget) within distance (SEES_ENTITY)
	distance is measured like melee reach: from this entity's middle to the closest point of the target's hitbox.
	Within height above or below its middle. perception limits it to one named perception (empty = any)
	minDistance makes a band (5 to 14 blocks for a ranged attack), and attackReady only fires once that attack's
	cooldown passed, so the brain never enters an attack state just to stand waiting
*/
[AIDoc("A perception sees the brain's target between minDistance and distance (from its middle to the target's hitbox, like melee reach), optionally only when an attack is ready")]
[Serializable]
public class TR_TargetInRange : AITrigger{
	[AIDoc("Blocks from its middle to the closest point of the target's hitbox")]
	public float distance;
	[AIDoc("The target must be at least this far (same measure as distance). Left out: 0"), AIOptional]
	public float minDistance = 0f;
	[AIDoc("Blocks above or below its middle the target may be. Left out: 1.5"), AIOptional]
	public float height = 1.5f;
	[AIDoc("Perception that must have seen it. Empty: any"), AIRef("PERCEPTION"), AIOptional]
	public string perception;
	[AIDoc("Only fires when this attack's cooldown passed. Empty: always"), AIRef("ATTACK"), AIOptional]
	public string attackReady;

	[NonSerialized] private int perceptionIndex = -1;
	[NonSerialized] private AttackDefinition readyAttack;


	public override void PostDeserialize(EntityDefinition definition){
		if(this.distance <= 0f)
			throw new DeserializationErrorException($"[TR_TargetInRange] Entity {definition.name}: distance must be bigger than 0");
		if(this.minDistance < 0f || this.minDistance > this.distance)
			throw new DeserializationErrorException($"[TR_TargetInRange] Entity {definition.name}: minDistance must be between 0 and distance");

		this.readyAttack = string.IsNullOrEmpty(this.attackReady) ? null : definition.GetAttack(this.attackReady, $"Entity {definition.name}.TargetInRange");
		this.perceptionIndex = string.IsNullOrEmpty(this.perception) ? -1 : definition.GetPerceptionIndex(this.perception);
	}

	public override EntityEventType GetEventType(){return EntityEventType.SEES_ENTITY;}

	public override bool Evaluate(AbstractAI ai, in EntityEvent e){
		AbstractAI target;
		Vector3 origin, delta;

		if(this.perceptionIndex >= 0 && e.sub != this.perceptionIndex)
			return false;

		target = ai.brainState.GetValidTarget();

		if(target == null || target != e.other)
			return false;
		if(this.readyAttack != null && !ai.IsAttackReady(this.readyAttack))
			return false;

		origin = ai.GetCenterPosition();
		delta = AD_Melee.ClosestPoint(target, origin) - origin;

		if(Mathf.Abs(delta.y) > this.height)
			return false;

		float sqr = delta.sqrMagnitude;

		return sqr <= this.distance * this.distance && sqr >= this.minDistance * this.minDistance;
	}
}
