/*
Per-entity state of an AIBrain
	state is the index of the current (leaf) state in the brain's definition
	ruleCooldowns is only allocated if a rule of the definition has a cooldown, and keeps the tick each rule can fire again
*/
public struct BrainState{
	public int state;
	public long stateEnterTick;
	public bool actionRunning;
	public long[] ruleCooldowns;
}
