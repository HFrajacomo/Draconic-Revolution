using System;
using UnityEngine;

/*
Durative: attacks the brain's target (SetTarget) once with an attack of Resources/Combat/Attacks (type "Attack")
	1. Waits, facing the target, until the attack's cooldown is over (cooldowns are per entity and survive state changes)
	2. Starts the swing: clients play animation (MOBANIM), then after windupSeconds the attack lands (AttackDefinition.Execute)
	3. Recovers for recoverySeconds, then succeeds. It fails when the target is gone or left the attack's range while it waited
	Rig timing lives here (windup, recovery, the animator state), so one attack file serves every monster
	ActionContext: phase (0 waiting, 1 windup, 2 recovery), untilTick (end of the current phase)
*/
[AIDoc("Durative: attacks the brain's target once (waits for the cooldown, swings, recovers). Fails when the target is gone or out of range")]
[Serializable]
public class AA_Attack : AIAction{
	[AIDoc("Attack of Resources/Combat/Attacks"), AIRef("ATTACK")]
	public string attack;
	[AIDoc("Animator state clients play when the swing starts. Empty: none"), AIRef("ANIMATOR_STATE"), AIOptional]
	public string animation;
	[AIDoc("Seconds from the start of the swing to the moment it lands (the hit frame of the animation)")]
	public float windupSeconds;
	[AIDoc("Seconds it stays still after the attack landed, before it's done")]
	public float recoverySeconds;
	[AIDoc("Turns to face the target while waiting and winding up. Left out: true"), AIOptional]
	public bool faceTarget = true;

	[NonSerialized] private AttackDefinition definition;
	[NonSerialized] private int animationHash;
	[NonSerialized] private int windupTicks;
	[NonSerialized] private int recoveryTicks;

	private static readonly int PHASE_WAIT = 0;
	private static readonly int PHASE_WINDUP = 1;
	private static readonly int PHASE_RECOVERY = 2;
	// The swing starts once it faces the target this closely (degrees)
	private static readonly float FACING_DEGREES = 30f;
	// While waiting, a target this much farther than the attack's range is out of reach
	private static readonly float RANGE_SLACK = 0.5f;


	public override void PostDeserialize(EntityDefinition entity){
		// The entity's variant when its attackOverrides change this attack's damage type or element
		this.definition = entity.GetAttack(this.attack, $"Entity {entity.name}.Attack");
		this.animationHash = string.IsNullOrEmpty(this.animation) ? 0 : Animator.StringToHash(this.animation);
		this.windupTicks = EntityDefinition.SecondsToTicks(this.windupSeconds);
		this.recoveryTicks = EntityDefinition.SecondsToTicks(this.recoverySeconds);

		if(this.windupSeconds < 0f || this.recoverySeconds < 0f)
			throw new DeserializationErrorException($"[AA_Attack] Entity {entity.name}: windupSeconds and recoverySeconds can't be negative");
		if(this.definition.delivery is AD_Projectile projectile && projectile.thrownItem)
			throw new DeserializationErrorException($"[AA_Attack] Entity {entity.name}: {this.attack} draws the item a player threw (thrownItem), so monsters can't use it");
		if(entity.type == EntityType.PLAYER)
			throw new DeserializationErrorException($"[AA_Attack] Entity {entity.name}: players attack through their battle style (AN_AttackHitBehaviour)");
	}

	public override bool IsDurative(){return true;}

	public override ActionStatus OnStart(AbstractAI ai, in EntityEvent cause){
		if(ai.brainState.GetValidTarget() == null)
			return ActionStatus.FAIL;

		ai.actionContext.phase = PHASE_WAIT;
		return ActionStatus.RUNNING;
	}

	public override ActionStatus OnTick(AbstractAI ai){
		AbstractAI target = ai.brainState.GetValidTarget();
		long now = ai.GetHandler().currentTick;

		if(ai.actionContext.phase == PHASE_WAIT){
			if(target == null || !InRange(ai, target))
				return ActionStatus.FAIL;
			if(this.faceTarget)
				ai.bodyState.SetFacing(target.position);
			if(!ai.IsAttackReady(this.definition))
				return ActionStatus.RUNNING;
			if(this.faceTarget && !IsFacing(ai, target.position))
				return ActionStatus.RUNNING;

			ai.StartAttackCooldown(this.definition, this.definition.cooldownTicks);
			ai.actionContext.phase = PHASE_WINDUP;
			ai.actionContext.untilTick = now + this.windupTicks;

			if(this.animationHash != 0 && ai is MobAI)
				((MobAI)ai).SendAnimation(this.animationHash);
		}

		if(ai.actionContext.phase == PHASE_WINDUP){
			if(this.faceTarget && target != null)
				ai.bodyState.SetFacing(target.position);
			if(now < ai.actionContext.untilTick)
				return ActionStatus.RUNNING;

			this.definition.Execute(ai, new AttackAim(ai.rotation.y, GetPitch(ai, target), target));

			if(ai.markedForDelete)
				return ActionStatus.FAIL;

			ai.bodyState.ClearIntent();
			ai.actionContext.phase = PHASE_RECOVERY;
			ai.actionContext.untilTick = now + this.recoveryTicks;
		}

		if(now < ai.actionContext.untilTick)
			return ActionStatus.RUNNING;

		return ActionStatus.SUCCESS;
	}

	public override void OnEnd(AbstractAI ai){
		ai.bodyState.ClearIntent();
	}

	// Aims the slash at the middle of the target (degrees, positive looks down), level when there is none
	private static float GetPitch(AbstractAI ai, AbstractAI target){
		Vector3 delta;

		if(target == null)
			return 0f;

		delta = target.GetCenterPosition() - ai.GetEyePosition();
		return -Mathf.Atan2(delta.y, Mathf.Sqrt(delta.x*delta.x + delta.z*delta.z)) * Mathf.Rad2Deg;
	}

	// Attacks reach out from the eyes (AD_Melee)
	private bool InRange(AbstractAI ai, AbstractAI target){
		Vector3 origin = ai.GetEyePosition();
		float range = this.definition.delivery.GetRange() + RANGE_SLACK;

		return (AD_Melee.ClosestPoint(target, origin) - origin).sqrMagnitude <= range * range;
	}

	private static bool IsFacing(AbstractAI ai, Vector3 point){
		float dx = point.x - ai.position.x;
		float dz = point.z - ai.position.z;

		if(dx*dx + dz*dz < 0.0001f)
			return true;

		return Mathf.Abs(Mathf.DeltaAngle(ai.rotation.y, Mathf.Atan2(dx, dz) * Mathf.Rad2Deg)) <= FACING_DEGREES;
	}
}
