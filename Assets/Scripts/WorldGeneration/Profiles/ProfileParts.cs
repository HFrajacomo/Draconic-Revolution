using System;
using System.Collections.Generic;

/*
Reusable sections of the generation profiles (see GenerationProfile). Every class mirrors a JSON object.
JsonUtility can't read enums from names, so modes are strings parsed by the GenerationBuilder
*/

[Serializable]
public class SplineProfile{
	public string mode = "MONOTONE";
	public bool roundUp;
	public float[] x;
	public float[] y;
}

[Serializable]
public class SplineRowProfile{
	public float[] y;
}

[Serializable]
public class NestedSplineProfile{
	public float[] keys;
	public float[] x;
	public SplineRowProfile[] rows;
}

[Serializable]
public class NoiseProfile{
	public float step;
	public int octaves = 1;
	public float spread;

	public NoiseData ToData(){
		return new NoiseData{step = this.step, octaves = this.octaves, spread = this.spread};
	}
}

[Serializable]
public class WarpProfile{
	public float step;
	public float amplitude;
	public int octaves = 1;

	public WarpData ToData(){
		return new WarpData{step = this.step, amplitude = this.amplitude, octaves = this.octaves};
	}
}

[Serializable]
public class SpikinessProfile{
	public float stepX;
	public float stepZ;
	public float min;

	public SpikinessData ToData(){
		return new SpikinessData{stepX = this.stepX, stepZ = this.stepZ, min = this.min};
	}
}

[Serializable]
public class Noise3DProfile{
	public float step1;
	public float yStep1;
	public float step2;
	public float yStep2;
	public float spread;

	public Noise3DData ToData(){
		return new Noise3DData{step1 = this.step1, yStep1 = this.yStep1, step2 = this.step2, yStep2 = this.yStep2, spread = this.spread};
	}
}

// Two octaves of Perlin noise of equal weight, used by the climate and the legacy Underground biome values
[Serializable]
public class TwoOctaveProfile{
	public float step1;
	public float step2;
}

[Serializable]
public class ClimateProfile{
	public TwoOctaveProfile temperature;
	public TwoOctaveProfile humidity;
	public float spread;
	public bool followTerrainWarp;
}

[Serializable]
public class LayerBlocksProfile{
	public string fill;
	public string fluid;
}

[Serializable]
public class BedrockProfile{
	public string block;
	public int height;
}

// Cave regions of the NoiseCaves: the cave mask fades the carvers in and out (see GenerateNoiseCavesJob)
[Serializable]
public class NoiseCaveRegionProfile{
	public float step;
	public float yStep;
	public float threshold;
	public float fade;
}

// Cheese carver of the NoiseCaves: chambers where an fBm noise is above a threshold that changes with height
[Serializable]
public class NoiseCaveCheeseProfile{
	public bool enabled;
	public float step;
	public float yStep;
	public int octaves = 3;
	public float spread;
	public float regionInfluence = 1f;
	public SplineProfile threshold;
}

// Spaghetti carver of the NoiseCaves: tubes where two noises are both close to 0
[Serializable]
public class NoiseCaveSpaghettiProfile{
	public float step;
	public float yStep;
	public float[] width;
	public float widthStep;
	public float widthYStep;
	public float regionInfluence = 1f;
}

// NoiseCaves of a layer (see GenerateNoiseCavesJob). The spaghetti carvers of every layer go into one list, which the loader turns into a NativeArray
[Serializable]
public class NoiseCaveProfile{
	public static readonly int MAX_SPAGHETTI = 4;
	public static readonly int MAX_CHEESE_OCTAVES = 5;

	public bool fromGround;
	public int topOffset;
	public int bottomLimit;
	public bool updateHeightMap;
	public string[] keepAwayFrom;
	public SplineProfile depthFade;
	public SplineProfile heightFade;
	public NoiseCaveRegionProfile region;
	public NoiseCaveCheeseProfile cheese;
	public NoiseCaveSpaghettiProfile[] spaghetti;

	public NoiseCaveData ToData(GenerationBuilder builder, List<NoiseCaveSpaghettiData> spaghettiList){
		NoiseCaveData data = new NoiseCaveData{
			fromGround = this.fromGround,
			topOffset = this.topOffset,
			bottomLimit = this.bottomLimit,
			updateHeightMap = this.updateHeightMap,
			keepAwayCount = this.keepAwayFrom == null ? 0 : this.keepAwayFrom.Length
		};

		data.keepAwayOffset = builder.AddBlocks(this.keepAwayFrom, "noiseCaves.keepAwayFrom");

		// Fades are optional: a missing one leaves every carver at full weight
		data.hasDepthFade = HasKnots(this.depthFade);
		if(data.hasDepthFade)
			data.depthFade = builder.Add(this.depthFade, "noiseCaves.depthFade");

		data.hasHeightFade = HasKnots(this.heightFade);
		if(data.hasHeightFade)
			data.heightFade = builder.Add(this.heightFade, "noiseCaves.heightFade");

		BuildRegion(builder, ref data);
		BuildCheese(builder, ref data);
		BuildSpaghetti(builder, ref data, spaghettiList);

		return data;
	}

	private void BuildRegion(GenerationBuilder builder, ref NoiseCaveData data){
		if(this.region == null || this.region.step <= 0f || this.region.yStep <= 0f){
			builder.Error("noiseCaves.region: needs a 'step' and 'yStep' above 0");
			return;
		}
		if(this.region.fade <= 0f)
			builder.Error("noiseCaves.region.fade: must be above 0");

		data.regionStep = this.region.step;
		data.regionYStep = this.region.yStep;
		data.regionThreshold = this.region.threshold;
		data.regionFade = this.region.fade;
	}

	private void BuildCheese(GenerationBuilder builder, ref NoiseCaveData data){
		NoiseCaveCheeseProfile c = this.cheese;

		data.hasCheese = c != null && c.enabled;

		if(!data.hasCheese)
			return;

		if(c.step <= 0f || c.yStep <= 0f)
			builder.Error("noiseCaves.cheese: needs a 'step' and 'yStep' above 0");
		if(c.octaves < 1 || c.octaves > MAX_CHEESE_OCTAVES)
			builder.Error($"noiseCaves.cheese.octaves: must be from 1 to {MAX_CHEESE_OCTAVES} (is {c.octaves})");
		if(c.spread <= 0f)
			builder.Error("noiseCaves.cheese.spread: must be above 0");
		if(c.regionInfluence < 0f || c.regionInfluence > 1f)
			builder.Error($"noiseCaves.cheese.regionInfluence: must be from 0 to 1 (is {c.regionInfluence})");

		data.cheeseStep = c.step;
		data.cheeseYStep = c.yStep;
		data.cheeseOctaves = c.octaves;
		data.cheeseSpread = c.spread;
		data.cheeseRegionInfluence = c.regionInfluence;
		data.cheeseThreshold = builder.Add(c.threshold, "noiseCaves.cheese.threshold");
	}

	private void BuildSpaghetti(GenerationBuilder builder, ref NoiseCaveData data, List<NoiseCaveSpaghettiData> spaghettiList){
		NoiseCaveSpaghettiProfile s;
		string field;

		data.spaghettiOffset = spaghettiList.Count;
		data.spaghettiCount = 0;

		if(this.spaghetti == null)
			return;

		if(this.spaghetti.Length > MAX_SPAGHETTI){
			builder.Error($"noiseCaves.spaghetti: has {this.spaghetti.Length} carvers, at most {MAX_SPAGHETTI} are allowed");
			return;
		}

		for(int i=0; i < this.spaghetti.Length; i++){
			s = this.spaghetti[i];
			field = $"noiseCaves.spaghetti[{i}]";

			if(s.step <= 0f || s.yStep <= 0f || s.widthStep <= 0f || s.widthYStep <= 0f)
				builder.Error($"{field}: 'step', 'yStep', 'widthStep' and 'widthYStep' must be above 0");
			if(s.width == null || s.width.Length != 2 || s.width[0] < 0f || s.width[0] > s.width[1]){
				builder.Error($"{field}.width: must be [min, max], with 0 <= min <= max");
				continue;
			}
			if(s.regionInfluence < 0f || s.regionInfluence > 1f)
				builder.Error($"{field}.regionInfluence: must be from 0 to 1 (is {s.regionInfluence})");

			spaghettiList.Add(new NoiseCaveSpaghettiData{
				step = s.step,
				yStep = s.yStep,
				widthMin = s.width[0],
				widthMax = s.width[1],
				widthStep = s.widthStep,
				widthYStep = s.widthYStep,
				regionInfluence = s.regionInfluence
			});
			data.spaghettiCount++;
		}
	}

	// JsonUtility creates missing objects with empty arrays instead of leaving them null
	private static bool HasKnots(SplineProfile spline){
		return spline != null && spline.x != null && spline.x.Length > 0;
	}
}

[Serializable]
public class FluidFloorProfile{
	public string floorBlock;
	public int depth;
	public string clayBlock;
	public int clayMinHeight;
	public int clayMaxHeight;
	public float clayPatchStep;
	public float clayPatchThreshold;
	public float clayVoxelStep;
	public float clayVoxelThreshold;

	public FluidFloorData ToData(GenerationBuilder builder){
		bool hasClay = !string.IsNullOrEmpty(this.clayBlock);

		return new FluidFloorData{
			enabled = true,
			floorBlock = builder.Block(this.floorBlock, "fluidFloor.floorBlock"),
			depth = this.depth,
			hasClay = hasClay,
			clayBlock = hasClay ? builder.Block(this.clayBlock, "fluidFloor.clayBlock") : (ushort)0,
			clayMinHeight = this.clayMinHeight,
			clayMaxHeight = this.clayMaxHeight,
			clayPatchStep = this.clayPatchStep,
			clayPatchThreshold = this.clayPatchThreshold,
			clayVoxelStep = this.clayVoxelStep,
			clayVoxelThreshold = this.clayVoxelThreshold
		};
	}
}
