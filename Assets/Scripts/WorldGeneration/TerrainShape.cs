using Unity.Collections;
using Unity.Mathematics;

// Terrain values of a block column. Biome selection reads the same values the terrain is built from, so biomes always match the terrain
public struct TerrainSample{
	public float baseValue;			// [-1, 1]: ocean -> coast -> inland
	public float erosion;			// [-1, 1]: flat -> rugged
	public float peaksValleys;		// [-1, 1]: valleys -> peaks, folded into long bands
	public float ridge;				// [0, 1]: 1 on the crests of ridged mountains
	public float height;			// Surface height, Hell floor or Core top
	public float secondary;			// Hell ceiling or Core bottom
	public float2 warped;			// Position after the base warp, used to bend the climate with the terrain
}

/*
Builds the terrain heights of the Surface, Hell and Core layers from their generation profiles (see WorldGenerationLoader).
	1. Domain warp: a large, slow warp bends continents, erosion and climate, and a small, faster one bends ridges and valleys
	2. Fbm base and erosion pick the base height and how rugged the land is
	3. Peaks and Valleys folds a smooth field into long bands, and ridged noise draws sharp crests on the peak bands
	4. Nested splines combine them: the hills and valleys spline is chosen by erosion, and mountains only grow inland on rugged land
Only depends on world coordinates, the seed and the profiles, so neighbor chunks always agree no matter their generation order
*/
public static class TerrainShape{
	// Decorrelate samples taken from the same permutation table
	private static readonly float2 OFFSET_BASE_WARP = new float2(13.71f, 57.19f);
	private static readonly float2 OFFSET_LOCAL_WARP = new float2(91.37f, 7.53f);
	private static readonly float2 OFFSET_RIDGE = new float2(43.11f, 129.7f);
	private static readonly float2 OFFSET_WIDE_RIDGE = new float2(97.53f, 11.29f);
	private static readonly float2 OFFSET_DETAIL = new float2(201.3f, 77.77f);
	private static readonly float2 OFFSET_HELL_WARP = new float2(151.9f, 233.1f);
	private static readonly float2 OFFSET_HELL_LOCAL_WARP = new float2(61.83f, 181.4f);
	private static readonly float2 OFFSET_HELL_CEILING = new float2(117.3f, 29.41f);
	private static readonly float2 OFFSET_HELL_DETAIL = new float2(83.17f, 163.9f);
	private static readonly float2 OFFSET_CORE_WARP = new float2(211.7f, 97.31f);
	private static readonly float2 OFFSET_CORE_LOCAL_WARP = new float2(33.33f, 251.9f);
	private static readonly float2 OFFSET_CORE_RIDGE = new float2(173.1f, 141.4f);


	public static TerrainSample SampleSurface(float x, float z, in SurfaceTerrainData t, NativeArray<float> splines, NativeArray<byte> baseNoise, NativeArray<byte> erosionNoise, NativeArray<byte> peakNoise, NativeArray<byte> warpNoise){
		TerrainSample sample = new TerrainSample();

		float2 q = TerrainNoise.Warp(x, z, warpNoise, in t.baseWarp, OFFSET_BASE_WARP);
		float2 r = TerrainNoise.Warp(q.x, q.y, warpNoise, in t.localWarp, OFFSET_LOCAL_WARP);

		sample.warped = q;
		sample.baseValue = TerrainNoise.Field(q.x, q.y, baseNoise, in t.baseNoise);
		sample.erosion = TerrainNoise.Field(q.x, q.y, erosionNoise, in t.erosion);
		sample.peaksValleys = TerrainNoise.PeaksValleys(TerrainNoise.Field(r.x, r.y, peakNoise, in t.weirdness), TerrainSpline.Evaluate(splines, in t.peaksValleysSharpness, sample.erosion));
		sample.ridge = MountainRidge(r, TerrainSpline.Evaluate(splines, in t.mountainSharpness, sample.erosion), peakNoise, in t);

		float inland = math.smoothstep(t.inlandStart, t.inlandEnd, sample.baseValue);
		float mountainInland = math.smoothstep(t.mountainInlandStart, t.mountainInlandEnd, sample.baseValue);
		float mountainBand = math.smoothstep(t.mountainBandStart, t.mountainBandEnd, sample.peaksValleys);

		float hills = TerrainSpline.EvaluateNested(splines, in t.peaksValleys, sample.peaksValleys, sample.erosion) * inland;
		float mountains = TerrainSpline.Evaluate(splines, in t.mountainAmplitude, sample.erosion) * mountainInland * mountainBand * Crest(sample.ridge, t.ridgeFloor);
		float detail = math.lerp(t.detailAmplitudeMin, t.detailAmplitudeMax, (sample.erosion+1f)*0.5f)
			* TerrainNoise.Fbm(r.x*t.detail.step + OFFSET_DETAIL.x, r.y*t.detail.step + OFFSET_DETAIL.y, erosionNoise, t.detail.octaves);

		sample.height = SoftCap(TerrainSpline.Evaluate(splines, in t.baseHeight, sample.baseValue) + hills + mountains + detail, t.softCap, t.maxHeight);

		return sample;
	}

	// Only the Base value of SampleSurface
	public static float SampleSurfaceBase(float x, float z, in SurfaceTerrainData t, NativeArray<byte> baseNoise, NativeArray<byte> warpNoise){
		float2 q = TerrainNoise.Warp(x, z, warpNoise, in t.baseWarp, OFFSET_BASE_WARP);

		return TerrainNoise.Field(q.x, q.y, baseNoise, in t.baseNoise);
	}

	// Hell's relief comes from warped ridged noise on its floor, and ridges hang from its ceiling
	public static TerrainSample SampleHell(float x, float z, in HellTerrainData t, NativeArray<float> splines, NativeArray<byte> baseNoise, NativeArray<byte> erosionNoise, NativeArray<byte> peakNoise, NativeArray<byte> temperatureNoise, NativeArray<byte> warpNoise){
		TerrainSample sample = new TerrainSample();

		float2 q = TerrainNoise.Warp(x, z, warpNoise, in t.warp, OFFSET_HELL_WARP);
		float2 r = TerrainNoise.Warp(q.x, q.y, warpNoise, in t.localWarp, OFFSET_HELL_LOCAL_WARP);

		sample.warped = q;
		sample.baseValue = TerrainNoise.Field(q.x, q.y, baseNoise, in t.baseNoise);
		sample.erosion = TerrainNoise.Field(q.x, q.y, erosionNoise, in t.erosion);
		sample.ridge = TerrainNoise.Ridged(r.x*t.ridge.step, r.y*t.ridge.step, peakNoise, t.ridge.octaves);
		sample.peaksValleys = sample.ridge*2f - 1f;

		float ceilingRidge = TerrainNoise.Ridged(r.x*t.ceilingRidge.step + OFFSET_HELL_CEILING.x, r.y*t.ceilingRidge.step + OFFSET_HELL_CEILING.y, peakNoise, t.ceilingRidge.octaves);
		float ceilingShape = TerrainNoise.Spread(TerrainNoise.Fbm(r.x*t.ceilingShape.step + OFFSET_HELL_CEILING.y, r.y*t.ceilingShape.step + OFFSET_HELL_CEILING.x, baseNoise, t.ceilingShape.octaves), t.ceilingShape.spread);
		float groundSpikiness = Spikiness(r, in t.groundSpikiness, temperatureNoise);
		float ceilingSpikiness = Spikiness(r, in t.ceilingSpikiness, temperatureNoise);

		float erosionMultiplier = TerrainSpline.Evaluate(splines, in t.erosionMultiplier, sample.erosion);
		float floor = TerrainSpline.Evaluate(splines, in t.floor, sample.baseValue);

		// Ridges rise above the floor and the ground between them sinks a little, with fine jagged noise on top. Floors of height 0 (Deep Cliffs) get no relief, so they stay open
		float jag = t.detailAmplitude * TerrainNoise.Fbm(r.x*t.detail.step + OFFSET_HELL_DETAIL.x, r.y*t.detail.step + OFFSET_HELL_DETAIL.y, erosionNoise, t.detail.octaves);
		float relief = (TerrainSpline.Evaluate(splines, in t.relief, sample.erosion) * (Crest(sample.ridge, t.ridgeFloor)*(1f + t.valleySink) - t.valleySink) + jag) * groundSpikiness * math.saturate(floor/t.reliefFade);
		float hang = TerrainSpline.Evaluate(splines, in t.ceilingHang, sample.erosion) * ceilingSpikiness * Crest(ceilingRidge, t.ridgeFloor) - t.ceilingLift;

		sample.height = math.ceil(math.clamp((floor + relief) * erosionMultiplier, 0f, Chunk.chunkDepth));
		if(sample.height <= t.bedrockFloorHeight)
			sample.height = 0f;

		float ceilingDrop = (hang + t.ceilingBoost + TerrainSpline.Evaluate(splines, in t.floor, ceilingShape)/t.ceilingDivisor) * erosionMultiplier;
		if(ceilingDrop <= 0f)
			ceilingDrop = 1f;

		sample.secondary = math.ceil(Chunk.chunkDepth - t.ceilingMargin - ceilingDrop);

		return sample;
	}

	// Core has warped shapes, erosion pits and ridges hanging from its bottom
	public static TerrainSample SampleCore(float x, float z, in CoreTerrainData t, NativeArray<float> splines, NativeArray<byte> baseNoise, NativeArray<byte> erosionNoise, NativeArray<byte> peakNoise, NativeArray<byte> warpNoise){
		TerrainSample sample = new TerrainSample();

		float2 q = TerrainNoise.Warp(x, z, warpNoise, in t.warp, OFFSET_CORE_WARP);
		float2 r = TerrainNoise.Warp(q.x, q.y, warpNoise, in t.localWarp, OFFSET_CORE_LOCAL_WARP);

		sample.warped = q;
		sample.baseValue = TerrainNoise.Field(q.x, q.y, baseNoise, in t.baseNoise);
		sample.erosion = TerrainNoise.Field(q.x, q.y, erosionNoise, in t.erosion);
		sample.ridge = TerrainNoise.Ridged(r.x*t.ridge.step + OFFSET_CORE_RIDGE.x, r.y*t.ridge.step + OFFSET_CORE_RIDGE.y, peakNoise, t.ridge.octaves);
		sample.peaksValleys = sample.ridge*2f - 1f;

		float bottomShape = TerrainNoise.Field(r.x, r.y, peakNoise, in t.bottomShape);
		float detail = t.detailAmplitude * TerrainNoise.Fbm(r.x*t.detail.step + OFFSET_CORE_RIDGE.y, r.y*t.detail.step + OFFSET_CORE_RIDGE.x, baseNoise, t.detail.octaves);
		float erosionMultiplier = TerrainSpline.Evaluate(splines, in t.erosionMultiplier, sample.erosion);

		sample.height = math.ceil(TerrainSpline.Evaluate(splines, in t.top, sample.baseValue) * erosionMultiplier + detail);
		sample.secondary = math.ceil(math.max(t.minBottom, TerrainSpline.Evaluate(splines, in t.bottom, bottomShape) - TerrainSpline.Evaluate(splines, in t.hang, sample.erosion) * Crest(sample.ridge, t.ridgeFloor)));

		return sample;
	}

	// Blends wide mountains (gentle slopes) into narrow ones (steep slopes) by sharpness. Each ridge field is only sampled when it is used
	private static float MountainRidge(float2 r, float sharpness, NativeArray<byte> peakNoise, in SurfaceTerrainData t){
		float wide = 0f;
		float narrow = 0f;

		if(sharpness < 1f)
			wide = TerrainNoise.Ridged(r.x*t.wideRidge.step + OFFSET_WIDE_RIDGE.x, r.y*t.wideRidge.step + OFFSET_WIDE_RIDGE.y, peakNoise, t.wideRidge.octaves);
		if(sharpness > 0f)
			narrow = TerrainNoise.Ridged(r.x*t.ridge.step + OFFSET_RIDGE.x, r.y*t.ridge.step + OFFSET_RIDGE.y, peakNoise, t.ridge.octaves);

		return math.lerp(wide, narrow, math.saturate(sharpness));
	}

	// Remaps a Perlin noise of [-1, 1] to [min, 1]
	private static float Spikiness(float2 r, in SpikinessData s, NativeArray<byte> noise){
		return math.lerp(s.min, 1f, (TerrainNoise.Perlin2D(r.x*s.stepX, r.y*s.stepZ, noise)+1f)*0.5f);
	}

	// Turns ridged noise into a mountain profile: 0 on the valley floors, sharp at the crests
	private static float Crest(float ridge, float ridgeFloor){
		float c = math.saturate((ridge - ridgeFloor)/(1f - ridgeFloor));
		return c*c;
	}

	// Smoothly compresses heights above the soft cap towards the max height
	private static float SoftCap(float height, float softCap, float maxHeight){
		if(height > softCap){
			float range = maxHeight - softCap;
			height = softCap + range*math.tanh((height - softCap)/range);
		}

		return math.clamp(height, 1f, maxHeight);
	}
}
