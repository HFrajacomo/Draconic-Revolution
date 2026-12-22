using System;

// A fixed amount, whoever attacks (type "Fixed")
[AIDoc("A fixed amount, whoever attacks")]
[Serializable]
public class DT_Fixed : DamageTerm{
	[AIDoc("The amount")]
	public float amount;

	public override float Evaluate(AbstractAI attacker, CreatureSheet sheet){
		return this.amount;
	}

	public override float Estimate(CreatureSheet sheet, BaseWeapon mainWeapon){
		return this.amount;
	}
}
