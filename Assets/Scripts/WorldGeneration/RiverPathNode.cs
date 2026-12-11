using Unity.Mathematics;

/*
A node of a river's path as the SimulateRiverPathsJob walks it, before its shape is known (see ShapeRiversJob).
Lakes split a path into reaches: the last node of a reach that flows into a lake has its lakeIn, and the first node of the reach leaving it has its lakeOut
*/
public struct RiverPathNode{
	public float2 pos;				// World X and Z
	public float ground;			// Height of the terrain column under the node (its top voxel is ground-1), without plateaus
	public float erosion;			// Erosion of the terrain there, for the width of the river
	public float distance;			// Blocks along the path from the source, across lakes too
	public int lakeIn;				// Index among the river's lakes of the lake this node's reach flows into, at its last node. -1 elsewhere
	public int lakeOut;				// Index among the river's lakes of the lake this node's reach leaves, at its first node. -1 elsewhere
}
