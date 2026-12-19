using UnityEngine;

/*
One target hit by one attack, handed by a delivery to every effect of the attack (AttackEffect.Build)
	attacker is null for hits that have no source (console commands)
	hitPoint is the point of the target's hitbox that was hit. direction is where the attack pushes (unit, horizontal)
	snapshot: the amounts of the effects taken at launch, by effect index (projectiles, see AttackEffect.Snapshot). null: taken from
	the attacker at the moment of the hit. attackerFaction is used for the hit when the attacker is gone
*/
public struct AttackHit{
	public AttackDefinition attack;
	public AbstractAI attacker;
	public AbstractAI target;
	public Vector3 hitPoint;
	public Vector3 direction;
	public float[] snapshot;

	public AttackHit(AttackDefinition attack, AbstractAI attacker, AbstractAI target, Vector3 hitPoint, Vector3 direction){
		this.attack = attack;
		this.attacker = attacker;
		this.target = target;
		this.hitPoint = hitPoint;
		this.direction = direction;
		this.snapshot = null;
	}

	public AttackHit(AttackDefinition attack, AbstractAI attacker, AbstractAI target, Vector3 hitPoint, Vector3 direction, float[] snapshot){
		this = new AttackHit(attack, attacker, target, hitPoint, direction);
		this.snapshot = snapshot;
	}

	public int GetAttackCode(){
		return this.attack != null ? this.attack.code : -1;
	}
}
