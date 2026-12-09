using Unity.Mathematics;

/*
A lake of a river type (see the Lakes part of the Rivers section of World_Generation.md). Blittable.

The SimulateRiverPathsJob fills a basin of terrain pivots (the 4 block grid the terrain interpolates) from its lowest pivot until the water would spill over its rim.
The pivots it filled below the spill height are the lake's pivots. They're kept as a mask over a box of pivots with a ring of one more pivot around them, together
with the height of every pivot of the box, so any chunk predicts the exact height of the columns around the lake (see CarveRiversJob.StampLake).
Every pivot next to the lake's pivots is at least the spill height, 2 over the water, which is what holds the water.
The same struct is first a candidate the main thread decides with the biome of the lowest pivot (see WorldGenerator.DecideRiverLake), then a finished lake
*/
public struct RiverLake{
	public int level;				// Height of the top water voxel: 2 under the spill, or lower where the river leaving it starts lower (see ShapeRiversJob)
	public int spill;				// Height of the lowest pivot of the rim
	public int2 pit;				// Lowest pivot, in pivot coordinates (world / 4)
	public int pitHeight;
	public int2 boxMin;				// First pivot of the box, ring included, in pivot coordinates
	public int2 boxSize;			// Pivots of the box along x and z
	public int dataOffset;			// First entry of the box in the pivot buffers (heights and mask), indexed x*boxSize.y + z
	public int area;				// Blocks of water, counted as 16 per pivot of the lake
	public float erosion;			// Erosion at the lowest pivot
	public int inletNode;			// Node of the river that ends in the lake, in its water. -1 if no river flows in
	public int outletNode;			// First node of the river leaving the lake, on its rim. -1 for a lake without outlet
	public int type;				// Index in WorldGenerationLoader.rivers
	public byte biome;				// Biome of the lowest pivot, which decides the lake and its shores (set on the main thread)
	public float bankHeightMin;		// Shores, like the river banks, from the biome of the lowest pivot (set on the main thread)
	public float bankHeightMax;
	public float levelShore;
	public float fillSlope;
	public float bankSlope;
	public float bankCurve;
	public float valleyWidth;

	// Blocks of water over the lowest pivot
	public int Depth(){
		return this.level - this.pitHeight + 1;
	}

	// Box of the lake's pivots and ring, in world X and Z
	public float2 WorldMin(){
		return (float2)(this.boxMin*4);
	}

	public float2 WorldMax(){
		return (float2)((this.boxMin + this.boxSize - 1)*4);
	}
}
