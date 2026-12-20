using UnityEngine;

/*
Per-entity state of an EntityBody. Bodies are shared by every entity of a definition, so they keep nothing themselves
	velocity and gravity are in blocks per tick
	coord is the voxel the body was last checked in, lastCoord the one before it
	refresh forces a terrain check in the next step (block changes, voxels pushed into the body)

	Walking bodies (WalkerBody) are steered by actions through an intent:
		hasIntent: walk towards intentTarget (feet position), running if intentRun
		hasFacing: turn towards facingTarget while not walking (actions that hold in place)
	and report back to them:
		blocked: had an intent but barely moved for a while (WalkerBody.BLOCKED_SECONDS)
		moving: moved sideways in the last step. jumping: left the ground through a jump and didn't land yet
	Walking momentum (WalkerBody), like the player's: walkMomentum is the share of the top speed (0 to 1) it moves at, along walkDirection
	(sideways, unit length or zero). groundCode is the voxel it last stood on, kept while airborne (ice inertia lasts until landing)
	and cleared in liquids
	knockback: sideways speed pushed into the body by hits (blocks per tick, EntityBody.AddImpulse). It slows down by itself
*/
public struct BodyState{
	public Vector3 velocity;
	public Vector3 gravity;
	public bool resting;
	public bool inLiquidColumn;
	public bool refresh;
	public bool hasCoord;
	public CastCoord coord;
	public CastCoord lastCoord;

	// Intent set by actions
	public bool hasIntent;
	public Vector3 intentTarget;
	public bool intentRun;
	public bool hasFacing;
	public Vector3 facingTarget;

	// Feedback of the body
	public bool blocked;
	public bool moving;
	public bool jumping;
	public long progressTick;
	public Vector3 progressPosition;

	// Walking momentum and voxel effects
	public float walkMomentum;
	public Vector3 walkDirection;
	public ushort groundCode;

	// Hits
	public Vector3 knockback;


	// Walks towards a point (feet position)
	public void SetIntent(Vector3 target, bool run){
		this.hasIntent = true;
		this.intentTarget = target;
		this.intentRun = run;
		this.hasFacing = false;
	}

	// Stops walking and turns towards a point
	public void SetFacing(Vector3 target){
		this.hasIntent = false;
		this.hasFacing = true;
		this.facingTarget = target;
		this.blocked = false;
	}

	public void ClearIntent(){
		this.hasIntent = false;
		this.hasFacing = false;
		this.blocked = false;
	}
}
