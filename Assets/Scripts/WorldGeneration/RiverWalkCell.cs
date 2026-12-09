using System.Collections.Generic;
using Unity.Mathematics;

/*
Rivers of a river type that start in one cell of its grid, walked but not shaped yet: the first stage of the rivers (see WorldGenerator.WalkRiverCells).
They only depend on the world seed and the cell. Rivers are kept by the index of their source in the cell, even when their walk left nothing, so the index
names a river (with the type and the cell) in every later stage. The shaped rivers are made from them once every river they flow into is known (see ShapedRiver)
*/
public class RiverWalkCell{
	public int3 key;						// Type, cell x and cell z
	public RiverSite[] sites;
	public RiverPathNode[][] paths;			// Walked path of every river, before mustReachSea
	public bool[] reachedSea;				// Whether every path reached the sea
	public RiverLake[][] lakes;				// Lakes of every river. Their dataOffset is into the river's own lakePivots and lakeMask
	public ushort[][] lakePivots;
	public byte[][] lakeMask;
	public float2[] boundsMin;				// Box around the path and lakes of every river, with the type's joinDistance around it
	public float2[] boundsMax;
	public Dictionary<int2, List<int>>[] segments;	// Segments of every path (node j to j+1, within a reach), by the squares of WorldGenerator.RIVER_JOIN_BUCKET they come within joinDistance of

	public static RiverWalkCell Empty(int3 key){
		return new RiverWalkCell{
			key = key,
			sites = new RiverSite[0],
			paths = new RiverPathNode[0][],
			reachedSea = new bool[0],
			lakes = new RiverLake[0][],
			lakePivots = new ushort[0][],
			lakeMask = new byte[0][],
			boundsMin = new float2[0],
			boundsMax = new float2[0],
			segments = new Dictionary<int2, List<int>>[0]
		};
	}

	/*
	Rank of a river, which decides which river joins which (see WorldGenerator.PlanRiver): the length of its walked path, so longer rivers are the main ones.
	Rivers that are only lakes rank above all, since they join nothing and anything can flow into them
	*/
	public float Rank(int river){
		RiverPathNode[] path = this.paths[river];

		if(path.Length < 2)
			return float.MaxValue;

		return path[path.Length-1].distance;
	}
}
