using System;

// Instant: forgets the brain's target
[AIDoc("Instant: forgets the brain's target")]
[Serializable]
public class AA_ClearTarget : AIAction{
	public override ActionStatus OnStart(AbstractAI ai, in EntityEvent cause){
		ai.brainState.ClearTarget();
		return ActionStatus.SUCCESS;
	}
}
