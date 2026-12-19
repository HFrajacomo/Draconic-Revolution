using System;

// States only change through the goto of the rules
[AIDoc("States only change through the goto of rules")]
[Serializable]
public class TriggerSelector : StateSelector{
	public override int OnEvent(AbstractAI ai, HierarchicalStateMachineBrain brain, in EntityEvent e){return -1;}
}
