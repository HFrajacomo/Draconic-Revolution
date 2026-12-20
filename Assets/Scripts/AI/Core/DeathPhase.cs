/*
Steps of a killable MOB's death (see AbstractAI.TickDeath and DeathState)
	FALL: its death animation plays (clients). The body still moves: knockback of the killing blow, gravity
	LIE: it lies in its fallen pose. The body still moves until it rests
	SINK: it slides down into the ground, then it's removed
*/
public enum DeathPhase : byte {
	FALL,
	LIE,
	SINK
}
