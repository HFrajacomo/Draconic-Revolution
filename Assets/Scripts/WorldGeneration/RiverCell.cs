using Unity.Mathematics;

/*
Rivers of a river type that start in one cell of its grid, put together from their shaped rivers (see WorldGenerator.JoinRiverCells).
Kept in a cache, so the chunks around a cell don't walk its rivers again. Each river has a box around its channel, so chunks skip the rivers that don't reach them.
The lakes of the cell's rivers, and its standalone lakes, are kept apart from the rivers, with their pivot heights and masks (see RiverLake)
*/
public class RiverCell{
	public static readonly RiverCell EMPTY = new RiverCell(new RiverNode[0], new int2[0], new float2[0], new float2[0], new int4[0], new int4[0], new bool[0], new int2[0], new RiverLake[0], new ushort[0], new byte[0]);

	public RiverNode[] nodes;
	public int2[] rivers;			// First node and node count of every river
	public float2[] boundsMin;		// Box around the channel of every river, in world X and Z
	public float2[] boundsMax;
	public int4[] keys;				// Key of every river, and of the river it flows into (w = -1 for none), or of its lake at joinPits when joinsLake
	public int4[] joinKeys;
	public bool[] joinsLake;
	public int2[] joinPits;
	public RiverLake[] lakes;		// Their dataOffset is into lakePivots and lakeMask
	public ushort[] lakePivots;		// Height of every pivot of every lake's box
	public byte[] lakeMask;			// 1 for the pivots of every lake's box that are under its water

	public RiverCell(RiverNode[] nodes, int2[] rivers, float2[] boundsMin, float2[] boundsMax, int4[] keys, int4[] joinKeys, bool[] joinsLake, int2[] joinPits, RiverLake[] lakes, ushort[] lakePivots, byte[] lakeMask){
		this.nodes = nodes;
		this.rivers = rivers;
		this.boundsMin = boundsMin;
		this.boundsMax = boundsMax;
		this.keys = keys;
		this.joinKeys = joinKeys;
		this.joinsLake = joinsLake;
		this.joinPits = joinPits;
		this.lakes = lakes;
		this.lakePivots = lakePivots;
		this.lakeMask = lakeMask;
	}
}
