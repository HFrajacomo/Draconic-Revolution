using System;

// Fires when the entity's poise broke. Its durative action already stopped, and restarts when the stagger ends (staggerSeconds of COMBAT.json)
[AIDoc("Its poise broke: its action stopped for the stagger")]
[Serializable]
public class TR_Staggered : AITrigger{
	public override EntityEventType GetEventType(){return EntityEventType.STAGGER;}

	public override bool Evaluate(AbstractAI ai, in EntityEvent e){
		return true;
	}
}
