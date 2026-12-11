using Unity.Collections;
using Unity.Mathematics;

/*
Noise of the rock deposits and its distribution, used to turn the rock amounts given in the JSONs into noise thresholds, so they are the real shares of the stone.

THRESHOLDS holds the noise value that a share of the voxels is above, for 31 shares evenly spaced from 0 to MAX_SHARE (the first one is measured at 0.1%).
It was measured from an exact replica of the two octaves of Sample: 40000 random positions on each of 200 random rock maps, made symmetric around 0.
A share of 13% stays between 12% and 14% on every map, so it holds for every world seed. It doesn't depend on the steps of the rocks.
Measure it again if NoiseMaker.Noise3D or the octave weights change
*/
public static class RockNoiseDistribution{
	// Highest share of the stone that all the rocks of a biome can replace together
	public static readonly float MAX_SHARE = 0.15f;

	private static readonly float OCTAVE_WEIGHT_1 = 0.7f;
	private static readonly float OCTAVE_WEIGHT_2 = 0.3f;

	// Decorrelate the rocks and the octaves, since all of them sample the same permutation table
	private static readonly float3 OFFSET_ROCK = new float3(83.17f, 41.39f, 127.7f);
	private static readonly float3 OFFSET_OCTAVE = new float3(19.37f, 71.91f, 143.3f);

	private static readonly float[] THRESHOLDS = new float[]{
		0.5731f, 0.4965f, 0.4569f, 0.4310f, 0.4112f, 0.3948f, 0.3807f, 0.3684f, 0.3574f, 0.3473f, 0.3380f,
		0.3293f, 0.3212f, 0.3135f, 0.3063f, 0.2994f, 0.2927f, 0.2863f, 0.2802f, 0.2743f, 0.2686f, 0.2632f,
		0.2578f, 0.2527f, 0.2476f, 0.2427f, 0.2380f, 0.2333f, 0.2287f, 0.2242f, 0.2198f
	};

	// Noise of a rock at a world position
	public static float Sample(float x, float y, float z, in RockData rock, int rockIndex, NativeArray<byte> rockNoise){
		float3 offset = OFFSET_ROCK * rockIndex;
		float3 offset2 = offset + OFFSET_OCTAVE;

		if(rock.fold.amplitude != 0f)
			y += TerrainNoise.Fbm(x*rock.fold.step + offset.x, z*rock.fold.step + offset.z, rockNoise, rock.fold.octaves) * rock.fold.amplitude;

		return NoiseMaker.Noise3D(x*rock.noise.step1 + offset.x, y*rock.noise.yStep1 + offset.y, z*rock.noise.step1 + offset.z, rockNoise) * OCTAVE_WEIGHT_1
			+ NoiseMaker.Noise3D(x*rock.noise.step2 + offset2.x, y*rock.noise.yStep2 + offset2.y, z*rock.noise.step2 + offset2.z, rockNoise) * OCTAVE_WEIGHT_2;
	}

	// Noise value above which voxels become rock, so that a share of them does. The noise never gets to 1
	public static float Threshold(float share){
		if(share <= 0f)
			return 1f;

		float position = share / MAX_SHARE * (THRESHOLDS.Length - 1);

		if(position >= THRESHOLDS.Length - 1)
			return THRESHOLDS[THRESHOLDS.Length - 1];

		int index = (int)position;

		return math.lerp(THRESHOLDS[index], THRESHOLDS[index+1], position - index);
	}
}
