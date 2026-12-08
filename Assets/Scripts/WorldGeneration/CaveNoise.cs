using Unity.Collections;
using Unity.Mathematics;

/*
Noise of the NoiseCaves (see GenerateNoiseCavesJob).
	- Fbm3D rotates and shifts every octave around the Y axis, so octaves never share grid axes and chambers don't line up
	- Every channel samples the cave or cave mask table at its own offset, so channels that share a table aren't correlated
Everything is static and allocation free, so it can run in Burst jobs
*/
public static class CaveNoise{
	// Octave transform: rotation around Y by a 3-4-5 triangle angle (~36.87 degrees), doubled frequency and a shift
	private static readonly float OCTAVE_COS = 0.8f;
	private static readonly float OCTAVE_SIN = 0.6f;
	private static readonly float LACUNARITY = 2f;
	private static readonly float GAIN = 0.5f;
	private static readonly float3 OCTAVE_SHIFT = new float3(17.13f, 23.17f, 31.71f);

	// Offsets of the channels in noise space. Spaghetti carvers add their index times SPAGHETTI_STRIDE, so each one digs its own tubes
	private static readonly float3 SPAGHETTI_A_OFFSET = new float3(113.17f, 57.71f, 89.27f);
	private static readonly float3 SPAGHETTI_B_OFFSET = new float3(71.93f, 131.37f, 41.53f);
	private static readonly float3 SPAGHETTI_WIDTH_OFFSET = new float3(191.71f, 13.39f, 157.83f);
	private static readonly float3 SPAGHETTI_STRIDE = new float3(37.73f, 23.91f, 31.13f);

	// Gain that spreads the bell shaped Perlin values of the region and width channels back to a roughly uniform 0 to 1
	private static readonly float UNIFORM_GAIN = 3f;


	// Fractal Brownian Motion in 3D: octaves of halving weight and doubling frequency. Returns roughly [-1, 1]
	public static float Fbm3D(float x, float y, float z, NativeArray<byte> perm, int octaves){
		float sum = 0f;
		float amplitude = 1f;
		float norm = 0f;
		float nx;

		for(int i=0; i < octaves; i++){
			sum += NoiseMaker.Noise3D(x, y, z, perm) * amplitude;
			norm += amplitude;
			amplitude *= GAIN;

			nx = (OCTAVE_COS*x - OCTAVE_SIN*z)*LACUNARITY + OCTAVE_SHIFT.x;
			z = (OCTAVE_SIN*x + OCTAVE_COS*z)*LACUNARITY + OCTAVE_SHIFT.z;
			y = y*LACUNARITY + OCTAVE_SHIFT.y;
			x = nx;
		}

		return sum / norm;
	}

	// Cave region value, roughly uniform in [0, 1]
	public static float Region(float x, float y, float z, in NoiseCaveData caves, NativeArray<byte> maskPerm){
		return Uniform(NoiseMaker.Noise3D(x*caves.regionStep, y*caves.regionYStep, z*caves.regionStep, maskPerm));
	}

	// Cheese value, spread back to a roughly uniform [-1, 1]
	public static float Cheese(float x, float y, float z, in NoiseCaveData caves, NativeArray<byte> cavePerm){
		return TerrainNoise.Spread(Fbm3D(x*caves.cheeseStep, y*caves.cheeseYStep, z*caves.cheeseStep, cavePerm, caves.cheeseOctaves), caves.cheeseSpread);
	}

	// First noise of a spaghetti carver
	public static float SpaghettiA(float x, float y, float z, in NoiseCaveSpaghettiData s, int index, NativeArray<byte> cavePerm){
		float3 offset = SPAGHETTI_A_OFFSET + SPAGHETTI_STRIDE*index;

		return NoiseMaker.Noise3D(x*s.step + offset.x, y*s.yStep + offset.y, z*s.step + offset.z, cavePerm);
	}

	// Second noise of a spaghetti carver. It reads the other table on a rotated grid, so the two noises share no axes
	public static float SpaghettiB(float x, float y, float z, in NoiseCaveSpaghettiData s, int index, NativeArray<byte> maskPerm){
		float3 offset = SPAGHETTI_B_OFFSET + SPAGHETTI_STRIDE*index;
		float rx = OCTAVE_COS*x - OCTAVE_SIN*z;
		float rz = OCTAVE_SIN*x + OCTAVE_COS*z;

		return NoiseMaker.Noise3D(rx*s.step + offset.x, y*s.yStep + offset.y, rz*s.step + offset.z, maskPerm);
	}

	// Where a spaghetti carver sits between its narrowest and widest tubes, roughly uniform in [0, 1]
	public static float SpaghettiWidth(float x, float y, float z, in NoiseCaveSpaghettiData s, int index, NativeArray<byte> cavePerm){
		float3 offset = SPAGHETTI_WIDTH_OFFSET + SPAGHETTI_STRIDE*index;

		return Uniform(NoiseMaker.Noise3D(x*s.widthStep + offset.x, y*s.widthYStep + offset.y, z*s.widthStep + offset.z, cavePerm));
	}

	private static float Uniform(float value){
		return TerrainNoise.Spread(value, UNIFORM_GAIN)*0.5f + 0.5f;
	}
}
