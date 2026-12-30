using System.Collections.Generic;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

/*
Loads the biome profiles registered in BIOME_LIST from "Resources/World Generation/Biomes/". A biome's code is its position in the list,
and chunks save and send it, so reordering the list changes the biome of existing chunks.
The server also builds the decoration rules of every biome for the decoration job, its foliage rules and registers the biome's structure groups
*/
public class BiomeLoader : BaseLoader{
	private static readonly string BIOME_RESPATH = "World Generation/Biomes/";
	private static readonly string BIOME_LIST_RESPATH = "World Generation/Biomes/BIOME_LIST";

	// Biome of chunks that weren't generated yet. It's the first biome of BIOME_LIST
	public static readonly byte DEFAULT_BIOME = 0;

	// Grass blade gradient of biomes without grassBaseColor or grassTipColor
	private static readonly Color DEFAULT_GRASS_BASE_COLOR = new Color(0.23f, 0.42f, 0.16f);
	private static readonly Color DEFAULT_GRASS_TIP_COLOR = new Color(0.55f, 0.75f, 0.33f);

	private static bool isClient;
	private static bool hasNativeData = false;
	private static List<Biome> biomes = new List<Biome>();
	private static Dictionary<string, byte> codenameToCode = new Dictionary<string, byte>(); // BIOME_LIST codename -> biome code
	private static List<Biome>[] biomesByLayer = new List<Biome>[4];

	// Decoration rules of every biome (see DecorationRule). biomeRules[code] is the (offset, count) of a biome's rules
	public static NativeArray<DecorationRule> rules;
	public static NativeArray<int2> biomeRules;
	public static NativeArray<ushort> ruleBlocks;

	// CAVE_COVER rules of every biome's caveDecoration, in rules too. biomeCaveRules[code] is the (offset, count) of a biome's cave rules (see DecorateCavesJob)
	public static NativeArray<int2> biomeCaveRules;
	private static bool[] caveRuleBiomes;       // Whether a biome has any cave rule

	// Layers and entries of the LAYERS_RANDOM rules, and the patch noise distribution that turns their noise into uniform rolls
	public static NativeArray<RandomLayer> randomLayers;
	public static NativeArray<RandomLayerEntry> randomEntries;
	public static NativeArray<float> patchDistribution;

	// Amount of every rock of ROCKS.json in every biome, indexed by biome*rocks + rock (see GenerateRocksJob)
	public static NativeArray<float> biomeRocks;

	// Plateau of every biome, indexed by its code (see SurfacePlateau)
	public static NativeArray<PlateauData> biomePlateaus;

	// Index in rules of the FLUID_FILL rule of every biome that fills its layer's fluid, or -1 without one, indexed by its code.
	// Fluid rims follow its level (see HellRim), and neighbouring chunks build its barrier
	public static NativeArray<int> fluidRules;
	private static int[] fluidRuleList;
	private static bool[] rimBiomes;            // Whether a biome has a FLUID_RIM rule

	// Shape and bed of every river type of RIVERS.json in every biome, the type's defaults with the biome's overrides, indexed by biome*riverTypes + type.
	// Their splines are in riverSplines. riverShapeList is the same shapes for the main thread, which blends them along the rivers (see WorldGenerator.ShapeRiverPlans)
	public static NativeArray<RiverShapeData> biomeRiverShapes;
	public static NativeArray<RiverBedData> biomeRiverBeds;
	public static NativeArray<RiverIceData> biomeRiverIce;			// Ice of every river type in every biome, biome*types + type (see CarveRiversJob.FreezeWater)
	public static NativeArray<float> riverSplines;
	private static RiverShapeData[] riverShapeList;
	// Lakes of every river type in every biome, indexed the same way. Only the main thread decides lakes (see WorldGenerator.DecideRiverLake)
	private static RiverLakeData[] riverLakeList;

	// Voxels in the "near" of any foliage rule (see FoliageGenerator.BuildNearMap)
	private static HashSet<ushort> nearVoxels = new HashSet<ushort>();

	public BiomeLoader(bool client){
		isClient = client;
	}

	public override bool Load(){
		bool failed = false;
		List<string> names = LoaderList.Parse(BIOME_LIST_RESPATH, "BIOME_LIST");
		List<DecorationRule> ruleList = new List<DecorationRule>();
		List<RandomLayer> layerList = new List<RandomLayer>();
		List<RandomLayerEntry> entryList = new List<RandomLayerEntry>();
		int2[] ranges = new int2[names.Count];
		int2[] caveRanges = new int2[names.Count];
		float[] rockAmounts = isClient ? null : new float[names.Count * WorldGenerationLoader.rocks.Length];
		PlateauData[] plateaus = isClient ? null : new PlateauData[names.Count];
		int riverTypeCount = isClient ? 0 : WorldGenerationLoader.riverTypes.Length;
		RiverShapeData[] riverShapes = isClient ? null : new RiverShapeData[math.max(1, names.Count * riverTypeCount)];
		RiverBedData[] riverBeds = isClient ? null : new RiverBedData[math.max(1, names.Count * riverTypeCount)];
		RiverLakeData[] riverLakes = isClient ? null : new RiverLakeData[math.max(1, names.Count * riverTypeCount)];
		RiverIceData[] riverIce = isClient ? null : new RiverIceData[math.max(1, names.Count * riverTypeCount)];
		float2[] riverExtents = isClient ? null : new float2[riverTypeCount];		// Widest half width and valley width (rivers and lakes) of every type
		GenerationBuilder builder = new GenerationBuilder();
		TextAsset textAsset;
		BiomeProfile profile;
		Biome biome;

		for(int i=0; i < biomesByLayer.Length; i++)
			biomesByLayer[i] = new List<Biome>();

		if(!isClient){
			fluidRuleList = new int[names.Count];
			rimBiomes = new bool[names.Count];
			caveRuleBiomes = new bool[names.Count];

			for(int i=0; i < names.Count; i++)
				fluidRuleList[i] = -1;
		}

		if(names.Count > byte.MaxValue+1){
			Debug.LogError($"BIOME_LIST has {names.Count} biomes, but chunks only store up to {byte.MaxValue+1}");
			Application.Quit();
			return false;
		}

		for(int i=0; i < names.Count; i++){
			builder.file = $"Biome {names[i]}";
			textAsset = Resources.Load<TextAsset>($"{BIOME_RESPATH}{names[i]}");

			if(textAsset == null){
				builder.Error($"has no JSON in Resources/{BIOME_RESPATH} and wasn't loaded");
				continue;
			}

			profile = JsonUtility.FromJson<BiomeProfile>(JsonFormatter.RemoveComments(textAsset.text));

			try{
				biome = BuildBiome(names[i], (byte)i, profile, builder);
				biomes.Add(biome);
				codenameToCode[names[i]] = (byte)i;
				biomesByLayer[(int)biome.layer].Add(biome);

				if(!isClient){
					ranges[i] = new int2(ruleList.Count, 0);
					BuildRules(biome, profile.decoration, ruleList, layerList, entryList, builder);
					ranges[i].y = ruleList.Count - ranges[i].x;
					ReadFluidRules(biome, ruleList, ranges[i], builder);
					caveRanges[i] = new int2(ruleList.Count, 0);
					BuildCaveRules(biome, profile.caveDecoration, ruleList, builder);
					caveRanges[i].y = ruleList.Count - caveRanges[i].x;
					caveRuleBiomes[i] = caveRanges[i].y > 0;
					BuildRocks(biome, profile.rocks, rockAmounts, builder);
					BuildOutcrops(biome, profile.outcrops, builder);
					BuildPerlinWormCaves(biome, profile.perlinWormCaves, builder);
					BuildRivers(biome, profile.rivers, riverShapes, riverBeds, riverLakes, riverIce, riverExtents, builder);
					BuildFoliage(biome, profile.foliage, builder);
					plateaus[i] = BuildPlateau(biome, profile.plateau, builder);
				}
			}
			catch(System.Exception e){
				builder.Error($"is missing a section or value: {e.Message}");
			}
		}

		for(int i=0; i < biomesByLayer.Length; i++){
			if(biomesByLayer[i].Count == 0){
				Debug.LogError($"BIOME_LIST has no biome for the {(ChunkDepthID)i} layer");
				failed = true;
			}
		}

		if(!isClient && !builder.failed)
			FinishRivers(plateaus, riverExtents, builder);

		if(failed || builder.failed){
			Application.Quit();
			return false;
		}

		if(!isClient){
			// Jobs can't take empty buffers, so there is always at least one rule, layer and entry
			if(ruleList.Count == 0)
				ruleList.Add(new DecorationRule());
			if(layerList.Count == 0)
				layerList.Add(new RandomLayer());
			if(entryList.Count == 0)
				entryList.Add(new RandomLayerEntry());

			rules = new NativeArray<DecorationRule>(ruleList.ToArray(), Allocator.Persistent);
			biomeRules = new NativeArray<int2>(ranges, Allocator.Persistent);
			biomeCaveRules = new NativeArray<int2>(caveRanges, Allocator.Persistent);
			ruleBlocks = builder.BuildBlocks();
			randomLayers = new NativeArray<RandomLayer>(layerList.ToArray(), Allocator.Persistent);
			randomEntries = new NativeArray<RandomLayerEntry>(entryList.ToArray(), Allocator.Persistent);
			patchDistribution = PatchNoiseDistribution.Build();
			biomeRocks = new NativeArray<float>(rockAmounts, Allocator.Persistent);
			biomePlateaus = new NativeArray<PlateauData>(plateaus, Allocator.Persistent);
			fluidRules = new NativeArray<int>(fluidRuleList, Allocator.Persistent);
			biomeRiverShapes = new NativeArray<RiverShapeData>(riverShapes, Allocator.Persistent);
			biomeRiverBeds = new NativeArray<RiverBedData>(riverBeds, Allocator.Persistent);
			biomeRiverIce = new NativeArray<RiverIceData>(riverIce, Allocator.Persistent);
			riverSplines = builder.BuildSplines();
			riverShapeList = riverShapes;
			riverLakeList = riverLakes;

			// Jobs can't take empty buffers
			if(riverSplines.Length == 0){
				riverSplines.Dispose();
				riverSplines = new NativeArray<float>(1, Allocator.Persistent);
			}

			hasNativeData = true;
		}

		return true;
	}

	public static int Count(){return biomes.Count;}
	public static bool HasCodename(string codename){return codenameToCode.ContainsKey(codename);}
	public static byte GetCode(string codename){return codenameToCode[codename];}
	public static Biome GetBiome(byte code){return biomes[code];}
	public static string GetName(byte code){return code < biomes.Count ? biomes[code].name : "Unknown";}
	// Its name in the player's language. Only the Client has the translations. The name itself also finds its music, so it's never translated
	public static string GetDisplayName(Biome biome){return Localization.GetOr("biome." + biome.codename + ".name", biome.name);}
	public static bool IsDamp(byte code){return code < biomes.Count && biomes[code].naturalDampness;}
	public static Pallete GetPalette(byte code){return code < biomes.Count ? biomes[code].palette : Pallete.BASIC;}

	// Biomes a new world can start in, in the order of BIOME_LIST (see SpawnFinder and CreateWorldMenu)
	public static List<Biome> GetStartingBiomes(){return biomes.FindAll(biome => biome.canStart);}

	// Gradient of the Foliage grass blades of a biome, from their root to their tip
	public static void GetGrassColors(byte code, out Color baseColor, out Color tipColor){
		Biome biome = code < biomes.Count ? biomes[code] : biomes[DEFAULT_BIOME];

		baseColor = biome.grassBaseColor;
		tipColor = biome.grassTipColor;
	}

	// Shape of a river type in a biome, for the main thread (see biomeRiverShapes). Server only
	public static RiverShapeData GetRiverShape(byte code, int type){return riverShapeList[code*WorldGenerationLoader.riverTypes.Length + type];}

	// Lakes of a river type whose lowest pivot is in a biome. Server only
	public static RiverLakeData GetRiverLake(byte code, int type){return riverLakeList[code*WorldGenerationLoader.riverTypes.Length + type];}

	// Server only (see fluidRules)
	public static bool HasFluidRim(byte code){return code < rimBiomes.Length && rimBiomes[code];}
	public static bool FillsFluid(byte code){return code < fluidRuleList.Length && fluidRuleList[code] >= 0;}
	public static bool HasCaveDecoration(byte code){return code < caveRuleBiomes.Length && caveRuleBiomes[code];}

	public static AmbientPreset GetAmbience(byte code){
		if(code < biomes.Count)
			return biomes[code].ambience;
		return biomes[DEFAULT_BIOME].ambience;
	}

	/*
	Picks the biome of a layer for the given values (Base, Erosion, Peaks and Valleys, Temperature and Humidity).
	Among the biomes with a climate box containing them, the box with the highest priority wins. If none contains them, the nearest box wins.
	Ties go to the lowest biome code
	*/
	public static byte SelectBiome(ChunkDepthID layer, float[] values){
		List<Biome> candidates = biomesByLayer[(int)layer];
		Biome best = null;
		int bestPriority = int.MinValue;
		float bestDistance = float.MaxValue;
		float distance;

		foreach(Biome b in candidates){
			foreach(ClimateBox box in b.climate){
				if(box.priority > bestPriority && box.Contains(values)){
					best = b;
					bestPriority = box.priority;
				}
			}
		}

		if(best != null)
			return best.code;

		foreach(Biome b in candidates){
			foreach(ClimateBox box in b.climate){
				distance = box.SquaredDistance(values);

				if(distance < bestDistance){
					best = b;
					bestDistance = distance;
				}
			}
		}

		return best.code;
	}

	public static void Destroy(){
		if(!hasNativeData)
			return;

		rules.Dispose();
		biomeRules.Dispose();
		biomeCaveRules.Dispose();
		ruleBlocks.Dispose();
		randomLayers.Dispose();
		randomEntries.Dispose();
		patchDistribution.Dispose();
		biomeRocks.Dispose();
		biomePlateaus.Dispose();
		fluidRules.Dispose();
		biomeRiverShapes.Dispose();
		biomeRiverBeds.Dispose();
		biomeRiverIce.Dispose();
		riverSplines.Dispose();
		hasNativeData = false;
	}

	private static Biome BuildBiome(string codename, byte code, BiomeProfile profile, GenerationBuilder builder){
		Biome biome = new Biome();
		ChunkDepthID layer;
		Pallete palette;

		biome.codename = codename;
		biome.code = code;
		biome.name = string.IsNullOrEmpty(profile.name) ? codename : profile.name;
		biome.naturalDampness = profile.naturalDampness;
		biome.ambienceName = profile.ambience;

		if(builder.ParseEnum(profile.layer, "layer", out layer))
			biome.layer = layer;

		biome.canStart = profile.startingBiome;

		if(biome.canStart && biome.layer != ChunkDepthID.SURFACE)
			builder.Error("startingBiome: players can only start in Surface biomes");

		if(builder.ParseEnum(profile.compressionPalette, "compressionPalette", out palette)){
			if(palette == Pallete.STRUCTUREBLOCKS || palette == Pallete.METADATA)
				builder.Error($"compressionPalette: {palette} is reserved for structures and metadata");
			biome.palette = palette;
		}

		biome.climate = BuildClimate(profile.climate, builder);
		biome.grassBaseColor = ParseColor(profile.grassBaseColor, DEFAULT_GRASS_BASE_COLOR, "grassBaseColor", builder);
		biome.grassTipColor = ParseColor(profile.grassTipColor, DEFAULT_GRASS_TIP_COLOR, "grassTipColor", builder);

		if(isClient){
			if(string.IsNullOrEmpty(profile.ambience) || !AmbientLoader.Has(profile.ambience))
				builder.Error($"ambience: '{profile.ambience}' isn't registered in AMBIENT_LIST");
			else
				biome.ambience = AmbientLoader.Get(profile.ambience);
		}
		else if(profile.structureGroups != null){
			foreach(string group in profile.structureGroups){
				if(!StructureLoader.HasStructureGroup(group))
					builder.Error($"structureGroups: '{group}' isn't a group of STRUCTUREGROUPS");
				else
					StructureLoader.GetStructureGroup(group).AddStructureGroup(biome, builder);
			}
		}

		return biome;
	}

	private static ClimateBox[] BuildClimate(ClimateBoxProfile[] boxes, GenerationBuilder builder){
		if(boxes == null || boxes.Length == 0){
			builder.Error("climate: needs at least one box");
			return new ClimateBox[0];
		}

		ClimateBox[] climate = new ClimateBox[boxes.Length];

		for(int i=0; i < boxes.Length; i++){
			climate[i] = new ClimateBox{
				min = new float[ClimateBox.DIMENSIONS],
				max = new float[ClimateBox.DIMENSIONS],
				priority = boxes[i].priority
			};

			ReadRange(boxes[i].baseNoise, 0, ref climate[i], $"climate[{i}].baseNoise", builder);
			ReadRange(boxes[i].erosion, 1, ref climate[i], $"climate[{i}].erosion", builder);
			ReadRange(boxes[i].peaksValleys, 2, ref climate[i], $"climate[{i}].peaksValleys", builder);
			ReadRange(boxes[i].temperature, 3, ref climate[i], $"climate[{i}].temperature", builder);
			ReadRange(boxes[i].humidity, 4, ref climate[i], $"climate[{i}].humidity", builder);
		}

		return climate;
	}

	// Missing ranges cover the whole [-1, 1]
	private static void ReadRange(float[] range, int dimension, ref ClimateBox box, string field, GenerationBuilder builder){
		if(range == null || range.Length == 0){
			box.min[dimension] = -1f;
			box.max[dimension] = 1f;
			return;
		}

		if(range.Length != 2 || range[0] >= range[1]){
			builder.Error($"{field}: needs [min, max] with min below max");
			return;
		}

		box.min[dimension] = range[0];
		box.max[dimension] = range[1];
	}

	// Rocks that aren't listed keep an amount of 0
	// Biomes without a plateau section, or with a height of 0, keep their peaks
	private static PlateauData BuildPlateau(Biome biome, PlateauProfile profile, GenerationBuilder builder){
		if(profile == null || profile.height == 0f)
			return new PlateauData();

		if(biome.layer != ChunkDepthID.SURFACE){
			builder.Error("plateau: only Surface biomes have plateaus");
			return new PlateauData();
		}

		int seaLevel = WorldGenerationLoader.surface.seaLevel;
		float maxHeight = WorldGenerationLoader.surface.maxHeight;

		if(profile.height <= seaLevel+1 || profile.height >= maxHeight)
			builder.Error($"plateau.height: must be above {seaLevel+1}, just over the sea level, and below {maxHeight}, the highest ground");
		if(profile.ease < 0f)
			builder.Error("plateau.ease: can't be negative");
		else if(profile.height - profile.ease <= seaLevel)
			builder.Error($"plateau.ease: the easing would start below the sea level ({seaLevel}). Lower it below {profile.height - seaLevel}");

		return new PlateauData{enabled = true, height = profile.height, ease = profile.ease};
	}

	private static void BuildRocks(Biome biome, BiomeRockProfile[] profiles, float[] amounts, GenerationBuilder builder){
		if(profiles == null || profiles.Length == 0)
			return;

		if(biome.layer != ChunkDepthID.SURFACE && biome.layer != ChunkDepthID.UNDERGROUND){
			builder.Error("rocks: only Surface and Underground biomes have rock deposits");
			return;
		}

		NativeArray<RockData> rocks = WorldGenerationLoader.rocks;
		float total = 0f;
		ushort block;
		int rock;

		for(int i=0; i < profiles.Length; i++){
			block = builder.Block(profiles[i].block, $"rocks[{i}].block");
			rock = -1;

			for(int r=0; r < rocks.Length; r++){
				if(rocks[r].block == block)
					rock = r;
			}

			if(rock < 0){
				builder.Error($"rocks[{i}].block: '{profiles[i].block}' isn't a rock of Generation/ROCKS");
				continue;
			}
			if(profiles[i].amount < 0f)
				builder.Error($"rocks[{i}].amount: can't be negative");

			amounts[biome.code*rocks.Length + rock] = profiles[i].amount;
			total += profiles[i].amount;
		}

		// Tolerates the rounding of amounts that add up to exactly the limit
		if(total > RockNoiseDistribution.MAX_SHARE + 0.0001f)
			builder.Error($"rocks: amounts add up to {total}, but rocks can only replace up to {RockNoiseDistribution.MAX_SHARE} of the stone");
	}

	// Outcrops that aren't listed keep a chance of 0
	private static void BuildOutcrops(Biome biome, BiomeOutcropProfile[] profiles, GenerationBuilder builder){
		if(profiles == null || profiles.Length == 0)
			return;

		if(biome.layer != ChunkDepthID.SURFACE){
			builder.Error("outcrops: only Surface biomes have outcrops");
			return;
		}

		float[] chances = new float[WorldGenerationLoader.outcrops.Length];
		int outcrop;

		for(int i=0; i < profiles.Length; i++){
			outcrop = System.Array.IndexOf(WorldGenerationLoader.outcropNames, profiles[i].outcrop);

			if(outcrop < 0){
				builder.Error($"outcrops[{i}].outcrop: '{profiles[i].outcrop}' isn't an outcrop of Generation/OUTCROPS");
				continue;
			}
			// Each outcrop rolls on its own grid, so the chances of a biome don't share a total
			if(profiles[i].chance < 0f || profiles[i].chance > 1f)
				builder.Error($"outcrops[{i}].chance: must be from 0 to 1");

			chances[outcrop] = profiles[i].chance;
		}

		biome.outcropChances = chances;
	}

	// PerlinWormCave types that aren't listed keep a chance of 0. A worm rolls the chance of the biome at its start, so a type is listed in the biomes of its start layer
	private static void BuildPerlinWormCaves(Biome biome, BiomePerlinWormCaveProfile[] profiles, GenerationBuilder builder){
		if(profiles == null || profiles.Length == 0)
			return;

		float[] chances = new float[WorldGenerationLoader.perlinWormCaveTypes.Length];
		int type;

		for(int i=0; i < profiles.Length; i++){
			type = System.Array.IndexOf(WorldGenerationLoader.perlinWormCaveNames, profiles[i].type);

			if(type < 0){
				builder.Error($"perlinWormCaves[{i}].type: '{profiles[i].type}' isn't a type of Generation/PERLIN_WORM_CAVES");
				continue;
			}
			if(WorldGenerationLoader.perlinWormCaveTypes[type].layer != biome.layer){
				builder.Error($"perlinWormCaves[{i}].type: '{profiles[i].type}' starts in the {WorldGenerationLoader.perlinWormCaveTypes[type].layer} layer, not in this biome's {biome.layer} layer");
				continue;
			}
			// Each type rolls on its own grid, so the chances of a biome don't share a total
			if(profiles[i].chance < 0f || profiles[i].chance > 1f)
				builder.Error($"perlinWormCaves[{i}].chance: must be from 0 to 1");

			chances[type] = profiles[i].chance;
		}

		biome.perlinWormCaveChances = chances;
	}

	/*
	Shape, bed and lakes of every river type in the biome: the type's defaults, with the overrides of the biome's entry of that type merged over them field by field.
	Every biome gets them, even without an entry, since rivers that start elsewhere still flow through it. Types without an entry keep a chance of 0.
	A source rolls the chances of the biome at its start, so a type is listed in the biomes of its layer
	*/
	private static void BuildRivers(Biome biome, BiomeRiverProfile[] profiles, RiverShapeData[] shapes, RiverBedData[] beds, RiverLakeData[] lakes, RiverIceData[] ices, float2[] extents, GenerationBuilder builder){
		RiverTypeData[] types = WorldGenerationLoader.riverTypes;
		RiverTypeProfile[] typeProfiles = WorldGenerationLoader.riversProfile.rivers;
		int[] entries = new int[types.Length];
		RiverShapeProfile shape;
		RiverBedProfile bed;
		RiverLakeProfile lake;
		RiverIceProfile ice;
		string field;
		int type;
		int index;

		for(int t=0; t < types.Length; t++)
			entries[t] = -1;

		if(profiles != null && profiles.Length > 0){
			if(biome.layer != ChunkDepthID.SURFACE){
				builder.Error("rivers: only Surface biomes have rivers for now");
				return;
			}

			biome.riverChances = new float[types.Length];
			biome.springChances = new float[types.Length];
			biome.gorgeChances = new float[types.Length];
			biome.lakeChances = new float[types.Length];
			biome.outletChances = new float[types.Length];

			for(int i=0; i < profiles.Length; i++){
				type = System.Array.IndexOf(WorldGenerationLoader.riverNames, profiles[i].type);

				if(type < 0){
					builder.Error($"rivers[{i}].type: '{profiles[i].type}' isn't a type of Generation/RIVERS");
					continue;
				}
				if(types[type].layer != biome.layer){
					builder.Error($"rivers[{i}].type: '{profiles[i].type}' runs in the {types[type].layer} layer, not in this biome's {biome.layer} layer");
					continue;
				}
				if(entries[type] >= 0){
					builder.Error($"rivers[{i}].type: '{profiles[i].type}' is listed more than once");
					continue;
				}
				// Each type rolls on its own grid, so the chances of a biome don't share a total
				if(profiles[i].chance < 0f || profiles[i].chance > 1f)
					builder.Error($"rivers[{i}].chance: must be from 0 to 1");
				if(profiles[i].springChance < 0f || profiles[i].gorgeChance < 0f || profiles[i].springChance + profiles[i].gorgeChance > 1f)
					builder.Error($"rivers[{i}]: 'springChance' and 'gorgeChance' can't be negative and must add up to at most 1");
				if(profiles[i].lakeChance < 0f || profiles[i].lakeChance > 1f)
					builder.Error($"rivers[{i}].lakeChance: must be from 0 to 1");
				if(profiles[i].outletChance < 0f || profiles[i].outletChance > 1f)
					builder.Error($"rivers[{i}].outletChance: must be from 0 to 1");
				if(profiles[i].lakeChance > 0f && types[type].lakeMaxPerRiver == 0)
					builder.Error($"rivers[{i}].lakeChance: '{profiles[i].type}' has lakes turned off (lakes.maxPerRiver is 0)");

				entries[type] = i;
				biome.riverChances[type] = profiles[i].chance;
				biome.springChances[type] = profiles[i].springChance;
				biome.gorgeChances[type] = profiles[i].gorgeChance;
				biome.lakeChances[type] = profiles[i].lakeChance;
				biome.outletChances[type] = profiles[i].outletChance;
			}
		}

		for(int t=0; t < types.Length; t++){
			index = biome.code*types.Length + t;
			shape = typeProfiles[t].shape;
			bed = typeProfiles[t].bed;
			lake = typeProfiles[t].lakes;
			ice = typeProfiles[t].ice;
			field = $"(defaults of river type '{WorldGenerationLoader.riverNames[t]}')";

			if(entries[t] >= 0){
				field = $"rivers[{entries[t]}]";

				// JsonUtility creates the sections a JSON leaves out, with every field unset
				if(profiles[entries[t]].shape != null)
					shape = profiles[entries[t]].shape.Merge(shape);
				if(profiles[entries[t]].bed != null)
					bed = profiles[entries[t]].bed.Merge(bed);
				if(profiles[entries[t]].lake != null && lake != null)
					lake = profiles[entries[t]].lake.Merge(lake);
				if(profiles[entries[t]].ice != null && ice != null)
					ice = profiles[entries[t]].ice.Merge(ice);
			}

			shapes[index] = shape.ToData(builder, $"{field}.shape");
			beds[index] = bed.ToData(builder, $"{field}.bed", WorldGenerationLoader.surfaceFluidFloor.floorBlock);

			// A missing "lakes" or "ice" was already reported by the type
			if(lake != null)
				lakes[index] = lake.ToData(builder, $"{field}.lake");
			if(ice != null)
				ices[index] = ice.ToData(builder, $"{field}.ice");

			if(lakes[index].area.x > types[t].lakeMaxPivots*types[t].lakeMaxPivots*16f)
				builder.Error($"{field}.lake.area: no lake of '{WorldGenerationLoader.riverNames[t]}' can be that big, since lakes.maxSize is {types[t].lakeMaxPivots*4}");

			if(biome.layer == types[t].layer)
				extents[t] = math.max(extents[t], new float2(shapes[index].width.y*0.5f + shapes[index].shoreWander, math.max(shapes[index].valleyWidth, lakes[index].valleyWidth)));
		}
	}

	/*
	Finishes every river type once all biomes are known: its widest shape, which sets its reach, and its highest surface, which keeps every river below the
	easing of every plateau. Plateaus only lower the ground above their easing, so rivers can then ignore them (see WorldGenerator.CreateRiverSite)
	*/
	private static void FinishRivers(PlateauData[] plateaus, float2[] extents, GenerationBuilder builder){
		RiverTypeData[] types = WorldGenerationLoader.riverTypes;
		int maxSurface = (int)WorldGenerationLoader.surface.maxHeight - 2;

		for(int i=0; i < plateaus.Length; i++){
			if(plateaus[i].enabled)
				maxSurface = math.min(maxSurface, (int)math.floor(plateaus[i].height - plateaus[i].ease) - 2);
		}

		builder.file = "RIVERS";

		for(int t=0; t < types.Length; t++){
			types[t].maxHalfWidth = extents[t].x;
			types[t].maxValleyWidth = extents[t].y;
			types[t].maxSurface = maxSurface;

			if(maxSurface <= types[t].endLevel)
				builder.Error($"rivers[{t}]: the plateaus of the biomes leave no room for rivers above their endLevel ({types[t].endLevel})");

			RiverTypeProfile.FinishReach(ref types[t], $"rivers[{t}]", builder);
		}

		if(!builder.failed)
			WorldGenerationLoader.BuildRiverNatives();
	}

	// Whether a voxel is in the "near" of any foliage rule (see FoliageGenerator.BuildNearMap). Server only
	public static bool IsNearVoxel(ushort voxel){return nearVoxels.Contains(voxel);}
	public static bool HasNearVoxels(){return nearVoxels.Count > 0;}

	// Biomes without foliage rules keep a null list (see FoliageRule)
	private static void BuildFoliage(Biome biome, FoliageRuleProfile[] profiles, GenerationBuilder builder){
		if(profiles == null || profiles.Length == 0)
			return;

		FoliageRule[] rules = new FoliageRule[profiles.Length];
		FoliageRuleProfile p;
		FoliageRule rule;
		string field;

		for(int i=0; i < profiles.Length; i++){
			p = profiles[i];
			field = $"foliage[{i}]";
			rule = new FoliageRule();
			rule.index = i;
			rule.block = builder.Block(p.block, $"{field}.block");

			if(p.on == null || p.on.Length == 0){
				builder.Error($"{field}.on: needs at least one voxel to grow on");
				rule.growsOn = new ushort[0];
			}
			else{
				rule.growsOn = new ushort[p.on.Length];

				for(int j=0; j < p.on.Length; j++)
					rule.growsOn[j] = builder.Block(p.on[j], $"{field}.on[{j}]");
			}

			// Missing or empty lists grow anywhere
			if(p.under != null && p.under.Length > 0){
				rule.under = new ushort[p.under.Length];

				for(int j=0; j < p.under.Length; j++)
					rule.under[j] = builder.Block(p.under[j], $"{field}.under[{j}]");
			}

			if(p.near != null && p.near.Length > 0){
				rule.near = new ushort[p.near.Length];
				rule.nearDistance = p.nearDistance;

				for(int j=0; j < p.near.Length; j++){
					rule.near[j] = builder.Block(p.near[j], $"{field}.near[{j}]");
					nearVoxels.Add(rule.near[j]);
				}

				if(biome.layer != ChunkDepthID.SURFACE)
					builder.Error($"{field}.near: only works in Surface biomes. Use \"on\" for the floors of the other layers");
				if(p.nearDistance < 1 || p.nearDistance > FoliageRule.MAX_NEAR_DISTANCE)
					builder.Error($"{field}.nearDistance: must be from 1 to {FoliageRule.MAX_NEAR_DISTANCE}");
			}

			if(p.density <= 0f || p.density > 1f)
				builder.Error($"{field}.density: must be above 0 and at most 1");

			rule.density = p.density;
			rules[i] = rule;
		}

		biome.foliage = rules;
	}

	private static void BuildRules(Biome biome, DecorationRuleProfile[] profiles, List<DecorationRule> ruleList, List<RandomLayer> layerList, List<RandomLayerEntry> entryList, GenerationBuilder builder){
		if(profiles == null)
			return;

		DecorationRule rule;
		DecorationRuleProfile p;
		string field;
		bool hasRim = false;
		bool hasBarrier = false;

		for(int i=0; i < profiles.Length; i++){
			p = profiles[i];
			field = $"decoration[{i}]";
			rule = new DecorationRule();

			if(!builder.ParseEnum(p.type, $"{field}.type", out rule.type))
				continue;

			BuildPatch(p.patch, p.patchStep, p.patchYStep, ref rule, field, builder);

			if(string.IsNullOrEmpty(p.where))
				rule.where = DecorationWhere.ANY;
			else
				builder.ParseEnum(p.where, $"{field}.where", out rule.where);

			if(rule.where != DecorationWhere.ANY && biome.layer != ChunkDepthID.SURFACE)
				builder.Error($"{field}.where: only Surface biomes can limit rules by the sea or by height");

			if(rule.where == DecorationWhere.ABOVE_HEIGHT){
				if(p.height <= 0 || p.height >= Chunk.chunkDepth)
					builder.Error($"{field}.height: ABOVE_HEIGHT needs a height within the chunk (1 to {Chunk.chunkDepth-1})");
				rule.whereHeight = p.height;
			}
			else if(p.height != 0)
				builder.Error($"{field}.height: only used with \"where\": \"ABOVE_HEIGHT\"");

			if(p.maxDepth != -1 && rule.type != DecorationRuleType.REPLACE)
				builder.Error($"{field}.maxDepth: only REPLACE rules have a depth limit");

			if(rule.type != DecorationRuleType.FLUID_RIM && ((p.width != null && p.width.Length > 0) || p.above != 0 || p.below != 0))
				builder.Error($"{field}: 'width', 'above' and 'below' are only used by FLUID_RIM rules");

			if(rule.type != DecorationRuleType.FLUID_FILL && !string.IsNullOrEmpty(p.barrier))
				builder.Error($"{field}.barrier: only used by FLUID_FILL rules. FLUID_BARRIER rules use 'block'");
			if(rule.type != DecorationRuleType.FLUID_FILL && rule.type != DecorationRuleType.FLUID_BARRIER && p.barrierWidth != null && p.barrierWidth.Length > 0)
				builder.Error($"{field}.barrierWidth: only used by FLUID_FILL and FLUID_BARRIER rules");

			switch(rule.type){
				case DecorationRuleType.LAYERS:
				case DecorationRuleType.CEILING_LAYERS:
					if(rule.type == DecorationRuleType.CEILING_LAYERS && biome.layer != ChunkDepthID.HELL)
						builder.Error($"{field}.type: only Hell biomes have a ceiling");

					if(p.layers == null || p.layers.Length == 0){
						builder.Error($"{field}.layers: needs at least one layer");
						break;
					}

					rule.blockOffset = builder.BlockCount();
					rule.skipFluid = p.skipFluid;

					for(int l=0; l < p.layers.Length; l++){
						if(p.layers[l].blocks != null && p.layers[l].blocks.Length > 0)
							builder.Error($"{field}.layers[{l}].blocks: only LAYERS_RANDOM layers have a list of blocks. Use 'block'");

						ushort block = builder.Block(p.layers[l].block, $"{field}.layers[{l}].block");

						if(p.layers[l].depth <= 0)
							builder.Error($"{field}.layers[{l}].depth: must be at least 1");

						for(int d=0; d < p.layers[l].depth; d++)
							builder.AddBlock(block);
					}

					rule.blockCount = builder.BlockCount() - rule.blockOffset;
					break;

				case DecorationRuleType.SEA_SURFACE:
					if(biome.layer != ChunkDepthID.SURFACE)
						builder.Error($"{field}.type: only Surface biomes have a sea level");
					rule.block = builder.Block(p.block, $"{field}.block");
					break;

				case DecorationRuleType.REPLACE:
					if(p.replace == null || p.replace.Length == 0)
						builder.Error($"{field}.replace: needs at least one voxel to replace");

					rule.blockOffset = builder.AddBlocks(p.replace, $"{field}.replace");
					rule.blockCount = p.replace == null ? 0 : p.replace.Length;
					rule.block = builder.Block(p.block, $"{field}.block");
					rule.exposedOnly = p.exposedOnly;
					rule.maxDepth = p.maxDepth;

					if(p.maxDepth < -1)
						builder.Error($"{field}.maxDepth: must be at least 0, or -1 for no limit");
					break;

				case DecorationRuleType.FLUID_FILL:
					rule.block = builder.Block(p.block, $"{field}.block");
					builder.ParseEnum(p.fillMode, $"{field}.fillMode", out rule.fillMode);
					rule.level = p.level;
					rule.onlyAtBorders = p.onlyAtBorders;

					if(p.level < 0 || p.level >= Chunk.chunkDepth)
						builder.Error($"{field}.level: must be within the chunk (0 to {Chunk.chunkDepth-1})");

					if(!string.IsNullOrEmpty(p.barrier) || (p.barrierWidth != null && p.barrierWidth.Length > 0))
						BuildFluidBarrier(biome, p, ref rule, field, builder);
					break;

				case DecorationRuleType.LAYERS_RANDOM:
					BuildRandomLayers(p, ref rule, field, layerList, entryList, builder);
					break;

				case DecorationRuleType.FLUID_RIM:
					if(hasRim)
						builder.Error($"{field}.type: a biome has at most one FLUID_RIM rule");
					hasRim = true;

					BuildFluidRim(biome, p, ref rule, field, builder);
					break;

				case DecorationRuleType.CAVE_COVER:
					builder.Error($"{field}.type: CAVE_COVER rules go in the biome's caveDecoration, which runs after the caves are dug");
					break;

				case DecorationRuleType.FLUID_BARRIER:
					if(hasBarrier)
						builder.Error($"{field}.type: a biome has at most one FLUID_BARRIER rule");
					hasBarrier = true;

					rule.barrierBlock = builder.Block(p.block, $"{field}.block");
					BuildBarrierWidth(p, ref rule, field, builder);
					break;
			}

			ruleList.Add(rule);
		}
	}

	// Voxels near the layer's fluid become the rim block. The reach of each voxel is picked between the width range with the patch noise (see HellRim)
	// Patch condition of a rule: it only applies where the patch noise is within [min, max]. Without a patch it always applies
	private static void BuildPatch(float[] patch, float patchStep, float patchYStep, ref DecorationRule rule, string field, GenerationBuilder builder){
		if(patch == null || patch.Length == 0){
			rule.patchMin = float.MinValue;
			rule.patchMax = float.MaxValue;
		}
		else if(patch.Length != 2 || patch[0] > patch[1] || patchStep <= 0f){
			builder.Error($"{field}.patch: needs [min, max] with min not above max, and a positive 'patchStep'");
		}
		else{
			rule.hasPatch = true;
			rule.patchMin = patch[0];
			rule.patchMax = patch[1];
			rule.patchStep = patchStep;
			rule.patchYStep = patchYStep;
		}
	}

	/*
	CAVE_COVER rules of a biome's caveDecoration (see DecorateCavesJob). They run after the caves are dug, on the voxels that touch cave air,
	so they can cover floors, walls and ceilings of the caves of any layer that has them
	*/
	private static void BuildCaveRules(Biome biome, CaveDecorationRuleProfile[] profiles, List<DecorationRule> ruleList, GenerationBuilder builder){
		if(profiles == null || profiles.Length == 0)
			return;

		if(biome.layer == ChunkDepthID.CORE){
			builder.Error("caveDecoration: the Core has no caves");
			return;
		}

		DecorationRule rule;
		CaveDecorationRuleProfile p;
		CaveFace face;
		string field;

		for(int i=0; i < profiles.Length; i++){
			p = profiles[i];
			field = $"caveDecoration[{i}]";
			rule = new DecorationRule();
			rule.type = DecorationRuleType.CAVE_COVER;
			rule.where = DecorationWhere.ANY;
			rule.maxDepth = -1;

			BuildPatch(p.patch, p.patchStep, p.patchYStep, ref rule, field, builder);
			WarnIfOnLattice(p.patchStep, $"{field}.patchStep", builder);
			WarnIfOnLattice(p.patchYStep, $"{field}.patchYStep", builder);

			if(p.faces == null || p.faces.Length == 0)
				builder.Error($"{field}.faces: needs at least one of FLOOR, CEILING or WALL");
			else{
				for(int f=0; f < p.faces.Length; f++){
					if(builder.ParseEnum(p.faces[f], $"{field}.faces[{f}]", out face))
						rule.caveFaces |= (byte)face;
				}
			}

			if(p.replace == null || p.replace.Length == 0)
				builder.Error($"{field}.replace: needs at least one voxel to replace");

			rule.blockOffset = builder.AddBlocks(p.replace, $"{field}.replace");
			rule.blockCount = p.replace == null ? 0 : p.replace.Length;
			rule.block = builder.Block(p.block, $"{field}.block");

			if(p.depth < 1 || p.depth > DecorateCavesJob.MAX_DEPTH)
				builder.Error($"{field}.depth: must be from 1 to {DecorateCavesJob.MAX_DEPTH}");
			rule.caveDepth = math.clamp(p.depth, 1, DecorateCavesJob.MAX_DEPTH);

			ruleList.Add(rule);
		}
	}

	private static void BuildFluidRim(Biome biome, DecorationRuleProfile p, ref DecorationRule rule, string field, GenerationBuilder builder){
		if(biome.layer != ChunkDepthID.HELL)
			builder.Error($"{field}.type: only Hell biomes have rims around their fluid");

		if(p.replace == null || p.replace.Length == 0)
			builder.Error($"{field}.replace: needs at least one voxel that can become the rim");

		rule.blockOffset = builder.AddBlocks(p.replace, $"{field}.replace");
		rule.blockCount = p.replace == null ? 0 : p.replace.Length;
		rule.block = builder.Block(p.block, $"{field}.block");
		rule.rimAbove = p.above;
		rule.rimBelow = p.below;

		if(p.above < 0)
			builder.Error($"{field}.above: can't be negative");
		if(p.below < 0)
			builder.Error($"{field}.below: can't be negative");

		if(p.width == null || p.width.Length != 2 || p.width[0] < 1f || p.width[0] > p.width[1] || p.width[1] > HellRim.MAX_WIDTH){
			builder.Error($"{field}.width: needs [min, max] with 1 <= min <= max <= {HellRim.MAX_WIDTH}");
			return;
		}

		rule.rimMinWidth = p.width[0];
		rule.rimMaxWidth = p.width[1];

		if(p.width[0] == p.width[1])
			return;

		// The reach noise uses the patch steps, like the picks of LAYERS_RANDOM
		if(p.patchStep <= 0f){
			builder.Error($"{field}.patchStep: needs a positive frequency for the noise that picks the reach of each voxel, since the width is a range");
			return;
		}
		if(p.patchYStep < 0f)
			builder.Error($"{field}.patchYStep: can't be negative (0 picks the same reach at every height)");

		WarnIfOnLattice(p.patchStep, $"{field}.patchStep", builder);
		WarnIfOnLattice(p.patchYStep, $"{field}.patchYStep", builder);

		rule.patchStep = p.patchStep;
		rule.patchYStep = p.patchYStep;
	}

	/*
	Neighbouring chunks that don't fill the fluid as high seal their air near the border with the barrier block, below the level (see DecorateChunkJob).
	They read the rule through fluidRules, so it must be the fill that fluidRules picks: an ALL_AIR fill of the layer's fluid without onlyAtBorders
	*/
	private static void BuildFluidBarrier(Biome biome, DecorationRuleProfile p, ref DecorationRule rule, string field, GenerationBuilder builder){
		if(rule.fillMode != FluidFillMode.ALL_AIR)
			builder.Error($"{field}.barrier: only ALL_AIR fills have barriers. To wall a biome off from a FROM_FLOOR fluid, give that biome a FLUID_BARRIER rule");
		if(rule.block != WorldGenerationLoader.GetBlocks(biome.layer).fluid)
			builder.Error($"{field}.barrier: only fills of the layer's fluid have barriers");
		if(rule.onlyAtBorders)
			builder.Error($"{field}.barrier: fills with onlyAtBorders can't have barriers, since neighbouring chunks couldn't tell whether the fill happens");

		rule.barrierBlock = builder.Block(p.barrier, $"{field}.barrier");
		BuildBarrierWidth(p, ref rule, field, builder);
	}

	// Reach of a barrier from the border, shared by the barriers of FLUID_FILL and FLUID_BARRIER rules
	private static void BuildBarrierWidth(DecorationRuleProfile p, ref DecorationRule rule, string field, GenerationBuilder builder){
		if(p.barrierWidth == null || p.barrierWidth.Length != 2 || p.barrierWidth[0] < 1f || p.barrierWidth[0] > p.barrierWidth[1] || p.barrierWidth[1] > Chunk.chunkWidth){
			builder.Error($"{field}.barrierWidth: needs [min, max] with 1 <= min <= max <= {Chunk.chunkWidth}");
			return;
		}

		rule.barrierMinWidth = p.barrierWidth[0];
		rule.barrierMaxWidth = p.barrierWidth[1];

		if(p.barrierWidth[0] == p.barrierWidth[1])
			return;

		// The width noise uses the patch steps, like the reach of FLUID_RIM
		if(p.patchStep <= 0f){
			builder.Error($"{field}.patchStep: needs a positive frequency for the noise that picks the width of each barrier voxel, since barrierWidth is a range");
			return;
		}
		if(p.patchYStep < 0f)
			builder.Error($"{field}.patchYStep: can't be negative (0 picks the same width at every height)");

		WarnIfOnLattice(p.patchStep, $"{field}.patchStep", builder);
		WarnIfOnLattice(p.patchYStep, $"{field}.patchYStep", builder);

		rule.patchStep = p.patchStep;
		rule.patchYStep = p.patchYStep;
	}

	/*
	The biome's FLUID_FILL rule that fills its layer's fluid, and whether it has a FLUID_RIM rule.
	Fills with onlyAtBorders are ignored, since whether a neighbouring chunk fills its fluid would then depend on chunks a chunk doesn't know.
	Only the picked fill can have a barrier, since neighbouring chunks never see the others
	*/
	private static void ReadFluidRules(Biome biome, List<DecorationRule> ruleList, int2 range, GenerationBuilder builder){
		ushort fluid = WorldGenerationLoader.GetBlocks(biome.layer).fluid;
		DecorationRule rule;

		for(int i=range.x; i < range.x+range.y; i++){
			rule = ruleList[i];

			if(rule.type == DecorationRuleType.FLUID_RIM)
				rimBiomes[biome.code] = true;
			else if(rule.type == DecorationRuleType.FLUID_FILL && rule.block == fluid && !rule.onlyAtBorders && fluidRuleList[biome.code] < 0)
				fluidRuleList[biome.code] = i;
			else if(rule.type == DecorationRuleType.FLUID_FILL && rule.barrierBlock != 0)
				builder.Error($"decoration[{i-range.x}].barrier: only the first fill of the layer's fluid can have a barrier");
		}
	}

	// Each layer becomes a RandomLayer, and its blocks become entries with cumulative thresholds normalized to 1
	private static void BuildRandomLayers(DecorationRuleProfile p, ref DecorationRule rule, string field, List<RandomLayer> layerList, List<RandomLayerEntry> entryList, GenerationBuilder builder){
		if(p.layers == null || p.layers.Length == 0){
			builder.Error($"{field}.layers: needs at least one layer");
			return;
		}
		if(p.patchStep <= 0f){
			builder.Error($"{field}.patchStep: needs a positive frequency for the patch noise that picks the blocks");
			return;
		}
		if(p.patchYStep < 0f)
			builder.Error($"{field}.patchYStep: can't be negative (0 picks the same way at every depth)");

		WarnIfOnLattice(p.patchStep, $"{field}.patchStep", builder);
		WarnIfOnLattice(p.patchYStep, $"{field}.patchYStep", builder);

		rule.blockOffset = layerList.Count;
		rule.blockCount = p.layers.Length;
		rule.skipFluid = p.skipFluid;
		rule.patchStep = p.patchStep;
		rule.patchYStep = p.patchYStep;

		for(int l=0; l < p.layers.Length; l++){
			DecorationLayerProfile layer = p.layers[l];
			string layerField = $"{field}.layers[{l}]";
			RandomLayer randomLayer = new RandomLayer{depth = layer.depth, entryOffset = entryList.Count, entryCount = 0};
			float total = 0f;

			if(layer.depth <= 0)
				builder.Error($"{layerField}.depth: must be at least 1");
			if(!string.IsNullOrEmpty(layer.block))
				builder.Error($"{layerField}.block: LAYERS_RANDOM layers list their voxels in 'blocks'. A fixed layer is one block with chance 1");
			if(layer.blocks == null || layer.blocks.Length == 0){
				builder.Error($"{layerField}.blocks: needs at least one block");
				layerList.Add(randomLayer);
				continue;
			}

			for(int b=0; b < layer.blocks.Length; b++){
				if(layer.blocks[b].chance <= 0f)
					builder.Error($"{layerField}.blocks[{b}].chance: must be above 0");
				else
					total += layer.blocks[b].chance;
			}

			float cumulative = 0f;

			for(int b=0; b < layer.blocks.Length; b++){
				if(layer.blocks[b].chance > 0f)
					cumulative += layer.blocks[b].chance;

				entryList.Add(new RandomLayerEntry{
					block = builder.Block(layer.blocks[b].block, $"{layerField}.blocks[{b}].block"),
					threshold = total > 0f ? cumulative / total : 0f
				});
			}

			// Rounding must never leave a roll of 1 without a block
			RandomLayerEntry last = entryList[entryList.Count-1];
			last.threshold = 1f;
			entryList[entryList.Count-1] = last;

			randomLayer.entryCount = layer.blocks.Length;
			layerList.Add(randomLayer);
		}
	}

	// Parses an "#RRGGBB" color. A missing one gives the default
	private static Color ParseColor(string value, Color defaultColor, string field, GenerationBuilder builder){
		Color color;

		if(string.IsNullOrEmpty(value))
			return defaultColor;

		if(!ColorUtility.TryParseHtmlString(value, out color)){
			builder.Error($"{field}: '{value}' isn't a color like \"#5A8C2B\"");
			return defaultColor;
		}

		color.a = 1f;
		return color;
	}

	// A step that lands most coordinates on the same few spots of the noise lattice (like 1 or 0.5) samples the same few values, so the picks don't follow the chances
	private static void WarnIfOnLattice(float step, string field, GenerationBuilder builder){
		if(step <= 0f)
			return;

		int onLattice = 0;
		float position, distance;

		for(int i=1; i <= 1024; i++){
			position = i * step;
			distance = position - (float)System.Math.Round(position);

			if(distance > -0.02f && distance < 0.02f)
				onLattice++;
		}

		if(onLattice > 1024 * 0.15f)
			builder.Warning($"{field}: {step} makes {onLattice*100/1024}% of the voxels sample the same few spots of the noise lattice, so the picks won't follow the chances. Use an uneven value like 0.213");
	}
}
