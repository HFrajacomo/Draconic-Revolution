using UnityEngine;

/*
Per-entity state of an EntityBody. Bodies are shared by every entity of a definition, so they keep nothing themselves
	velocity and gravity are in blocks per tick
	coord is the voxel the body was last checked in, lastCoord the one before it
	refresh forces a terrain check in the next step (block changes, voxels pushed into the body)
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
}
