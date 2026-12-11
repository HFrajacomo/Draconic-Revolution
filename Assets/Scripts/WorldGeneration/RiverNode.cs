using Unity.Mathematics;

/*
A node of a finished river (see ShapeRiversJob). Consecutive nodes of a river make the segments of its channel: a column is in the channel when it is closer to
a segment than the half width there, and its water surface is the surface interpolated along the segment (see CarveRiversJob).
Surfaces are heights of the top water voxel. They are kept as floats, since the carving works in quarter blocks to space the steps out
*/
public struct RiverNode{
	public const byte TUNNEL = 1;	// The channel is a closed tunnel: rock stays above it
	public const byte REACH_END = 2;	// The last node of a reach that flows into a lake: no segment joins it to the next node, which is on the lake's rim
	public const byte FALL = 4;		// The segment to the next node is a waterfall: the water drops from this node's surface to the next one's (see CarveRiversJob)

	public float2 pos;
	public float surface;
	public float halfWidth;
	public float shoreWander;		// Most blocks each shore moves out from halfWidth (see CarveRiversJob.StampSegment). Tunnels keep their half width
	public float depth;				// Water in the middle of the channel. It gets shallower towards the sides
	public float bedPower;			// How flat the bed is across the channel: the water is depth*(1 - ratio^bedPower) deep at a share "ratio" of the half width from the middle
	public float bankSlope;			// Blocks the banks rise per block away from the water. Gorges get their wall slope
	public float bankCurve;			// Blocks the banks rise per squared block away from the water, so they start gentle and get steeper. Fades out in deep gorges
	public float bankHeightMin;		// [min, max] blocks the banks stand over the water at the shore, picked per column by noise (see CarveRiversJob)
	public float bankHeightMax;
	public float levelShore;		// Share of the shore that stands at bankHeightMin (see CarveRiversJob.Lip)
	public float fillSlope;			// Blocks the ground filled behind the banks drops per block away from them (see CarveRiversJob.BuildBanks). 0 fills nothing
	public float valleyWidth;		// Farthest from the water the banks cut into the terrain
	public float headroom;			// TUNNEL: air above the water in the middle of the channel
	public float chamberRadius;		// Source of a SPRING river: radius of its flooded chamber. 0 elsewhere
	public int type;
	public byte flags;

	// Farthest a column of the channel can be from the node, horizontally
	public float ChannelReach(){
		return math.max(this.halfWidth + this.shoreWander, this.chamberRadius) + 1f;
	}
}
