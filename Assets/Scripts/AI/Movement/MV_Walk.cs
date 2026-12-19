using System;

/*
Walks on flat ground (type "Walk")
	The walking speed comes from the entity's sheet: its Speed attribute, with the player formula (CreatureSheet.GetMoveSpeed)
	runMultiplier: running speed = walking speed × runMultiplier. Actions pick one of them (WALK or RUN)
	turnSpeedDegrees is how fast it turns, in degrees per second
	Pathfinder: moves to the 8 neighbours on the same level. A diagonal move needs both cells beside it to be open, so it never cuts corners
*/
[AIDoc("Walks on flat ground, never cutting corners. Walking speed comes from the stats' speed")]
[Serializable]
public class MV_Walk : MovementCapability{
	[AIDoc("Running speed = walking speed x this")]
	public float runMultiplier;
	[AIDoc("How fast it turns, in degrees/s")]
	public float turnSpeedDegrees;

	[NonSerialized] public float turnPerTick;


	public override void PostDeserialize(EntityDefinition definition){
		if(this.runMultiplier < 0f)
			throw new DeserializationErrorException($"[MV_Walk] Entity {definition.name}: runMultiplier can't be negative");

		if(this.runMultiplier == 0f)
			this.runMultiplier = 1f;
		if(this.turnSpeedDegrees <= 0f)
			this.turnSpeedDegrees = 360f;

		this.turnPerTick = this.turnSpeedDegrees / TimeOfDay.tickRate;
	}

	// Blocks per tick the entity moves at. Read every step, so changes to its Speed (effects) apply right away
	public float GetSpeedPerTick(AbstractAI ai, bool run){
		CreatureSheet sheet = ai.GetSheet();
		float speed = sheet == null ? SecondaryAttributeCalculator.CalculateMoveSpeed(0) : sheet.GetMoveSpeed();

		if(run)
			speed *= this.runMultiplier;

		return speed / TimeOfDay.tickRate;
	}
}
