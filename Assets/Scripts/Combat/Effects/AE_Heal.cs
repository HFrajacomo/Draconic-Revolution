using System;

// Heals the target by the sum of the terms over the attacker's sheet (type "Heal"). Never above its maximum health
[AIDoc("Heals the target by the sum of the terms. Use it in attacks that hit ALLY or SELF")]
[Serializable]
public class AE_Heal : AttackEffect{
	[AIDoc("Parts of the amount, summed"), AIChild("damageTerm")]
	[NonSerialized] public DamageTerm[] terms;


	public override void Parse(string json, string context){
		this.terms = AE_Damage.ParseTerms(json, context);
	}

	public override void PostDeserialize(AttackDefinition attack, string context){
		if(this.terms.Length == 0)
			throw new DeserializationErrorException($"[AE_Heal] {context} has no terms: it would never heal");

		for(int i=0; i < this.terms.Length; i++)
			this.terms[i].PostDeserialize($"{context}.terms[{i}]");
	}

	public override bool Build(in AttackHit hit, out DamagePacket packet){
		packet = new DamagePacket(DamagePacketKind.HEAL, hit.attacker, hit.target, hit.GetAttackCode(), hit.hitPoint);
		packet.amount = GetAmount(hit.snapshot, this.terms, hit.attacker);
		return packet.amount > 0f;
	}

	public override float Snapshot(AbstractAI attacker){
		return DamageResolver.Offense(this.terms, attacker);
	}
}
