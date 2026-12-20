using System;

// Instant: remembers the entity of the event that fired the rule (a SeesEntity) as the brain's target (BrainState.target)
[AIDoc("Instant: remembers the entity that was seen as the brain's target")]
[Serializable]
public class AA_SetTarget : AIAction{
	public override ActionStatus OnStart(AbstractAI ai, in EntityEvent cause){
		if(!cause.IsOtherValid())
			return ActionStatus.FAIL;

		ai.brainState.SetTarget(cause.other, ai.GetHandler().currentTick);
		return ActionStatus.SUCCESS;
	}
}
