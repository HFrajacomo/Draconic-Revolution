using System;

/*
Fires when attacks hit the entity (HURT, once per tick it was hit). The event's entity is the attacker, so SetTarget targets it
	minDamage: only hits that took at least this much health (0: every hit, even fully resisted ones)
*/
[AIDoc("Attacks hit it. The attacker becomes the event's entity, so SetTarget targets it")]
[Serializable]
public class TR_Hurt : AITrigger{
	[AIDoc("Least health the hits must have taken (0: every hit)"), AIOptional]
	public int minDamage;

	public override EntityEventType GetEventType(){return EntityEventType.HURT;}

	public override bool Evaluate(AbstractAI ai, in EntityEvent e){
		return e.meta >= this.minDamage;
	}
}
