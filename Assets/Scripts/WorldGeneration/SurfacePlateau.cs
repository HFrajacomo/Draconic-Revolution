using Unity.Collections;
using Unity.Mathematics;

// Plateau of a Surface biome (see BiomeProfile.plateau). Disabled for biomes without one
public struct PlateauData{
	public bool enabled;
	public float height;			// The ground never rises above it
	public float ease;				// Blocks below the height where the slope starts to flatten
}

/*
Flattens the peaks of the Surface biomes that have a plateau, like the mesas of the Badlands. Applied to the terrain height before anything else uses it:
the generation job, the predicted height maps and the ground of the outcrops all go through Apply, so they always agree.
	1. Ease: heights up to height-ease are kept, the next 2*ease blocks are squeezed into the last ease blocks, and anything higher is the flat height.
	   The slope is 1 where the easing starts and 0 where it ends, so the slopes curve into the flat top without kinks
	2. Blend: the eased height of the 4 nearest chunk centers is weighted bilinearly, so the plateau ramps into the biomes around it instead of ending in a wall.
	   It only depends on the position and the biomes of the chunks, so neighbor chunks always agree
*/
public static class SurfacePlateau{
	public static float Ease(float h, in PlateauData plateau){
		if(!plateau.enabled)
			return h;

		float start = plateau.height - plateau.ease;

		if(h <= start)
			return h;
		if(plateau.ease <= 0f || h >= start + 2f*plateau.ease)
			return plateau.height;

		float t = (h - start)/(2f*plateau.ease);

		return start + plateau.ease*(2f*t - t*t);
	}

	// Height of a column at worldX and worldZ, for a position inside the chunk (or on its +X and +Z borders) whose biomes around are n
	public static float Apply(float h, float worldX, float worldZ, int chunkX, int chunkZ, in BiomeNeighborhood n, NativeArray<PlateauData> plateaus){
		float fx = (worldX - (chunkX*Chunk.chunkWidth + Chunk.chunkWidth*0.5f))/Chunk.chunkWidth;
		float fz = (worldZ - (chunkZ*Chunk.chunkWidth + Chunk.chunkWidth*0.5f))/Chunk.chunkWidth;
		int ix = (int)math.floor(fx);
		int iz = (int)math.floor(fz);
		float tx = fx - ix;
		float tz = fz - iz;

		PlateauData a = plateaus[n.Get(ix, iz)];
		PlateauData b = plateaus[n.Get(ix+1, iz)];
		PlateauData c = plateaus[n.Get(ix, iz+1)];
		PlateauData d = plateaus[n.Get(ix+1, iz+1)];

		if(!a.enabled && !b.enabled && !c.enabled && !d.enabled)
			return h;

		return math.lerp(math.lerp(Ease(h, in a), Ease(h, in b), tx), math.lerp(Ease(h, in c), Ease(h, in d), tx), tz);
	}
}
