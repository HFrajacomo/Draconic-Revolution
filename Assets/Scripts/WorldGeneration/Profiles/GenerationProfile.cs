using System;

/*
Generation profile of a layer: one JSON per ChunkDepthID in "Resources/World Generation/Generation/".
The common part is shared by every layer, and each layer adds the sections its generation needs
*/
[Serializable]
public class GenerationProfile{
	public bool blendBiomeBorders;
	public LayerBlocksProfile blocks;
	public ClimateProfile climate;

	public LayerBlockData BuildBlocks(GenerationBuilder builder, BedrockProfile bedrock){
		LayerBlockData data = new LayerBlockData();

		if(this.blocks == null){
			builder.Error("blocks: section is missing");
			return data;
		}

		data.fill = builder.Block(this.blocks.fill, "blocks.fill");

		// Layers without a fluid leave it empty, which is air
		if(!string.IsNullOrEmpty(this.blocks.fluid))
			data.fluid = builder.Block(this.blocks.fluid, "blocks.fluid");

		if(bedrock != null && !string.IsNullOrEmpty(bedrock.block)){
			data.hasBedrock = true;
			data.bedrock = builder.Block(bedrock.block, "bedrock.block");
			data.bedrockHeight = bedrock.height;
		}

		return data;
	}

	public void ValidateClimate(GenerationBuilder builder){
		if(this.climate == null || this.climate.temperature == null || this.climate.humidity == null)
			builder.Error("climate: needs 'temperature' and 'humidity'");
	}
}

[Serializable]
public class SurfaceTerrainProfile{
	public WarpProfile baseWarp;
	public WarpProfile localWarp;
	public NoiseProfile baseNoise;
	public NoiseProfile erosion;
	public NoiseProfile weirdness;
	public NoiseProfile ridge;
	public NoiseProfile wideRidge;
	public float ridgeFloor;
	public NoiseProfile detail;
	public float detailAmplitudeMin;
	public float detailAmplitudeMax;
	public float inlandStart;
	public float inlandEnd;
	public float mountainInlandStart;
	public float mountainInlandEnd;
	public float mountainBandStart;
	public float mountainBandEnd;
	public float softCap;
	public float maxHeight;
	public SplineProfile baseHeight;
	public NestedSplineProfile peaksValleys;
	public SplineProfile mountainAmplitude;
	public SplineProfile peaksValleysSharpness;
	public SplineProfile mountainSharpness;
}

[Serializable]
public class SurfaceGenerationProfile : GenerationProfile{
	public int seaLevel;
	public SurfaceTerrainProfile terrain;
	public CaveProfile caves;
	public FluidFloorProfile fluidFloor;

	public SurfaceTerrainData BuildTerrain(GenerationBuilder builder){
		SurfaceTerrainProfile t = this.terrain;

		if(t == null){
			builder.Error("terrain: section is missing");
			return new SurfaceTerrainData();
		}

		return new SurfaceTerrainData{
			seaLevel = this.seaLevel,
			baseWarp = t.baseWarp.ToData(),
			localWarp = t.localWarp.ToData(),
			baseNoise = t.baseNoise.ToData(),
			erosion = t.erosion.ToData(),
			weirdness = t.weirdness.ToData(),
			ridge = t.ridge.ToData(),
			wideRidge = t.wideRidge.ToData(),
			ridgeFloor = t.ridgeFloor,
			detail = t.detail.ToData(),
			detailAmplitudeMin = t.detailAmplitudeMin,
			detailAmplitudeMax = t.detailAmplitudeMax,
			inlandStart = t.inlandStart,
			inlandEnd = t.inlandEnd,
			mountainInlandStart = t.mountainInlandStart,
			mountainInlandEnd = t.mountainInlandEnd,
			mountainBandStart = t.mountainBandStart,
			mountainBandEnd = t.mountainBandEnd,
			softCap = t.softCap,
			maxHeight = t.maxHeight,
			baseHeight = builder.Add(t.baseHeight, "terrain.baseHeight"),
			peaksValleys = builder.Add(t.peaksValleys, "terrain.peaksValleys"),
			mountainAmplitude = builder.Add(t.mountainAmplitude, "terrain.mountainAmplitude"),
			peaksValleysSharpness = builder.Add(t.peaksValleysSharpness, "terrain.peaksValleysSharpness"),
			mountainSharpness = builder.Add(t.mountainSharpness, "terrain.mountainSharpness")
		};
	}
}

[Serializable]
public class TunnelProfile{
	public Noise3DProfile cave;
	public float maskStep;
	public float maskYStep;
	public float maskThreshold;
	public Noise3DProfile peak;
	public float peakLogBase;
	public float bandCenter;
	public float bandWidth;

	public TunnelData ToData(){
		return new TunnelData{
			cave = this.cave.ToData(),
			maskStep = this.maskStep,
			maskYStep = this.maskYStep,
			maskThreshold = this.maskThreshold,
			peak = this.peak.ToData(),
			peakLogBase = this.peakLogBase,
			bandCenter = this.bandCenter,
			bandWidth = this.bandWidth
		};
	}
}

// Biome values of layers without a terrain sampler: each one is two octaves of Perlin noise.
// With followSurface, Base, Temperature and Humidity are the values of the Surface above instead, so the layer's biomes can follow the surface biomes
[Serializable]
public class BiomeValuesProfile{
	public bool followSurface;
	public TwoOctaveProfile baseNoise;
	public TwoOctaveProfile erosion;
	public TwoOctaveProfile peaksValleys;
	public float spread;
}

[Serializable]
public class UndergroundGenerationProfile : GenerationProfile{
	public TunnelProfile tunnels;
	public BiomeValuesProfile biomeValues;
}

[Serializable]
public class HellTerrainProfile{
	public WarpProfile warp;
	public WarpProfile localWarp;
	public NoiseProfile baseNoise;
	public NoiseProfile erosion;
	public NoiseProfile ridge;
	public float ridgeFloor;
	public float valleySink;
	public NoiseProfile ceilingRidge;
	public NoiseProfile ceilingShape;
	public NoiseProfile detail;
	public float detailAmplitude;
	public SpikinessProfile groundSpikiness;
	public SpikinessProfile ceilingSpikiness;
	public float bedrockFloorHeight;
	public float reliefFade;
	public float ceilingMargin;
	public float ceilingBoost;
	public float ceilingDivisor;
	public float ceilingLift;
	public SplineProfile floor;
	public SplineProfile erosionMultiplier;
	public SplineProfile relief;
	public SplineProfile ceilingHang;
}

[Serializable]
public class HellGenerationProfile : GenerationProfile{
	public BedrockProfile bedrock;
	public HellTerrainProfile terrain;
	public CaveProfile caves;

	public HellTerrainData BuildTerrain(GenerationBuilder builder){
		HellTerrainProfile t = this.terrain;

		if(t == null){
			builder.Error("terrain: section is missing");
			return new HellTerrainData();
		}

		return new HellTerrainData{
			warp = t.warp.ToData(),
			localWarp = t.localWarp.ToData(),
			baseNoise = t.baseNoise.ToData(),
			erosion = t.erosion.ToData(),
			ridge = t.ridge.ToData(),
			ridgeFloor = t.ridgeFloor,
			valleySink = t.valleySink,
			ceilingRidge = t.ceilingRidge.ToData(),
			ceilingShape = t.ceilingShape.ToData(),
			detail = t.detail.ToData(),
			detailAmplitude = t.detailAmplitude,
			groundSpikiness = t.groundSpikiness.ToData(),
			ceilingSpikiness = t.ceilingSpikiness.ToData(),
			bedrockFloorHeight = t.bedrockFloorHeight,
			reliefFade = t.reliefFade,
			ceilingMargin = t.ceilingMargin,
			ceilingBoost = t.ceilingBoost,
			ceilingDivisor = t.ceilingDivisor,
			ceilingLift = t.ceilingLift,
			floor = builder.Add(t.floor, "terrain.floor"),
			erosionMultiplier = builder.Add(t.erosionMultiplier, "terrain.erosionMultiplier"),
			relief = builder.Add(t.relief, "terrain.relief"),
			ceilingHang = builder.Add(t.ceilingHang, "terrain.ceilingHang")
		};
	}
}

[Serializable]
public class CoreTerrainProfile{
	public WarpProfile warp;
	public WarpProfile localWarp;
	public NoiseProfile baseNoise;
	public NoiseProfile erosion;
	public NoiseProfile ridge;
	public float ridgeFloor;
	public NoiseProfile bottomShape;
	public NoiseProfile detail;
	public float detailAmplitude;
	public float minBottom;
	public SplineProfile top;
	public SplineProfile erosionMultiplier;
	public SplineProfile bottom;
	public SplineProfile hang;
}

[Serializable]
public class CoreGenerationProfile : GenerationProfile{
	public BedrockProfile bedrock;
	public CoreTerrainProfile terrain;

	public CoreTerrainData BuildTerrain(GenerationBuilder builder){
		CoreTerrainProfile t = this.terrain;

		if(t == null){
			builder.Error("terrain: section is missing");
			return new CoreTerrainData();
		}

		return new CoreTerrainData{
			warp = t.warp.ToData(),
			localWarp = t.localWarp.ToData(),
			baseNoise = t.baseNoise.ToData(),
			erosion = t.erosion.ToData(),
			ridge = t.ridge.ToData(),
			ridgeFloor = t.ridgeFloor,
			bottomShape = t.bottomShape.ToData(),
			detail = t.detail.ToData(),
			detailAmplitude = t.detailAmplitude,
			minBottom = t.minBottom,
			top = builder.Add(t.top, "terrain.top"),
			erosionMultiplier = builder.Add(t.erosionMultiplier, "terrain.erosionMultiplier"),
			bottom = builder.Add(t.bottom, "terrain.bottom"),
			hang = builder.Add(t.hang, "terrain.hang")
		};
	}
}
