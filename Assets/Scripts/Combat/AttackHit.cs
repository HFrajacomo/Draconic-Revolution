using UnityEngine;

/*
One target hit by one attack, handed by a delivery to every effect of the attack (AttackEffect.Build)
	attacker is null for hits that have no source (console commands)
	hitPoint is the point of the target's hitbox that was hit. direction is where the attack pushes (unit, horizontal)
*/
public struct AttackHit{
	public AttackDefinition attack;
	public AbstractAI attacker;
	public AbstractAI target;
	public Vector3 hitPoint;
	public Vector3 direction;

	public AttackHit(AttackDefinition attack, AbstractAI attacker, AbstractAI target, Vector3 hitPoint, Vector3 direction){
		this.attack = attack;
		this.attacker = attacker;
		this.target = target;
		this.hitPoint = hitPoint;
		this.direction = direction;
	}

	public int GetAttackCode(){
		return this.attack != null ? this.attack.code : -1;
	}
}
