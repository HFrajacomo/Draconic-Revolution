using System;
using Unity.Mathematics;

/*
Rivers: "Resources/World Generation/Generation/RIVERS.json". Paths that run downhill over the terrain, from a source above the sea down to it (see SimulateRiverPathsJob).
How often each type starts in a biome, and the shape and bed of its rivers there, are set by the "rivers" of the biome profiles (see BiomeRiverProfile).
The type's shape and bed are only defaults: BiomeLoader merges every biome's overrides over them, so the type's maxReach and pad are only final after the biomes load
*/
[Serializable]
public class RiversProfile{
	public RiverTypeProfile[] rivers;

	public string[] BuildNames(GenerationBuilder builder){
		if(this.rivers == null)
			return new string[0];

		string[] names = new string[this.rivers.Length];

		for(int i=0; i < this.rivers.Length; i++){
			if(string.IsNullOrEmpty(this.rivers[i].name))
				builder.Error($"rivers[{i}].name: a name is required");
			else if(Array.IndexOf(names, this.rivers[i].name) >= 0)
				builder.Error($"rivers[{i}].name: '{this.rivers[i].name}' is used by more than one type");

			names[i] = this.rivers[i].name;
		}

		return names;
	}

	public RiverTypeData[] BuildTypes(GenerationBuilder builder){
		if(this.rivers == null)
			return new RiverTypeData[0];

		RiverTypeData[] data = new RiverTypeData[this.rivers.Length];

		for(int i=0; i < this.rivers.Length; i++)
			data[i] = this.rivers[i].ToData(builder, $"rivers[{i}]");

		return data;
	}
}

// Spring tunnels: a flooded chamber inside the mountain and a closed tunnel out of it
[Serializable]
public class RiverTunnelProfile{
	public float[] headroom;
	public float roof;
	public float mouthLength;
	public float mouthRoof;
	public float mouthJitter;
	public float[] chamberRadius;
}

// Gorges: an open canyon down through the mountain
[Serializable]
public class RiverGorgeProfile{
	public float wallSlope;
}

// Mountain sources: sources high enough may start deep inside the mountain, as a spring tunnel or a gorge (see RiverSourceMode)
[Serializable]
public class RiverMountainProfile{
	public float minGround;
	public float[] depth;
	public RiverTunnelProfile tunnel;
	public RiverGorgeProfile gorge;
}

/*
Shape of the rivers. The type's shape needs every field, and a biome's shape only the fields it changes: JsonUtility keeps the initializers of the fields
the JSON leaves out, so NaN and empty arrays mark them, and Merge takes those fields from the type
*/
[Serializable]
public class RiverShapeProfile{
	public static readonly float MAX_WIDTH = 32f;
	public static readonly float MAX_DEPTH = 32f;
	public static readonly float MAX_VALLEY_WIDTH = 32f;
	public static readonly float MAX_BANK_HEIGHT = 8f;
	public static readonly float MAX_FILL_SLOPE = 4f;
	public static readonly float MAX_SHORE_WANDER = 4f;
	public static readonly float MAX_FALL_HEIGHT = 64f;

	public float[] width;
	public float widthStep = float.NaN;
	public SplineProfile widthByErosion;
	public float widthGrowth = float.NaN;
	public float[] depth;
	public float depthNoise = float.NaN;
	public float bankSlope = float.NaN;
	public float bankCurve = float.NaN;
	public float[] bankHeight;
	public float levelShore = float.NaN;
	public float bedFlatness = float.NaN;
	public float fillSlope = float.NaN;
	public float shoreWander = float.NaN;
	public float fallHeight = float.NaN;
	public float fallSlope = float.NaN;
	public float valleyWidth = float.NaN;

	// This shape's fields, with the ones it leaves out taken from the given shape
	public RiverShapeProfile Merge(RiverShapeProfile fallback){
		return new RiverShapeProfile{
			width = HasValues(this.width) ? this.width : fallback.width,
			widthStep = float.IsNaN(this.widthStep) ? fallback.widthStep : this.widthStep,
			widthByErosion = HasKnots(this.widthByErosion) ? this.widthByErosion : fallback.widthByErosion,
			widthGrowth = float.IsNaN(this.widthGrowth) ? fallback.widthGrowth : this.widthGrowth,
			depth = HasValues(this.depth) ? this.depth : fallback.depth,
			depthNoise = float.IsNaN(this.depthNoise) ? fallback.depthNoise : this.depthNoise,
			bankSlope = float.IsNaN(this.bankSlope) ? fallback.bankSlope : this.bankSlope,
			bankCurve = float.IsNaN(this.bankCurve) ? fallback.bankCurve : this.bankCurve,
			bankHeight = HasValues(this.bankHeight) ? this.bankHeight : fallback.bankHeight,
			levelShore = float.IsNaN(this.levelShore) ? fallback.levelShore : this.levelShore,
			bedFlatness = float.IsNaN(this.bedFlatness) ? fallback.bedFlatness : this.bedFlatness,
			fillSlope = float.IsNaN(this.fillSlope) ? fallback.fillSlope : this.fillSlope,
			shoreWander = float.IsNaN(this.shoreWander) ? fallback.shoreWander : this.shoreWander,
			fallHeight = float.IsNaN(this.fallHeight) ? fallback.fallHeight : this.fallHeight,
			fallSlope = float.IsNaN(this.fallSlope) ? fallback.fallSlope : this.fallSlope,
			valleyWidth = float.IsNaN(this.valleyWidth) ? fallback.valleyWidth : this.valleyWidth
		};
	}

	// Validates a complete shape and adds its spline to the builder, whose spline buffer the returned data refers to
	public RiverShapeData ToData(GenerationBuilder builder, string field){
		RiverShapeData data = new RiverShapeData();

		data.width = RiverTypeProfile.Range(this.width, 1f, MAX_WIDTH, $"{field}.width", builder);
		data.depth = RiverTypeProfile.Range(this.depth, 1f, MAX_DEPTH, $"{field}.depth", builder);
		data.bankHeight = RiverTypeProfile.Range(this.bankHeight, 0f, MAX_BANK_HEIGHT, $"{field}.bankHeight", builder);

		if(float.IsNaN(this.widthStep) || this.widthStep <= 0f)
			builder.Error($"{field}.widthStep: must be above 0");
		if(float.IsNaN(this.widthGrowth) || this.widthGrowth < 0f)
			builder.Error($"{field}.widthGrowth: can't be negative");
		if(float.IsNaN(this.depthNoise) || this.depthNoise < 0f)
			builder.Error($"{field}.depthNoise: can't be negative");
		if(float.IsNaN(this.bankSlope) || this.bankSlope <= 0f)
			builder.Error($"{field}.bankSlope: must be above 0");
		if(float.IsNaN(this.bankCurve) || this.bankCurve < 0f)
			builder.Error($"{field}.bankCurve: can't be negative");
		if(float.IsNaN(this.valleyWidth) || this.valleyWidth < 1f || this.valleyWidth > MAX_VALLEY_WIDTH)
			builder.Error($"{field}.valleyWidth: must be from 1 to {MAX_VALLEY_WIDTH}");
		if(float.IsNaN(this.levelShore) || this.levelShore < 0f || this.levelShore > 1f)
			builder.Error($"{field}.levelShore: must be from 0 to 1");
		if(float.IsNaN(this.bedFlatness) || this.bedFlatness < 0f || this.bedFlatness > 1f)
			builder.Error($"{field}.bedFlatness: must be from 0 to 1");
		if(float.IsNaN(this.fillSlope) || this.fillSlope < 0f || this.fillSlope > MAX_FILL_SLOPE)
			builder.Error($"{field}.fillSlope: must be from 0 to {MAX_FILL_SLOPE}");
		if(float.IsNaN(this.shoreWander) || this.shoreWander < 0f || this.shoreWander > MAX_SHORE_WANDER)
			builder.Error($"{field}.shoreWander: must be from 0 to {MAX_SHORE_WANDER}");
		if(float.IsNaN(this.fallHeight) || this.fallHeight < 0f || this.fallHeight > MAX_FALL_HEIGHT)
			builder.Error($"{field}.fallHeight: must be from 0 to {MAX_FALL_HEIGHT}");
		if(float.IsNaN(this.fallSlope) || this.fallSlope <= 0f)
			builder.Error($"{field}.fallSlope: must be above 0");

		if(!HasKnots(this.widthByErosion))
			builder.Error($"{field}.widthByErosion: needs 'x' and 'y' knots");
		else
			data.widthByErosion = builder.Add(this.widthByErosion, $"{field}.widthByErosion");

		data.widthStep = this.widthStep;
		data.widthGrowth = this.widthGrowth;
		data.depthNoise = this.depthNoise;
		data.bankSlope = this.bankSlope;
		data.bankCurve = this.bankCurve;
		data.levelShore = this.levelShore;
		data.bedFlatness = this.bedFlatness;
		data.fillSlope = this.fillSlope;
		data.shoreWander = this.shoreWander;
		data.fallHeight = this.fallHeight;
		data.fallSlope = this.fallSlope;
		data.valleyWidth = this.valleyWidth;

		return data;
	}

	private static bool HasValues(float[] values){
		return values != null && values.Length > 0;
	}

	// JsonUtility creates missing objects with empty arrays instead of leaving them null
	private static bool HasKnots(SplineProfile spline){
		return spline != null && spline.x != null && spline.x.Length > 0;
	}
}

/*
Riverbed. Like the shape, a biome's bed only needs the fields it changes. Voxel names left out or empty keep the type's value, so a biome removes the clay
with "NONE". The type's own bed takes the floor of the layer's fluidFloor for an empty floorBlock, and has no clay for an empty clayBlock
*/
[Serializable]
public class RiverBedProfile{
	public static readonly string NONE = "NONE";
	public static readonly int MAX_DEPTH = 8;

	public string floorBlock;
	public int depth = -1;
	public string clayBlock;
	public float clayPatchThreshold = float.NaN;
	public float clayVoxelThreshold = float.NaN;

	public RiverBedProfile Merge(RiverBedProfile fallback){
		return new RiverBedProfile{
			floorBlock = string.IsNullOrEmpty(this.floorBlock) ? fallback.floorBlock : this.floorBlock,
			depth = this.depth < 0 ? fallback.depth : this.depth,
			clayBlock = string.IsNullOrEmpty(this.clayBlock) ? fallback.clayBlock : this.clayBlock,
			clayPatchThreshold = float.IsNaN(this.clayPatchThreshold) ? fallback.clayPatchThreshold : this.clayPatchThreshold,
			clayVoxelThreshold = float.IsNaN(this.clayVoxelThreshold) ? fallback.clayVoxelThreshold : this.clayVoxelThreshold
		};
	}

	// Validates a complete bed. An empty floorBlock takes the floor of the layer's fluidFloor
	public RiverBedData ToData(GenerationBuilder builder, string field, ushort layerFloor){
		RiverBedData data = new RiverBedData();
		bool hasClay = !string.IsNullOrEmpty(this.clayBlock) && this.clayBlock != NONE;

		if(string.IsNullOrEmpty(this.floorBlock))
			data.floorBlock = layerFloor;
		else
			data.floorBlock = builder.Block(this.floorBlock, $"{field}.floorBlock");

		if(this.depth < 1 || this.depth > MAX_DEPTH)
			builder.Error($"{field}.depth: must be from 1 to {MAX_DEPTH}");

		if(hasClay){
			if(float.IsNaN(this.clayPatchThreshold) || this.clayPatchThreshold < -1f || this.clayPatchThreshold > 1f)
				builder.Error($"{field}.clayPatchThreshold: must be from -1 to 1");
			if(float.IsNaN(this.clayVoxelThreshold) || this.clayVoxelThreshold < -1f || this.clayVoxelThreshold > 1f)
				builder.Error($"{field}.clayVoxelThreshold: must be from -1 to 1");

			data.clayBlock = builder.Block(this.clayBlock, $"{field}.clayBlock");
			data.clayPatchThreshold = this.clayPatchThreshold;
			data.clayVoxelThreshold = this.clayVoxelThreshold;
		}

		data.depth = this.depth;
		data.hasClay = hasClay;

		return data;
	}
}

/*
Ice over the calm water of a river type, read per column biome like the bed (see CarveRiversJob.FreezeWater). The patch noise is the one the SEA_SURFACE ice of
the biomes reads, so river, lake and sea ice share their patches when they share patchStep. Like the bed, a biome's "ice" only needs the fields it changes:
an empty block, NaN and empty arrays mark the ones it leaves out
*/
[Serializable]
public class RiverIceProfile{
	public string block;
	public float[] riverPatch;
	public float[] lakePatch;
	public float patchStep = float.NaN;

	public RiverIceProfile Merge(RiverIceProfile fallback){
		return new RiverIceProfile{
			block = string.IsNullOrEmpty(this.block) ? fallback.block : this.block,
			riverPatch = this.riverPatch != null && this.riverPatch.Length > 0 ? this.riverPatch : fallback.riverPatch,
			lakePatch = this.lakePatch != null && this.lakePatch.Length > 0 ? this.lakePatch : fallback.lakePatch,
			patchStep = float.IsNaN(this.patchStep) ? fallback.patchStep : this.patchStep
		};
	}

	// Validates a complete ice. An empty block or "NONE" leaves the water open, and skips the other fields
	public RiverIceData ToData(GenerationBuilder builder, string field){
		RiverIceData data = new RiverIceData();

		data.enabled = !string.IsNullOrEmpty(this.block) && this.block != RiverBedProfile.NONE;

		if(!data.enabled)
			return data;

		data.block = builder.Block(this.block, $"{field}.block");
		data.riverPatch = RiverTypeProfile.Range(this.riverPatch, -1f, 1f, $"{field}.riverPatch", builder);
		data.lakePatch = RiverTypeProfile.Range(this.lakePatch, -1f, 1f, $"{field}.lakePatch", builder);

		if(float.IsNaN(this.patchStep) || this.patchStep <= 0f)
			builder.Error($"{field}.patchStep: must be above 0");

		data.patchStep = this.patchStep;

		return data;
	}
}

/*
Lakes of a river type, decided at the lowest pivot of each lake by the biome there (see WorldGenerator.DecideRiverLake). Like the shape, a biome's "lake" only needs
the fields it changes: NaN and empty arrays mark the ones it leaves out, and Merge takes them from the type's "lakes"
*/
[Serializable]
public class RiverLakeProfile{
	public static readonly float MAX_DEPTH = 64f;

	public float chance = float.NaN;
	public float[] area;
	public float[] depth;
	public float maxErosion = float.NaN;
	public float[] bankHeight;
	public float levelShore = float.NaN;
	public float fillSlope = float.NaN;
	public float bankSlope = float.NaN;
	public float bankCurve = float.NaN;
	public float valleyWidth = float.NaN;

	// This lake's fields, with the ones it leaves out taken from the given lake
	public RiverLakeProfile Merge(RiverLakeProfile fallback){
		return new RiverLakeProfile{
			chance = float.IsNaN(this.chance) ? fallback.chance : this.chance,
			area = HasValues(this.area) ? this.area : fallback.area,
			depth = HasValues(this.depth) ? this.depth : fallback.depth,
			maxErosion = float.IsNaN(this.maxErosion) ? fallback.maxErosion : this.maxErosion,
			bankHeight = HasValues(this.bankHeight) ? this.bankHeight : fallback.bankHeight,
			levelShore = float.IsNaN(this.levelShore) ? fallback.levelShore : this.levelShore,
			fillSlope = float.IsNaN(this.fillSlope) ? fallback.fillSlope : this.fillSlope,
			bankSlope = float.IsNaN(this.bankSlope) ? fallback.bankSlope : this.bankSlope,
			bankCurve = float.IsNaN(this.bankCurve) ? fallback.bankCurve : this.bankCurve,
			valleyWidth = float.IsNaN(this.valleyWidth) ? fallback.valleyWidth : this.valleyWidth
		};
	}

	// Validates a complete lake
	public RiverLakeData ToData(GenerationBuilder builder, string field){
		RiverLakeData data = new RiverLakeData();

		data.area = RiverTypeProfile.Range(this.area, 0f, float.MaxValue, $"{field}.area", builder);
		data.depth = RiverTypeProfile.Range(this.depth, 1f, MAX_DEPTH, $"{field}.depth", builder);
		data.bankHeight = RiverTypeProfile.Range(this.bankHeight, 0f, RiverShapeProfile.MAX_BANK_HEIGHT, $"{field}.bankHeight", builder);

		if(float.IsNaN(this.chance) || this.chance < 0f || this.chance > 1f)
			builder.Error($"{field}.chance: must be from 0 to 1");
		if(float.IsNaN(this.maxErosion) || this.maxErosion < -1f || this.maxErosion > 1f)
			builder.Error($"{field}.maxErosion: must be from -1 to 1");
		if(float.IsNaN(this.bankSlope) || this.bankSlope <= 0f)
			builder.Error($"{field}.bankSlope: must be above 0");
		if(float.IsNaN(this.bankCurve) || this.bankCurve < 0f)
			builder.Error($"{field}.bankCurve: can't be negative");
		if(float.IsNaN(this.valleyWidth) || this.valleyWidth < 1f || this.valleyWidth > RiverShapeProfile.MAX_VALLEY_WIDTH)
			builder.Error($"{field}.valleyWidth: must be from 1 to {RiverShapeProfile.MAX_VALLEY_WIDTH}");
		if(float.IsNaN(this.levelShore) || this.levelShore < 0f || this.levelShore > 1f)
			builder.Error($"{field}.levelShore: must be from 0 to 1");
		if(float.IsNaN(this.fillSlope) || this.fillSlope < 0f || this.fillSlope > RiverShapeProfile.MAX_FILL_SLOPE)
			builder.Error($"{field}.fillSlope: must be from 0 to {RiverShapeProfile.MAX_FILL_SLOPE}");

		data.chance = this.chance;
		data.maxErosion = this.maxErosion;
		data.levelShore = this.levelShore;
		data.fillSlope = this.fillSlope;
		data.bankSlope = this.bankSlope;
		data.bankCurve = this.bankCurve;
		data.valleyWidth = this.valleyWidth;

		return data;
	}

	private static bool HasValues(float[] values){
		return values != null && values.Length > 0;
	}
}

/*
The "lakes" of a river type: the defaults of the biomes' "lake", and the limits every lake of the type shares, which bound how far lakes reach and how much
memory they take, so biomes can't change them
*/
[Serializable]
public class RiverLakesProfile : RiverLakeProfile{
	public static readonly int MAX_PER_RIVER = 8;
	public static readonly int MIN_SIZE = 16;
	public static readonly int MAX_SIZE = 256;
	public static readonly float MAX_OUTLET_DROP = 2f;	// The carving evens out water at most 2 blocks apart, and walls off the rest (see CarveRiversJob)

	public float trigger;
	public int maxSize;
	public int maxPerRiver;
	public float maxOutletDrop;
	public float search;
	public float minArea;
	public float minDepth;

	public void BuildLimits(ref RiverTypeData data, string field, GenerationBuilder builder){
		if(this.maxPerRiver < 0 || this.maxPerRiver > MAX_PER_RIVER)
			builder.Error($"{field}.maxPerRiver: must be from 0 to {MAX_PER_RIVER}");
		if(this.maxSize < MIN_SIZE || this.maxSize > MAX_SIZE || this.maxSize % 4 != 0)
			builder.Error($"{field}.maxSize: must be a multiple of 4 from {MIN_SIZE} to {MAX_SIZE}");
		if(this.trigger < 0f)
			builder.Error($"{field}.trigger: can't be negative");
		if(this.maxOutletDrop < 0f || this.maxOutletDrop > MAX_OUTLET_DROP)
			builder.Error($"{field}.maxOutletDrop: must be from 0 to {MAX_OUTLET_DROP}");
		if(this.search < 0f || this.search > this.maxSize)
			builder.Error($"{field}.search: must be from 0 to maxSize ({this.maxSize})");
		if(this.minArea < 16f)
			builder.Error($"{field}.minArea: must be at least 16, a single pivot");
		if(this.minDepth < 1f)
			builder.Error($"{field}.minDepth: must be at least 1");

		data.lakeMaxPerRiver = this.maxPerRiver;
		data.lakeTrigger = this.trigger;
		data.lakeMaxPivots = this.maxSize/4;
		data.lakeBudget = (data.lakeMaxPivots + 2)*(data.lakeMaxPivots + 2);
		data.lakeMaxOutletDrop = this.maxOutletDrop;
		data.lakeSearch = this.search;
		data.lakeMinArea = this.minArea;
		data.lakeMinDepth = this.minDepth;
	}
}

[Serializable]
public class RiverTypeProfile{
	public static readonly int MAX_COUNT = 8;
	public static readonly int MAX_REACH_CELLS = 4;		// The reach can be up to this many cells, which bounds the cells a chunk looks at
	public static readonly float MAX_DROP = 0.25f;		// Steps are at least 1/MAX_DROP blocks apart, so the flow the generation places around one never reaches another (see CarveRiversJob)
	public static readonly int MAX_MOUTH_EXTENSION = 16;
	public static readonly int MAX_CANDIDATES = 15;
	public static readonly float MAX_JOIN_DISTANCE = 32f;
	public const int STATE_MARGIN = 32;					// Blocks of the pad that settle the step states and the surfaces of meeting rivers (see CarveRiversJob)

	public string name;
	public string layer;
	public string fluid;
	public int endLevel = -1;
	public int cellSize;
	public int[] count;
	public float[] sourceHeight;
	public float[] length;
	public float step;
	public float lookahead;
	public int candidates;
	public float maxTurn;
	public float momentum;
	public float meanderTurn;
	public float meanderStep;
	public float maxClimb;
	public float maxDrop;
	public int mouthExtension;
	public float sourceWidth;
	public float sourceTaper;
	public float sourceSink;
	public bool mustReachSea;
	public float joinDistance;
	public float bankStep;
	public float shoreStep;
	public RiverMountainProfile mountain;
	public RiverShapeProfile shape;
	public RiverBedProfile bed;
	public RiverLakesProfile lakes;
	public RiverIceProfile ice;

	public RiverTypeData ToData(GenerationBuilder builder, string field){
		RiverTypeData data = new RiverTypeData();

		if(builder.ParseEnum(this.layer, $"{field}.layer", out data.layer) && data.layer != ChunkDepthID.SURFACE)
			builder.Error($"{field}.layer: only SURFACE rivers are supported for now");

		if(string.IsNullOrEmpty(this.fluid))
			data.fluid = WorldGenerationLoader.GetBlocks(ChunkDepthID.SURFACE).fluid;
		else
			data.fluid = builder.Block(this.fluid, $"{field}.fluid");

		data.endLevel = this.endLevel < 0 ? WorldGenerationLoader.surface.seaLevel : this.endLevel;

		if(data.endLevel < 1 || data.endLevel >= (int)WorldGenerationLoader.surface.maxHeight - 2)
			builder.Error($"{field}.endLevel: must be -1 (the sea level) or a height from 1 to {(int)WorldGenerationLoader.surface.maxHeight - 3}");

		if(this.cellSize <= 0 || this.cellSize % Chunk.chunkWidth != 0)
			builder.Error($"{field}.cellSize: must be a positive multiple of {Chunk.chunkWidth}");
		data.cellSize = this.cellSize;

		data.count = IntRange(this.count, 0, MAX_COUNT, $"{field}.count", builder);
		data.sourceHeight = Range(this.sourceHeight, 0f, Chunk.chunkDepth, $"{field}.sourceHeight", builder);

		if(this.step < 1f || this.step > 16f)
			builder.Error($"{field}.step: must be from 1 to 16");
		if(this.lookahead < this.step)
			builder.Error($"{field}.lookahead: must be at least the step ({this.step})");
		if(this.candidates < 2 || this.candidates > MAX_CANDIDATES)
			builder.Error($"{field}.candidates: must be from 2 to {MAX_CANDIDATES}");
		if(this.maxTurn < 0f || this.maxTurn > 90f)
			builder.Error($"{field}.maxTurn: must be from 0 to 90");
		if(this.momentum < 0f || this.meanderTurn < 0f || this.maxClimb < 0f)
			builder.Error($"{field}: 'momentum', 'meanderTurn' and 'maxClimb' can't be negative");
		if(this.meanderStep <= 0f)
			builder.Error($"{field}.meanderStep: must be above 0");
		if(this.maxDrop <= 0f || this.maxDrop > MAX_DROP)
			builder.Error($"{field}.maxDrop: must be above 0 and at most {MAX_DROP}, so steps are at least {(int)(1f/MAX_DROP)} blocks apart");
		if(this.mouthExtension < 0 || this.mouthExtension > MAX_MOUTH_EXTENSION)
			builder.Error($"{field}.mouthExtension: must be from 0 to {MAX_MOUTH_EXTENSION}");
		if(this.sourceWidth <= 0f || this.sourceWidth > 1f)
			builder.Error($"{field}.sourceWidth: must be above 0 and at most 1");
		if(this.sourceTaper < 0f || this.sourceSink < 0f)
			builder.Error($"{field}: 'sourceTaper' and 'sourceSink' can't be negative");
		if(this.bankStep <= 0f)
			builder.Error($"{field}.bankStep: must be above 0");
		if(this.shoreStep <= 0f)
			builder.Error($"{field}.shoreStep: must be above 0");
		if(this.joinDistance < 1f || this.joinDistance > MAX_JOIN_DISTANCE)
			builder.Error($"{field}.joinDistance: must be from 1 to {MAX_JOIN_DISTANCE}");

		data.length = Range(this.length, math.max(this.step, 1f), float.MaxValue, $"{field}.length", builder);
		data.step = this.step;
		data.lookahead = this.lookahead;
		data.candidates = this.candidates;
		data.maxTurn = math.radians(this.maxTurn);
		data.momentum = this.momentum;
		data.meanderTurn = this.meanderTurn;
		data.meanderStep = this.meanderStep;
		data.maxClimb = this.maxClimb;
		data.maxDrop = this.maxDrop;
		data.mouthExtension = this.mouthExtension;
		data.sourceWidth = this.sourceWidth;
		data.sourceTaper = this.sourceTaper;
		data.sourceSink = this.sourceSink;
		data.mustReachSea = this.mustReachSea;
		data.joinDistance = this.joinDistance;
		data.bankStep = this.bankStep;
		data.shoreStep = this.shoreStep;
		BuildMountain(ref data, field, builder);

		// JsonUtility creates the sections a JSON leaves out, with every field unset, so a missing "lakes" fails its own checks
		if(this.lakes == null){
			builder.Error($"{field}.lakes: section is missing");
		}
		else{
			this.lakes.BuildLimits(ref data, $"{field}.lakes", builder);
			this.lakes.ToData(builder, $"{field}.lakes");
		}

		// Every lake adds an inlet node in its water, and the outlet starts with a node in its water and one on its rim (see SimulateRiverPathsJob)
		data.maxNodes = this.step >= 1f ? (int)math.ceil(data.length.y/this.step) + this.mouthExtension + 2 + 3*data.lakeMaxPerRiver : 1;

		// Validates the defaults. The biomes merge their overrides over them again in their own buffers (see BiomeLoader.BuildRivers)
		if(this.shape == null)
			builder.Error($"{field}.shape: section is missing");
		else
			this.shape.ToData(builder, $"{field}.shape");

		if(this.bed == null)
			builder.Error($"{field}.bed: section is missing");
		else
			this.bed.ToData(builder, $"{field}.bed", WorldGenerationLoader.surfaceFluidFloor.floorBlock);

		if(this.ice == null)
			builder.Error($"{field}.ice: section is missing");
		else
			this.ice.ToData(builder, $"{field}.ice");

		data.maxSurface = (int)WorldGenerationLoader.surface.maxHeight - 2;

		return data;
	}

	/*
	Farthest a changed column can be from its river's source, and the pad around a chunk whose water changes it, from the widest shape of any biome.
	A gorge's walls must reach the top of the canyon, so its valley is at least as wide as the deepest start over the gorge's wall slope.
	A lake's lowest pivot is at most maxSize from the node that found it, and its box at most maxSize wide around it, with a pivot of ring on each side.
	joinDistance is measured from the water of the river joined, so a node can join the middle line of a river joinReach away, and its last node moves there
	*/
	public static void FinishReach(ref RiverTypeData data, string field, GenerationBuilder builder){
		float valley = math.max(data.maxValleyWidth, data.mountainDepth.y/math.max(data.gorgeWallSlope, 0.01f) + 1f);

		data.pad = (int)math.ceil(valley) + 2 + STATE_MARGIN;
		data.joinReach = data.joinDistance + data.maxHalfWidth + RiverShapeProfile.MAX_SHORE_WANDER;
		float lakeReach = data.lakeMaxPerRiver > 0 ? 2f*data.lakeMaxPivots*4f + 8f : 0f;

		data.maxReach = (int)math.ceil(data.length.y + data.mouthExtension*data.step + data.joinReach + math.max(math.max(data.maxHalfWidth, data.chamberRadius.y), lakeReach)) + data.pad + 1;

		if(data.cellSize > 0 && data.maxReach > data.cellSize*MAX_REACH_CELLS)
			builder.Error($"{field}: rivers can change columns {data.maxReach} blocks from their source, more than {MAX_REACH_CELLS} cells ({data.cellSize*MAX_REACH_CELLS} blocks). Use bigger cells or shorter rivers");
	}

	private void BuildMountain(ref RiverTypeData data, string field, GenerationBuilder builder){
		RiverMountainProfile m = this.mountain;

		if(m == null || m.tunnel == null || m.gorge == null){
			builder.Error($"{field}.mountain: needs 'minGround', 'depth', 'tunnel' and 'gorge'");
			return;
		}

		if(m.minGround < 0f)
			builder.Error($"{field}.mountain.minGround: can't be negative");
		if(m.tunnel.roof < 1f)
			builder.Error($"{field}.mountain.tunnel.roof: must be at least 1");
		if(m.tunnel.mouthLength < 0f || m.tunnel.mouthLength > 32f)
			builder.Error($"{field}.mountain.tunnel.mouthLength: must be from 0 to 32");
		if(m.tunnel.mouthRoof < 1f || m.tunnel.mouthRoof > m.tunnel.roof)
			builder.Error($"{field}.mountain.tunnel.mouthRoof: must be from 1 to roof");
		if(m.tunnel.mouthJitter < 0f || m.tunnel.mouthJitter > 2f)
			builder.Error($"{field}.mountain.tunnel.mouthJitter: must be from 0 to 2");
		if(m.gorge.wallSlope <= 0f)
			builder.Error($"{field}.mountain.gorge.wallSlope: must be above 0");

		data.mountainMinGround = m.minGround;
		data.mountainDepth = Range(m.depth, 2f, Chunk.chunkDepth, $"{field}.mountain.depth", builder);
		data.tunnelHeadroom = Range(m.tunnel.headroom, 1f, 16f, $"{field}.mountain.tunnel.headroom", builder);
		data.tunnelRoof = m.tunnel.roof;
		data.tunnelMouthLength = m.tunnel.mouthLength;
		data.tunnelMouthRoof = m.tunnel.mouthRoof;
		data.tunnelMouthJitter = m.tunnel.mouthJitter;
		data.chamberRadius = Range(m.tunnel.chamberRadius, 0f, 16f, $"{field}.mountain.tunnel.chamberRadius", builder);
		data.gorgeWallSlope = m.gorge.wallSlope;
	}

	public static float2 Range(float[] values, float min, float max, string field, GenerationBuilder builder){
		if(values == null || values.Length != 2 || values[0] > values[1] || values[0] < min || values[1] > max){
			builder.Error($"{field}: must be [min, max], with {min} <= min <= max" + (max < float.MaxValue ? $" <= {max}" : ""));
			return float2.zero;
		}

		return new float2(values[0], values[1]);
	}

	public static int2 IntRange(int[] values, int min, int max, string field, GenerationBuilder builder){
		if(values == null || values.Length != 2 || values[0] > values[1] || values[0] < min || values[1] > max){
			builder.Error($"{field}: must be [min, max], with {min} <= min <= max <= {max}");
			return int2.zero;
		}

		return new int2(values[0], values[1]);
	}
}
