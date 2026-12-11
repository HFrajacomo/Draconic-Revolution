using Unity.Mathematics;

/*
A finished river: the second stage of the rivers (see WorldGenerator.GetShapedRiver). Its nodes are shaped, joined to the river it flows into, and its head may
have been left out, so the walked node rawHead is its node 0. A river with no nodes left can still keep its lakes.
Kept per river, since the rivers of a cell can flow into rivers of other cells, and the rivers of those cells into rivers of this one
*/
public class ShapedRiver{
	public int4 key;					// Type, cell x, cell z and index of the river in its cell
	public int4 joinKey;				// River it flows into, and its lake at joinPit when joinsLake, or w = -1 (see RiverPlan)
	public bool joinsLake;
	public int2 joinPit;
	public RiverNode[] nodes;
	public int rawHead;					// Nodes of the walked path left out at the head
	public RiverLake[] lakes;			// Their dataOffset is into lakePivots and lakeMask
	public ushort[] lakePivots;
	public byte[] lakeMask;
	public float2 boundsMin;			// Box around the channel, in world X and Z
	public float2 boundsMax;
}
