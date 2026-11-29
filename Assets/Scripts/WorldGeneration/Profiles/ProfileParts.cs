using System;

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

[Serializable]
public class CaveProfile{
	public Noise3DProfile noise;
	public float maskStep;
	public float maskYStep;
	public float maskThreshold;
	public float lowerLimit;
	public float upperLimit;
	public int bottomLimit;
	public int topOffset;
	public bool updateHeightMap;
	public string[] keepAwayFrom;

	public CaveData ToData(GenerationBuilder builder){
		CaveData data = new CaveData{
			enabled = true,
			cave = this.noise.ToData(),
			maskStep = this.maskStep,
			maskYStep = this.maskYStep,
			maskThreshold = this.maskThreshold,
			lowerLimit = this.lowerLimit,
			upperLimit = this.upperLimit,
			bottomLimit = this.bottomLimit,
			topOffset = this.topOffset,
			updateHeightMap = this.updateHeightMap,
			keepAwayCount = this.keepAwayFrom == null ? 0 : this.keepAwayFrom.Length
		};

		data.keepAwayOffset = builder.AddBlocks(this.keepAwayFrom, "caves.keepAwayFrom");
		return data;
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
