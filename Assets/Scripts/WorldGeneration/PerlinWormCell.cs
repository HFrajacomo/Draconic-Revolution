using Unity.Mathematics;

/*
Worms of a PerlinWormCave type that start in one cell of its grid, with their paths already drawn (see WorldGenerator.BuildPerlinWormCells).
Kept in a cache, so the chunks around a cell don't draw its worms again. Each worm has a bounding box, so chunks skip the worms that don't reach them
*/
public class PerlinWormCell{
	public static readonly PerlinWormCell EMPTY = new PerlinWormCell(new PerlinWormSegment[0], new int2[0], new float3[0], new float3[0]);

	public PerlinWormSegment[] segments;
	public int2[] worms;			// First segment and segment count of every worm
	public float3[] boundsMin;		// Box around every dug voxel of every worm, in world X and Z and global height
	public float3[] boundsMax;

	public PerlinWormCell(PerlinWormSegment[] segments, int2[] worms, float3[] boundsMin, float3[] boundsMax){
		this.segments = segments;
		this.worms = worms;
		this.boundsMin = boundsMin;
		this.boundsMax = boundsMax;
	}
}
