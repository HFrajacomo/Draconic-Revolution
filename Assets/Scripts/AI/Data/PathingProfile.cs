using System;

/*
How an entity finds paths through the voxels (the "pathing" of an EntityDefinition)
	Read and kept now, used by the pathfinder of Phase 2 (Burst A* over a snapshot of the terrain around the entity)
	agentWidth and agentHeight are in voxels. maxStepUp is the highest ledge it walks up, maxDrop the highest fall it accepts
	maxJumpGap is the widest gap it jumps over. avoidBlocks are block names it never walks into
	searchRadiusHorizontal and searchRadiusVertical bound the snapshot. maxSearchNodes caps the work of one search
	repathSeconds is the least time between two searches of the same entity
*/
[Serializable]
public class PathingProfile{
	public int agentWidth;
	public int agentHeight;
	public int maxStepUp;
	public int maxDrop;
	public int maxJumpGap;
	public bool canSwim;
	public bool canClimb;
	public string[] avoidBlocks;
	public int searchRadiusHorizontal;
	public int searchRadiusVertical;
	public int maxSearchNodes;
	public float repathSeconds;
}
