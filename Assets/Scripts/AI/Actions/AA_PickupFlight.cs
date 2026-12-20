using System;
using UnityEngine;

/*
Durative: flies to whoever picked this entity up (the vector of the PICKED_UP event) and despawns when it arrives
	seconds is the duration of the flight
*/
[AIDoc("Durative: flies to whoever picked this entity up and despawns when it arrives")]
[Serializable]
public class AA_PickupFlight : AIAction{
	[AIDoc("Duration of the flight")]
	public float seconds;

	[NonSerialized] private int ticks;

	public override void PostDeserialize(EntityDefinition definition){
		this.ticks = Math.Max(1, EntityDefinition.SecondsToTicks(this.seconds));
	}

	public override bool IsDurative(){return true;}

	public override ActionStatus OnStart(AbstractAI ai, in EntityEvent cause){
		ai.actionContext.duration = this.ticks;
		ai.actionContext.vector = cause.vector / this.ticks;
		ai.actionContext.tick = 0;
		return ActionStatus.RUNNING;
	}

	public override ActionStatus OnTick(AbstractAI ai){
		ai.position += ai.actionContext.vector;
		ai.actionContext.tick++;

		if(ai.actionContext.tick > ai.actionContext.duration){
			ai.Despawn();
			return ActionStatus.SUCCESS;
		}

		return ActionStatus.RUNNING;
	}
}
