using System.Collections.Generic;
using Unity.Mathematics;

/*
A walked river on its way to being shaped (see WorldGenerator.PlanRiver): its path, cut where it joins a river that outranks it, or where mustReachSea ends it,
and the lakes it keeps. Their dataOffset is into lakePivots and lakeMask, which are shared with the walked cell and never changed
*/
public class RiverPlan{
	public int4 key;		// Type, cell x, cell z and index of the river in its cell
	public RiverSite site;
	public RiverPathNode[] nodes;			// A copy of the walked path. Only the first "count" are used
	public int count;
	public List<RiverLake> lakes;
	public ushort[] lakePivots;
	public byte[] lakeMask;
	public int joinLevel;					// Surface of the river or lake it flows into at its last node, or ShapeRiversJob.NO_JOIN
	public int4 joinKey;					// Key of the river it flows into, or w = -1 when it joins none
	public bool joinsLake;					// Whether it flows into one of that river's lakes, the one at joinPit
	public int2 joinPit;
}
