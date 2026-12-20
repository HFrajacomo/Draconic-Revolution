/*
Per-entity state of a death (see AbstractAI.TickDeath). Only used while brainState.dead
	untilTick: tick the current phase ends, in EntityHandler_Server.currentTick
	sinkFrom and sinkTo: feet height where it started sinking and where it ends, in blocks
	sinkStartTick: tick the SINK phase started
*/
public struct DeathState{
	public DeathPhase phase;
	public long untilTick;
	public long sinkStartTick;
	public float sinkFrom;
	public float sinkTo;
}
