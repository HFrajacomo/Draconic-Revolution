using System;

/*
Settings of the Dynamic Reverb (see DynamicReverb), deserialized from Resources/Audio/DYNAMIC_REVERB.json.
Every field is explained in the JSON file
*/
[Serializable]
public class DynamicReverbSettings {
	// Probe
	public int rayCount = 64;
	public int raysPerFrame = 16;
	public float maxDistance = 48f;
	public float metersPerBlock = 1f;

	// Absorption
	public float surfaceAbsorptionLow = 0.08f;
	public float surfaceAbsorptionMid = 0.10f;
	public float surfaceAbsorptionHigh = 0.12f;
	public float airAbsorptionMid = 0.001f;
	public float airAbsorptionHigh = 0.006f;
	public float minGrazingCosine = 0.2f;

	// Levels
	public float referenceDistance = 3f;
	public float earlyOffsetDb = -6f;
	public float lateOffsetDb = -12f;
	public float groundReflectionScale = 0.3f;

	// Early reflection planes
	public float fullReflectionSolidAngle = 3.1416f;
	public float planeTolerance = 1f;

	// Diffusion and Density
	public float minDiffusion = 60f;
	public float irregularityGain = 2f;
	public float minDensity = 70f;
	public float fullDensityVolume = 500f;

	// Keeps every value inside the range the probe and the formulas can work with
	public void Validate(){
		if(this.rayCount < 6)
			this.rayCount = 6;
		if(this.raysPerFrame < 1)
			this.raysPerFrame = 1;
		if(this.raysPerFrame > this.rayCount)
			this.raysPerFrame = this.rayCount;
		if(this.maxDistance < 2f)
			this.maxDistance = 2f;
		if(this.metersPerBlock <= 0f)
			this.metersPerBlock = 1f;

		this.surfaceAbsorptionLow = Clamp(this.surfaceAbsorptionLow, 0.001f, 1f);
		this.surfaceAbsorptionMid = Clamp(this.surfaceAbsorptionMid, 0.001f, 1f);
		this.surfaceAbsorptionHigh = Clamp(this.surfaceAbsorptionHigh, 0.001f, 1f);
		this.airAbsorptionMid = Clamp(this.airAbsorptionMid, 0f, 1f);
		this.airAbsorptionHigh = Clamp(this.airAbsorptionHigh, 0f, 1f);
		this.minGrazingCosine = Clamp(this.minGrazingCosine, 0.01f, 1f);

		if(this.referenceDistance < 0.1f)
			this.referenceDistance = 0.1f;
		this.groundReflectionScale = Clamp(this.groundReflectionScale, 0f, 1f);

		if(this.fullReflectionSolidAngle < 0.01f)
			this.fullReflectionSolidAngle = 0.01f;
		if(this.planeTolerance < 0f)
			this.planeTolerance = 0f;

		this.minDiffusion = Clamp(this.minDiffusion, 0f, 100f);
		if(this.irregularityGain < 0f)
			this.irregularityGain = 0f;
		this.minDensity = Clamp(this.minDensity, 0f, 100f);
		if(this.fullDensityVolume < 1f)
			this.fullDensityVolume = 1f;
	}

	private static float Clamp(float value, float min, float max){
		if(value < min)
			return min;
		if(value > max)
			return max;
		return value;
	}
}
