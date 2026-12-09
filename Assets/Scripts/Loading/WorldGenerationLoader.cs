using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;

/*
Loads the generation profile of every layer, the rock deposits (ROCKS), the rock outcrops (OUTCROPS), the PerlinWormCaves (PERLIN_WORM_CAVES) and the rivers (RIVERS) from "Resources/World Generation/Generation/" and builds the blittable data the Burst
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
	public static BiomeValuesProfile undergroundBiomeValues;
	public static FluidFloorData surfaceFluidFloor;

	// NoiseCaves of each layer and the spaghetti carvers of all of them (see GenerateNoiseCavesJob)
	public static NoiseCaveData surfaceNoiseCaves;
	public static NoiseCaveData undergroundNoiseCaves;
	public static NoiseCaveData hellNoiseCaves;
	public static NativeArray<NoiseCaveSpaghettiData> noiseCaveSpaghetti;

	// Rock deposits of the Surface and Underground (see GenerateRocksJob)
	public static NativeArray<RockData> rocks;
	public static ushort rockHost;
	public static int rockDeepHeight;

	// Rock outcrops of the Surface and their names, in the same order (see GenerateOutcropsJob). Each outcrop has its own grid of cells, with one outcrop each at most
	public static OutcropData[] outcrops;
	public static string[] outcropNames;

	// PerlinWormCave types and their names, in the same order (see SimulatePerlinWormsJob). perlinWormCaves is for the jobs and always has at least one
	// entry, so perlinWormCaveTypes holds the real list
	public static PerlinWormCaveData[] perlinWormCaveTypes;
	public static string[] perlinWormCaveNames;
	public static NativeArray<PerlinWormCaveData> perlinWormCaves;

	// River types and their names, in the same order (see SimulateRiverPathsJob). Their profile is kept for the BiomeLoader, which merges the biomes' shapes and beds over
	// the type's defaults and only then finishes the types' reach (see RiverTypeProfile.FinishReach) and builds rivers, which is for the jobs and always has at least one entry
	public static RiverTypeData[] riverTypes;
	public static string[] riverNames;
	public static RiversProfile riversProfile;
	public static NativeArray<RiverTypeData> rivers;
	private static bool hasRiverNatives = false;

	// Knots of every spline and the block lists of every layer (see SplineRef and NoiseCaveData)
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
		PerlinWormCavesProfile perlinWormCavesProfile = Read<PerlinWormCavesProfile>("PERLIN_WORM_CAVES", builder);
		RiversProfile riversFile = Read<RiversProfile>("RIVERS", builder);

		if(builder.failed){
			Application.Quit();
			return false;
		}

		List<NoiseCaveSpaghettiData> spaghettiList = new List<NoiseCaveSpaghettiData>();

		try{
			builder.file = "SURFACE";
			surface = surfaceProfile.BuildTerrain(builder);
			surfaceNoiseCaves = BuildNoiseCaves(surfaceProfile.noiseCaves, builder, spaghettiList);
			surfaceFluidFloor = surfaceProfile.fluidFloor.ToData(builder);
			Register(ChunkDepthID.SURFACE, surfaceProfile, surfaceProfile.BuildBlocks(builder, null), builder);

			builder.file = "UNDERGROUND";
			undergroundNoiseCaves = BuildNoiseCaves(undergroundProfile.noiseCaves, builder, spaghettiList);
			undergroundBiomeValues = undergroundProfile.biomeValues;
			if(undergroundBiomeValues == null || undergroundBiomeValues.erosion == null || undergroundBiomeValues.peaksValleys == null)
				builder.Error("biomeValues: needs 'erosion' and 'peaksValleys'");
			else if(!undergroundBiomeValues.followSurface && undergroundBiomeValues.baseNoise == null)
				builder.Error("biomeValues: needs 'baseNoise', unless 'followSurface' takes the Base of the Surface");
			Register(ChunkDepthID.UNDERGROUND, undergroundProfile, undergroundProfile.BuildBlocks(builder, null), builder);

			builder.file = "HELL";
			hell = hellProfile.BuildTerrain(builder);
			hellNoiseCaves = BuildNoiseCaves(hellProfile.noiseCaves, builder, spaghettiList);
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

			builder.file = "PERLIN_WORM_CAVES";
			perlinWormCaveNames = perlinWormCavesProfile.BuildNames(builder);
			perlinWormCaveTypes = perlinWormCavesProfile.BuildTypes(builder);

			builder.file = "RIVERS";
			riversProfile = riversFile;
			riverNames = riversFile.BuildNames(builder);
			riverTypes = riversFile.BuildTypes(builder);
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

		// Jobs can't take empty buffers, so there is always at least one entry
		if(spaghettiList.Count == 0)
			spaghettiList.Add(new NoiseCaveSpaghettiData());
		noiseCaveSpaghetti = new NativeArray<NoiseCaveSpaghettiData>(spaghettiList.ToArray(), Allocator.Persistent);

		if(perlinWormCaveTypes.Length == 0)
			perlinWormCaves = new NativeArray<PerlinWormCaveData>(1, Allocator.Persistent);
		else
			perlinWormCaves = new NativeArray<PerlinWormCaveData>(perlinWormCaveTypes, Allocator.Persistent);

		isLoaded = true;

		return true;
	}

	public static GenerationProfile GetProfile(ChunkDepthID layer){return profiles[(int)layer];}
	public static LayerBlockData GetBlocks(ChunkDepthID layer){return blocks[(int)layer];}
	public static bool BlendsBiomeBorders(ChunkDepthID layer){return profiles[(int)layer].blendBiomeBorders;}

	// Called by the BiomeLoader once every type's reach is final
	public static void BuildRiverNatives(){
		if(riverTypes.Length == 0)
			rivers = new NativeArray<RiverTypeData>(1, Allocator.Persistent);
		else
			rivers = new NativeArray<RiverTypeData>(riverTypes, Allocator.Persistent);

		hasRiverNatives = true;
	}

	public static void Destroy(){
		if(hasRiverNatives){
			rivers.Dispose();
			hasRiverNatives = false;
		}

		if(!isLoaded)
			return;

		splines.Dispose();
		blockBuffer.Dispose();
		rocks.Dispose();
		noiseCaveSpaghetti.Dispose();
		perlinWormCaves.Dispose();
		isLoaded = false;
	}

	private static NoiseCaveData BuildNoiseCaves(NoiseCaveProfile profile, GenerationBuilder builder, List<NoiseCaveSpaghettiData> spaghettiList){
		if(profile == null){
			builder.Error("noiseCaves: section is missing");
			return new NoiseCaveData();
		}

		return profile.ToData(builder, spaghettiList);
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
