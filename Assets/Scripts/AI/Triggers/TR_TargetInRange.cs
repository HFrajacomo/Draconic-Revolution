using System;
using UnityEngine;

/*
Fires when a perception sees the brain's target (SetTarget) within distance (SEES_ENTITY)
	distance is measured like melee reach: from this entity's middle to the closest point of the target's hitbox.
	Within height above or below its middle. perception limits it to one named perception (empty = any)
*/
[AIDoc("A perception sees the brain's target within distance (from its middle to the target's hitbox, like melee reach)")]
[Serializable]
public class TR_TargetInRange : AITrigger{
	[AIDoc("Blocks from its middle to the closest point of the target's hitbox")]
	public float distance;
	[AIDoc("Blocks above or below its middle the target may be. Left out: 1.5"), AIOptional]
	public float height = 1.5f;
	[AIDoc("Perception that must have seen it. Empty: any"), AIRef("PERCEPTION"), AIOptional]
	public string perception;

	[NonSerialized] private int perceptionIndex = -1;


	public override void PostDeserialize(EntityDefinition definition){
		if(this.distance <= 0f)
			throw new DeserializationErrorException($"[TR_TargetInRange] Entity {definition.name}: distance must be bigger than 0");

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

		origin = ai.GetCenterPosition();
		delta = AD_Melee.ClosestPoint(target, origin) - origin;

		return Mathf.Abs(delta.y) <= this.height && delta.sqrMagnitude <= this.distance * this.distance;
	}
}
