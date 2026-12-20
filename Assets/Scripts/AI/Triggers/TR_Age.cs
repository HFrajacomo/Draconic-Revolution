using System;

/*
Fires once when the entity reaches an age, and again whenever its age is reset and reaches it again
	It's a timer of the EntityTimerQueue, so nothing is checked per tick
*/
[AIDoc("Fires once when the entity reaches an age")]
[Serializable]
public class TR_Age : AITrigger{
	[AIDoc("Age it fires at")]
	public float seconds;

	[NonSerialized] private int timerIndex;

	public override void PostDeserialize(EntityDefinition definition){
		this.timerIndex = definition.RegisterAgeTimer(this.seconds);
	}

	public override EntityEventType GetEventType(){return EntityEventType.TIMER;}

	public override bool Evaluate(AbstractAI ai, in EntityEvent e){
		return e.meta == this.timerIndex;
	}
}
