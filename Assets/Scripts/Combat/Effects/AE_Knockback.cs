using System;
using UnityEngine;

/*
Pushes the target away from the attack (type "Knockback")
	force is the sideways speed given, along the attack's direction, and up the upward speed, both in blocks/s
	Monsters get it as an impulse of their body (EntityBody.AddImpulse), which can push them off ledges. Players get PLAYERKNOCKBACK
*/
[AIDoc("Pushes the target away from the attacker")]
[Serializable]
public class AE_Knockback : AttackEffect{
	[AIDoc("Sideways speed given to the target, in blocks/s")]
	public float force;
	[AIDoc("Upward speed given to the target, in blocks/s"), AIOptional]
	public float up;


	public override void PostDeserialize(AttackDefinition attack, string context){
		if(this.force < 0f || this.up < 0f)
			throw new DeserializationErrorException($"[AE_Knockback] {context}: force and up can't be negative");
	}

	public override bool Build(in AttackHit hit, out DamagePacket packet){
		packet = new DamagePacket(DamagePacketKind.KNOCKBACK, hit.attacker, hit.target, hit.GetAttackCode(), hit.hitPoint);
		packet.vector = hit.direction * this.force + Vector3.up * this.up;
		return this.force > 0f || this.up > 0f;
	}
}
