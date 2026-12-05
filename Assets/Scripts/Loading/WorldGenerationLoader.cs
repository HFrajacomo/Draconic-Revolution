using Unity.Collections;
using UnityEngine;

/*
Loads the generation profile of every layer, the rock deposits (ROCKS) and the rock outcrops (OUTCROPS) from "Resources/World Generation/Generation/" and builds the blittable data the Burst
generation jobs read. Only the server generates chunks, so the client skips it
*/
public class WorldGenerationLoader : BaseLoader{
	private static readonly string GENERATION_RESPATH = "World Generation/Generation/";

	private static bool isClient;
	private static bool isLoaded = false;

	private static GenerationProfile[] profiles = new GenerationProfile[4];
	private static LayerBlockData[] blocks = new LayerBlockData[4];

	public static SurfaceTerrainData surface;
	public static HellTerrainData hell;
	public static CoreTerrainData core;
	public static TunnelData tunnels;
	public static BiomeValuesProfile undergroundBiomeValues;
	public static CaveData surfaceCaves;
	public static CaveData hellCaves;
	public static FluidFloorData surfaceFluidFloor;

	// Rock deposits of the Surface and Underground (see GenerateRocksJob)
	public static NativeArray<RockData> rocks;
	public static ushort rockHost;
	public static int rockDeepHeight;

	// Rock outcrops of the Surface and their names, in the same order (see GenerateOutcropsJob). Each outcrop has its own grid of cells, with one outcrop each at most
	public static OutcropData[] outcrops;
	public static string[] outcropNames;

	// Knots of every spline and the block lists of every layer (see SplineRef and CaveData)
	public static NativeArray<float> splines;
	public static NativeArray<ushort> blockBuffer;

	public WorldGenerationLoader(bool client){
		isClient = client;
	}

	public override bool Load(){
		if(isClient)
			return false;

		GenerationBuilder builder = new GenerationBuilder();

		SurfaceGenerationProfile surfaceProfile = Read<SurfaceGenerationProfile>("SURFACE", builder);
		UndergroundGenerationProfile undergroundProfile = Read<UndergroundGenerationProfile>("UNDERGROUND", builder);
		HellGenerationProfile hellProfile = Read<HellGenerationProfile>("HELL", builder);
		CoreGenerationProfile coreProfile = Read<CoreGenerationProfile>("CORE", builder);
		RocksProfile rocksProfile = Read<RocksProfile>("ROCKS", builder);
		OutcropsProfile outcropsProfile = Read<OutcropsProfile>("OUTCROPS", builder);

		if(builder.failed){
			Application.Quit();
			return false;
		}

		try{
			builder.file = "SURFACE";
			surface = surfaceProfile.BuildTerrain(builder);
			surfaceCaves = surfaceProfile.caves.ToData(builder);
			surfaceFluidFloor = surfaceProfile.fluidFloor.ToData(builder);
			Register(ChunkDepthID.SURFACE, surfaceProfile, surfaceProfile.BuildBlocks(builder, null), builder);

			builder.file = "UNDERGROUND";
			tunnels = undergroundProfile.tunnels.ToData();
			undergroundBiomeValues = undergroundProfile.biomeValues;
			if(undergroundBiomeValues == null || undergroundBiomeValues.erosion == null || undergroundBiomeValues.peaksValleys == null)
				builder.Error("biomeValues: needs 'erosion' and 'peaksValleys'");
			else if(!undergroundBiomeValues.followSurface && undergroundBiomeValues.baseNoise == null)
				builder.Error("biomeValues: needs 'baseNoise', unless 'followSurface' takes the Base of the Surface");
			Register(ChunkDepthID.UNDERGROUND, undergroundProfile, undergroundProfile.BuildBlocks(builder, null), builder);

			builder.file = "HELL";
			hell = hellProfile.BuildTerrain(builder);
			hellCaves = hellProfile.caves.ToData(builder);
			Register(ChunkDepthID.HELL, hellProfile, hellProfile.BuildBlocks(builder, hellProfile.bedrock), builder);

			builder.file = "CORE";
			core = coreProfile.BuildTerrain(builder);
			Register(ChunkDepthID.CORE, coreProfile, coreProfile.BuildBlocks(builder, coreProfile.bedrock), builder);

			builder.file = "ROCKS";
			rockHost = builder.Block(rocksProfile.replace, "replace");
			rockDeepHeight = rocksProfile.deepHeight;
			rocks = rocksProfile.BuildRocks(builder);

			builder.file = "OUTCROPS";
			outcropNames = outcropsProfile.BuildNames(builder);
			outcrops = outcropsProfile.BuildOutcrops(builder);
		}
		catch(System.Exception e){
			builder.Error($"is missing a section or value: {e.Message}");
		}

		if(builder.failed){
			Application.Quit();
			return false;
		}

		splines = builder.BuildSplines();
		blockBuffer = builder.BuildBlocks();
		isLoaded = true;

		return true;
	}

	public static GenerationProfile GetProfile(ChunkDepthID layer){return profiles[(int)layer];}
	public static LayerBlockData GetBlocks(ChunkDepthID layer){return blocks[(int)layer];}
	public static bool BlendsBiomeBorders(ChunkDepthID layer){return profiles[(int)layer].blendBiomeBorders;}

	public static void Destroy(){
		if(!isLoaded)
			return;

		splines.Dispose();
		blockBuffer.Dispose();
		rocks.Dispose();
		isLoaded = false;
	}

	private static void Register(ChunkDepthID layer, GenerationProfile profile, LayerBlockData layerBlocks, GenerationBuilder builder){
		profile.ValidateClimate(builder);
		profiles[(int)layer] = profile;
		blocks[(int)layer] = layerBlocks;
	}

	private static T Read<T>(string layer, GenerationBuilder builder) where T : class{
		TextAsset textAsset = Resources.Load<TextAsset>($"{GENERATION_RESPATH}{layer}");

		builder.file = layer;

		if(textAsset == null){
			builder.Error($"couldn't locate Resources/{GENERATION_RESPATH}{layer}.json");
			return null;
		}

		return JsonUtility.FromJson<T>(JsonFormatter.RemoveComments(textAsset.text));
	}
}
