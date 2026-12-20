using System;

// Removes the entity from the world and from every client
[AIDoc("Instant: removes the entity from the world")]
[Serializable]
public class AA_Despawn : AIAction{
	public override ActionStatus OnStart(AbstractAI ai, in EntityEvent cause){
		ai.Despawn();
		return ActionStatus.SUCCESS;
	}
}
