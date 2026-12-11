using Unity.Collections;

/*
Distribution of the patch noise (NoiseMaker.PatchNoise2D), used to turn its values into uniform rolls, so chances given in the JSONs are the real shares.
Patch noise is bell-shaped: about 27% of its values are below -0.2 and only 2% below -0.6, so splitting [-1, 1] by the chances would almost never pick rare blocks.

CDF holds the share of patch noise values below each knot, for 33 knots evenly spaced over [-1, 1].
It was measured from an exact replica of PatchNoise2D: 40000 random positions on each of 60 random patch maps, made symmetric around 0.
Knots differ by less than 3% between maps, so it holds for every world seed. Measure it again if PatchNoise2D changes
*/
public static class PatchNoiseDistribution{
	public static readonly float[] CDF = new float[]{
		0.0000f, 0.0002f, 0.0004f, 0.0006f, 0.0029f, 0.0059f, 0.0134f, 0.0268f, 0.0503f, 0.0922f, 0.1273f,
		0.1635f, 0.2111f, 0.2692f, 0.3335f, 0.4077f, 0.5000f, 0.5922f, 0.6664f, 0.7308f, 0.7889f, 0.8365f,
		0.8727f, 0.9078f, 0.9497f, 0.9732f, 0.9866f, 0.9941f, 0.9971f, 0.9994f, 0.9996f, 0.9998f, 1.0000f
	};

	public static NativeArray<float> Build(){
		return new NativeArray<float>(CDF, Allocator.Persistent);
	}

	// Uniform roll in [0, 1] for a patch noise value
	public static float ToUniform(float value, in NativeArray<float> cdf){
		float position = (value + 1f) * 0.5f * (cdf.Length - 1);

		if(position <= 0f)
			return 0f;
		if(position >= cdf.Length - 1)
			return 1f;

		int index = (int)position;
		float t = position - index;

		return cdf[index] + (cdf[index+1] - cdf[index]) * t;
	}
}
