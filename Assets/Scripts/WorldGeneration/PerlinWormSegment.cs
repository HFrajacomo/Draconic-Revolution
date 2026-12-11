using Unity.Mathematics;

/*
A piece of a PerlinWormCave: an ellipsoid around a point of a worm's path, or a room. Every voxel whose center is inside it is dug (see CarvePerlinWormCavesJob).
Its height is radius*yScale above the center, and radius*yScale*floor below it, so a floor below 1 flattens the bottom of the tunnel
*/
public struct PerlinWormSegment{
	public float3 center;		// World X and Z, and the global height (layer*Chunk.chunkDepth + height in the layer)
	public float radius;
	public float yScale;
	public float floor;
	public int type;			// Index in WorldGenerationLoader.perlinWormCaves

	// Farthest a dug voxel can be from the center, horizontally and vertically, counting the roughness of the walls
	public float2 Extent(float roughness){
		float reach = this.radius*(1f + roughness);

		return new float2(reach, reach*this.yScale);
	}
}
