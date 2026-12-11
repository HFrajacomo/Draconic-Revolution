using Unity.Collections;
using Unity.Mathematics;

public enum SplineMode : byte{
	MONOTONE,		// Monotone cubic through the knots: never overshoots, flat knots make plateaus
	LEGACY_POWER	// Original world generation curve: eases with a power of 2 going down and 0.8 going up between knots
}

// Location of a spline's knots in the generation spline buffer (see WorldGenerationLoader)
public struct SplineRef{
	public int xOffset;
	public int yOffset;
	public int count;
	public SplineMode mode;
	public bool roundUp;
}

// A spline per key: the result blends the two rows around the key value (see TerrainSpline.EvaluateNested)
public struct NestedSplineRef{
	public int keyOffset;
	public int keyCount;
	public int xOffset;
	public int xCount;
	public int rowsOffset;
}

/*
Evaluates the splines of the generation profiles. Knots live in a single NativeArray, so Burst jobs and the main thread (biome selection)
read the same data. Values outside the knots are clamped to the first and last knot
*/
public static class TerrainSpline{
	public static float Evaluate(NativeArray<float> buffer, in SplineRef spline, float value){
		float result;

		if(spline.mode == SplineMode.LEGACY_POWER)
			result = EvaluatePower(buffer, spline.xOffset, spline.yOffset, spline.count, value);
		else
			result = EvaluateMonotone(buffer, spline.xOffset, spline.yOffset, spline.count, value);

		if(spline.roundUp)
			return math.ceil(result);
		return result;
	}

	// Every key has its own spline, and the result blends the two rows around the key value
	public static float EvaluateNested(NativeArray<float> buffer, in NestedSplineRef spline, float value, float key){
		int rows = spline.keyCount;

		if(key <= buffer[spline.keyOffset])
			return EvaluateMonotone(buffer, spline.xOffset, spline.rowsOffset, spline.xCount, value);
		if(key >= buffer[spline.keyOffset + rows-1])
			return EvaluateMonotone(buffer, spline.xOffset, spline.rowsOffset + (rows-1)*spline.xCount, spline.xCount, value);

		int row = 0;
		while(row < rows-2 && key > buffer[spline.keyOffset + row+1])
			row++;

		float k0 = buffer[spline.keyOffset + row];
		float k1 = buffer[spline.keyOffset + row+1];

		return math.lerp(EvaluateMonotone(buffer, spline.xOffset, spline.rowsOffset + row*spline.xCount, spline.xCount, value),
						 EvaluateMonotone(buffer, spline.xOffset, spline.rowsOffset + (row+1)*spline.xCount, spline.xCount, value),
						 (key - k0)/(k1 - k0));
	}

	// Monotone cubic Hermite interpolation of the knots
	private static float EvaluateMonotone(NativeArray<float> buffer, int xOffset, int yOffset, int count, float value){
		if(value <= buffer[xOffset])
			return buffer[yOffset];
		if(value >= buffer[xOffset + count-1])
			return buffer[yOffset + count-1];

		int i = 0;
		while(i < count-2 && value > buffer[xOffset + i+1])
			i++;

		float x0 = buffer[xOffset + i];
		float x1 = buffer[xOffset + i+1];
		float y0 = buffer[yOffset + i];
		float y1 = buffer[yOffset + i+1];
		float h = x1 - x0;
		float slope = (y1 - y0)/h;

		float m0 = slope;
		float m1 = slope;

		if(i > 0)
			m0 = Tangent((y0 - buffer[yOffset + i-1])/(x0 - buffer[xOffset + i-1]), slope);
		if(i+2 < count)
			m1 = Tangent(slope, (buffer[yOffset + i+2] - y1)/(buffer[xOffset + i+2] - x1));

		float t = (value - x0)/h;
		float t2 = t*t;
		float t3 = t2*t;

		return (2f*t3 - 3f*t2 + 1f)*y0 + (t3 - 2f*t2 + t)*h*m0 + (-2f*t3 + 3f*t2)*y1 + (t3 - t2)*h*m1;
	}

	// Harmonic mean of the slopes around a knot (Fritsch-Butland), which keeps the curve monotone between knots
	private static float Tangent(float slopeBefore, float slopeAfter){
		if(slopeBefore*slopeAfter <= 0f)
			return 0f;

		return 2f*slopeBefore*slopeAfter/(slopeBefore + slopeAfter);
	}

	// Original world generation curve: going down eases with a power of 2, going up with a power of 0.8
	private static float EvaluatePower(NativeArray<float> buffer, int xOffset, int yOffset, int count, float value){
		int index = count-2;

		for(int i=1; i < count; i++){
			if(buffer[xOffset + i] >= value){
				index = i-1;
				break;
			}
		}

		float y0 = buffer[yOffset + index];
		float y1 = buffer[yOffset + index+1];
		float t = math.saturate((value - buffer[xOffset + index])/(buffer[xOffset + index+1] - buffer[xOffset + index]));

		if(y0 > y1)
			return math.lerp(y0, y1, t*t);
		return math.lerp(y0, y1, math.pow(t, 0.8f));
	}
}
