using System;
using Unity.Mathematics;

/*
Rock outcrops above the ground, and oases dug into it: "Resources/World Generation/Generation/OUTCROPS.json".
How often each one spawns is set by the Surface biome profiles (see BiomeOutcropProfile)
*/
[Serializable]
public class OutcropsProfile{
	public OutcropProfile[] outcrops;

	// An empty list just turns the outcrops off
	public OutcropData[] BuildOutcrops(GenerationBuilder builder){
		if(this.outcrops == null)
			return new OutcropData[0];

		OutcropData[] data = new OutcropData[this.outcrops.Length];

		for(int i=0; i < this.outcrops.Length; i++)
			data[i] = this.outcrops[i].ToData(builder, $"outcrops[{i}]");

		return data;
	}

	public string[] BuildNames(GenerationBuilder builder){
		if(this.outcrops == null)
			return new string[0];

		string[] names = new string[this.outcrops.Length];

		for(int i=0; i < this.outcrops.Length; i++){
			if(string.IsNullOrEmpty(this.outcrops[i].name))
				builder.Error($"outcrops[{i}].name: a name is required");
			else if(Array.IndexOf(names, this.outcrops[i].name) >= 0)
				builder.Error($"outcrops[{i}].name: '{this.outcrops[i].name}' is used by more than one outcrop");

			names[i] = this.outcrops[i].name;
		}

		return names;
	}
}

// Only the section of the outcrop's style is read. JsonUtility fills a missing section with zeros, which the checks reject
[Serializable]
public class OutcropProfile{
	public string name;
	public string block;
	public string style;
	public int cellSize;
	public float[] radius;
	public float[] height;
	public float[] elongation;
	public float bend;
	public int root;
	public float cover;
	public BeddedProfile bedded;
	public BlockyProfile blocky;
	public OasisProfile oasis;
	public BoulderProfile boulder;

	public OutcropData ToData(GenerationBuilder builder, string field){
		OutcropData data = new OutcropData();

		data.block = builder.Block(this.block, $"{field}.block");
		data.cellSize = this.cellSize;
		data.radius = Range(this.radius, $"{field}.radius", builder);
		data.height = Range(this.height, $"{field}.height", builder);
		data.elongation = Range(this.elongation, $"{field}.elongation", builder);
		data.bend = this.bend;
		data.root = this.root;
		data.cover = this.cover;

		if(data.elongation.y > 1f)
			builder.Error($"{field}.elongation: can't be above 1, which is a circle");
		if(this.bend < 0f || this.root < 0 || this.cover < 0f)
			builder.Error($"{field}: 'bend', 'root' and 'cover' can't be negative");
		if(this.cellSize < Chunk.chunkWidth || this.cellSize % Chunk.chunkWidth != 0)
			builder.Error($"{field}.cellSize: must be a positive multiple of {Chunk.chunkWidth}");

		if(builder.ParseEnum(this.style, $"{field}.style", out data.style)){
			if(data.style == OutcropStyle.BEDDED)
				data.bedded = this.bedded.ToData(builder, $"{field}.bedded", data.block);
			else if(data.style == OutcropStyle.BLOCKY)
				data.blocky = this.blocky.ToData(builder, $"{field}.blocky");
			else if(data.style == OutcropStyle.OASIS)
				data.oasis = this.oasis.ToData(builder, $"{field}.oasis");
			else if(data.style == OutcropStyle.BOULDER)
				data.boulder = this.boulder.ToData(builder, $"{field}.boulder");
		}

		// The reach is only right when every other value is
		if(builder.failed)
			return data;

		data.maxReach = OutcropShape.Reach(in data, data.radius.y);

		if(data.maxReach*2 > data.cellSize)
			builder.Error($"{field}: the biggest outcrop is {data.maxReach*2} blocks wide, with its boulders, and doesn't fit in its cellSize of {data.cellSize}");

		return data;
	}

	// [min, max] range of positive values
	public static float2 Range(float[] range, string field, GenerationBuilder builder){
		if(range == null || range.Length != 2 || range[0] <= 0f || range[0] > range[1]){
			builder.Error($"{field}: needs [min, max], above 0 and with min not above max");
			return new float2(1f, 1f);
		}

		return new float2(range[0], range[1]);
	}
}

[Serializable]
public class BeddedProfile{
	public float towerSize;
	public float edge;
	public float heightVariation;
	public float jointWidth;
	public float jointStart;
	public float bedThickness;
	public float bedInset;
	public float bedTilt;
	public float rounding;
	public float roughness;
	public string insetBlock;
	public float insetChance;
	public string rimBlock;
	public float rimWidth;

	// The rim is the outcrop's own block when no rimBlock is given
	public BeddedData ToData(GenerationBuilder builder, string field, ushort block){
		bool hasInsetBlock = !string.IsNullOrEmpty(this.insetBlock);

		if(this.towerSize <= 0f || this.bedThickness <= 0f || this.edge <= 0f)
			builder.Error($"{field}: 'towerSize', 'bedThickness' and 'edge' must be above 0");
		if(this.heightVariation < 0f || this.heightVariation > 1f)
			builder.Error($"{field}.heightVariation: must be between 0 and 1");
		if(this.jointStart < 0f || this.jointStart >= 1f)
			builder.Error($"{field}.jointStart: must be at least 0 and below 1");
		if(this.jointWidth < 0f || this.bedInset < 0f || this.rounding < 0f || this.roughness < 0f)
			builder.Error($"{field}: 'jointWidth', 'bedInset', 'rounding' and 'roughness' can't be negative");
		if(this.bedInset*4f >= this.towerSize)
			builder.Error($"{field}.bedInset: must be below a quarter of 'towerSize'");
		if(this.insetChance < 0f || this.insetChance > 1f)
			builder.Error($"{field}.insetChance: must be from 0 to 1");
		if(this.rimWidth < 0f)
			builder.Error($"{field}.rimWidth: can't be negative");

		return new BeddedData{
			towerSize = this.towerSize,
			edge = this.edge,
			heightVariation = this.heightVariation,
			jointWidth = this.jointWidth,
			jointStart = this.jointStart,
			bedThickness = this.bedThickness,
			bedInset = this.bedInset,
			bedTilt = this.bedTilt,
			rounding = this.rounding,
			roughness = this.roughness,
			hasInsetBlock = hasInsetBlock,
			insetBlock = hasInsetBlock ? builder.Block(this.insetBlock, $"{field}.insetBlock") : (ushort)0,
			insetChance = this.insetChance,
			rimBlock = string.IsNullOrEmpty(this.rimBlock) ? block : builder.Block(this.rimBlock, $"{field}.rimBlock"),
			rimWidth = this.rimWidth
		};
	}
}

[Serializable]
public class BlockyProfile{
	public float blockSize;
	public float heightVariation;
	public float blockTilt;
	public float crackDepth;
	public float steepEdge;
	public float gentleEdge;
	public float slabs;
	public float boulderReach;
	public float boulderSpacing;
	public float[] boulderRadius;
	public float boulderChance;
	public float bigBoulderChance;
	public float[] bigBoulderRadius;

	public BlockyData ToData(GenerationBuilder builder, string field){
		BlockyData data = new BlockyData{
			blockSize = this.blockSize,
			heightVariation = this.heightVariation,
			blockTilt = this.blockTilt,
			crackDepth = this.crackDepth,
			steepEdge = this.steepEdge,
			gentleEdge = this.gentleEdge,
			slabs = this.slabs,
			boulderReach = this.boulderReach,
			boulderSpacing = this.boulderSpacing,
			boulderRadius = OutcropProfile.Range(this.boulderRadius, $"{field}.boulderRadius", builder),
			boulderChance = this.boulderChance,
			bigBoulderChance = this.bigBoulderChance,
			bigBoulderRadius = OutcropProfile.Range(this.bigBoulderRadius, $"{field}.bigBoulderRadius", builder)
		};

		if(this.blockSize <= 0f || this.steepEdge <= 0f || this.gentleEdge <= 0f)
			builder.Error($"{field}: 'blockSize', 'steepEdge' and 'gentleEdge' must be above 0");
		if(this.heightVariation < 0f || this.heightVariation > 1f)
			builder.Error($"{field}.heightVariation: must be between 0 and 1");
		if(this.blockTilt < 0f || this.slabs < 0f || this.boulderChance < 0f || this.bigBoulderChance < 0f)
			builder.Error($"{field}: 'blockTilt', 'slabs', 'boulderChance' and 'bigBoulderChance' can't be negative");
		if(this.crackDepth < 1f)
			builder.Error($"{field}.crackDepth: must be at least 1");
		if(this.boulderReach < 1f)
			builder.Error($"{field}.boulderReach: must be at least 1, which is the border of the outcrop");

		// Each column only looks for boulders in the grid cells around it
		if(this.boulderSpacing < data.boulderRadius.y*1.5f)
			builder.Error($"{field}.boulderSpacing: must be at least 1.5 times the biggest 'boulderRadius', or boulders get cut");

		return data;
	}
}

[Serializable]
public class BoulderProfile{
	public float sizeBias;
	public float[] sink;
	public float roundness;
	public float tilt;
	public float roughness;
	public int undercut;

	public BoulderData ToData(GenerationBuilder builder, string field){
		BoulderData data = new BoulderData{
			sizeBias = this.sizeBias,
			sink = OutcropProfile.Range(this.sink, $"{field}.sink", builder),
			roundness = this.roundness,
			tilt = this.tilt,
			roughness = this.roughness,
			undercut = this.undercut
		};

		if(this.sizeBias <= 0f)
			builder.Error($"{field}.sizeBias: must be above 0");
		if(data.sink.y >= 0.8f)
			builder.Error($"{field}.sink: must be below 0.8, or the boulder is mostly buried");
		if(this.roundness < 1.5f)
			builder.Error($"{field}.roundness: must be at least 1.5");
		if(this.tilt < 0f || this.roughness < 0f || this.undercut < 0)
			builder.Error($"{field}: 'tilt', 'roughness' and 'undercut' can't be negative");

		return data;
	}
}

[Serializable]
public class OasisProfile{
	public string shoreBlock;
	public float shoreWidth;
	public int shoreDepth;
	public string ringBlock;
	public string soilBlock;
	public int soilDepth;
	public float ringWidth;
	public float ringCover;
	public float maxGroundSpread;
	public float clayPatchThreshold;

	public OasisData ToData(GenerationBuilder builder, string field){
		if(this.shoreWidth < 1f)
			builder.Error($"{field}.shoreWidth: must be at least 1");
		if(this.ringWidth <= 0f || this.maxGroundSpread <= 0f)
			builder.Error($"{field}: 'ringWidth' and 'maxGroundSpread' must be above 0");
		if(this.shoreDepth < 1 || this.soilDepth < 0)
			builder.Error($"{field}: 'shoreDepth' must be at least 1, and 'soilDepth' can't be negative");
		if(this.ringCover < 0f || this.ringCover > 1f)
			builder.Error($"{field}.ringCover: must be between 0 and 1");
		if(this.clayPatchThreshold < -1f || this.clayPatchThreshold > 1f)
			builder.Error($"{field}.clayPatchThreshold: must be between -1 and 1");

		return new OasisData{
			shoreBlock = builder.Block(this.shoreBlock, $"{field}.shoreBlock"),
			shoreWidth = this.shoreWidth,
			shoreDepth = this.shoreDepth,
			ringBlock = builder.Block(this.ringBlock, $"{field}.ringBlock"),
			soilBlock = builder.Block(this.soilBlock, $"{field}.soilBlock"),
			soilDepth = this.soilDepth,
			ringWidth = this.ringWidth,
			ringCover = this.ringCover,
			maxGroundSpread = this.maxGroundSpread,
			clayPatchThreshold = this.clayPatchThreshold
		};
	}
}
