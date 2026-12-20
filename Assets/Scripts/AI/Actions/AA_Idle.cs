using System;

// Does nothing until a rule changes the state. The entity can sleep meanwhile
[AIDoc("Durative: does nothing until a rule changes the state")]
[Serializable]
public class AA_Idle : AIAction{
	public override ActionStatus OnStart(AbstractAI ai, in EntityEvent cause){return ActionStatus.RUNNING;}

	public override ActionStatus OnTick(AbstractAI ai){return ActionStatus.RUNNING;}

	public override bool IsDurative(){return true;}

	public override bool KeepsAwake(){return false;}
}
