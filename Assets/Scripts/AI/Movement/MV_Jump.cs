using System;
using UnityEngine;

/*
Jumps up ledges (type "Jump")
	height is the tallest ledge it climbs, in whole blocks
	jumpSpeed is the upward speed of the jump in blocks per second. 0 calculates the speed that clears height (plus a margin) with the body's gravity
	Pathfinder: steps up to height blocks onto the 4 straight neighbours, if there is headroom above the start and the landing
	Body: jumps when the next waypoint is higher, or when a wall no taller than height is in its way and there is room on top of it
	Voxels that change gravity (leaves) change the jump speed with it (GetJumpSpeedPerTick), so a jump always clears the same height
*/
[AIDoc("Jumps up ledges when the path climbs or a low wall is in the way")]
[Serializable]
public class MV_Jump : MovementCapability{
	[AIDoc("Tallest ledge it climbs, in blocks")]
	public int height;
	[AIDoc("Upward speed of the jump in blocks/s. 0 calculates the speed that clears the height")]
	public float jumpSpeed;

	// Extra height cleared above the ledge, so the body's bottom gets over its edge before it starts falling
	private static readonly float CLEARANCE = 0.3f;

	[NonSerialized] private float jumpSpeedPerTick;
	[NonSerialized] private float baseGravityPerTick;


	public override void PostDeserialize(EntityDefinition definition){
		if(this.height <= 0)
			throw new DeserializationErrorException($"[MV_Jump] Entity {definition.name}: height must be at least 1");
	}

	// Runs after the body's PostDeserialize, which gives the gravity in blocks per tick²
	public void SetGravity(float gravityPerTick){
		this.baseGravityPerTick = gravityPerTick;

		if(this.jumpSpeed > 0f)
			this.jumpSpeedPerTick = this.jumpSpeed / TimeOfDay.tickRate;
		else
			this.jumpSpeedPerTick = Mathf.Sqrt(2f * gravityPerTick * (this.height + CLEARANCE));
	}

	// Upward speed of a jump under a gravity (blocks per tick²): the height reached stays the one of the body's own gravity
	public float GetJumpSpeedPerTick(float gravityPerTick){
		if(gravityPerTick == this.baseGravityPerTick || this.baseGravityPerTick <= 0f)
			return this.jumpSpeedPerTick;

		return this.jumpSpeedPerTick * Mathf.Sqrt(gravityPerTick / this.baseGravityPerTick);
	}
}
