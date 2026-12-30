using System;

/*
Biome profile: one JSON per biome in "Resources/World Generation/Biomes/", registered in BIOME_LIST.
JsonUtility can't read enums from names, so layer, palette and rule modes are strings parsed by the BiomeLoader
*/
[Serializable]
public class BiomeProfile{
	public string name;
	public string layer;
	public bool startingBiome; // A new world can start in it (see BiomeLoader.GetStartingBiomes)
	public string ambience;
	public bool naturalDampness;
	public string compressionPalette;
	public string[] structureGroups;
	public ClimateBoxProfile[] climate;
	public DecorationRuleProfile[] decoration;
	public CaveDecorationRuleProfile[] caveDecoration;
	public BiomeRockProfile[] rocks;
	public BiomeOutcropProfile[] outcrops;
	public BiomePerlinWormCaveProfile[] perlinWormCaves;
	public BiomeRiverProfile[] rivers;
	public PlateauProfile plateau;
	public FoliageRuleProfile[] foliage;
	// Colors ("#RRGGBB") of the Foliage grass blades of the biome, from their root (base) to their tip. Client only, missing ones use defaults (see BiomeLoader)
	public string grassBaseColor;
	public string grassTipColor;
}

// Peaks that ease into a flat top at "height" (see SurfacePlateau). A missing section, or a height of 0, keeps the peaks
[Serializable]
public class PlateauProfile{
	public float height;
	public float ease;
}

/*
A foliage rule (see FoliageRule): places "block" over "density" (0 to 1) of the top ground voxels listed in "on" that have air above them,
spread evenly over the biome. With "under", only the ground with one of its voxels somewhere above it counts, like the leaves of a tree. With "near", only the
ground up to "nearDistance" blocks from open ground made of one of its voxels does, like rock outcrops
*/
[Serializable]
public class FoliageRuleProfile{
	public string block;
	public string[] on;
	public string[] under;
	public string[] near;
	public int nearDistance;
	public float density;
}

// Share of the biome's stone that becomes deposits of a rock of ROCKS.json, from 0 to 1 (see GenerateRocksJob)
[Serializable]
public class BiomeRockProfile{
	public string block;
	public float amount;
}

// Chance, from 0 to 1, that a cell of OUTCROPS.json centered in the biome has an outcrop (see OutcropSite)
[Serializable]
public class BiomeOutcropProfile{
	public string outcrop;
	public float chance;
}

// Chance, from 0 to 1, that a worm of a PerlinWormCave type of PERLIN_WORM_CAVES.json exists when it starts in the biome (see PerlinWormSite)
[Serializable]
public class BiomePerlinWormCaveProfile{
	public string type;
	public float chance;
}

/*
Rivers of a river type of RIVERS.json in the biome (see BiomeLoader.BuildRivers). "chance" is the chance, from 0 to 1, that a source of the type exists when it is in the biome,
and springChance and gorgeChance turn sources high enough into mountain sources. lakeChance makes a source a standalone lake instead, and outletChance is the chance
such a lake overflows into a river. "shape", "bed" and "ice" override the type's defaults where its rivers flow through the biome, and "lake" overrides the type's
"lakes" for the lakes whose lowest pivot is in the biome: any field they leave out keeps the type's value
*/
[Serializable]
public class BiomeRiverProfile{
	public string type;
	public float chance;
	public float springChance;
	public float gorgeChance;
	public float lakeChance;
	public float outletChance;
	public RiverShapeProfile shape;
	public RiverBedProfile bed;
	public RiverLakeProfile lake;
	public RiverIceProfile ice;
}

// A box of the biome selection space. Missing ranges cover the whole [-1, 1]
[Serializable]
public class ClimateBoxProfile{
	public float[] baseNoise;
	public float[] erosion;
	public float[] peaksValleys;
	public float[] temperature;
	public float[] humidity;
	public int priority;
}

// LAYERS and CEILING_LAYERS use block. LAYERS_RANDOM uses blocks
[Serializable]
public class DecorationLayerProfile{
	public string block;
	public RandomBlockProfile[] blocks;
	public int depth;
}

// A block of a LAYERS_RANDOM layer. Chances are relative weights: 3 and 1 pick the blocks 75% and 25% of the time
[Serializable]
public class RandomBlockProfile{
	public string block;
	public float chance;
}

[Serializable]
public class DecorationRuleProfile{
	public string type;
	public float[] patch;
	public float patchStep;
	public float patchYStep;
	public string where = "ANY";
	public int height;
	public DecorationLayerProfile[] layers;
	public bool skipFluid;
	public string block;
	public string[] replace;
	public bool exposedOnly;
	public int maxDepth = -1;
	public int level;
	public string fillMode;
	public bool onlyAtBorders;
	public string barrier;
	public float[] barrierWidth;
	public float[] width;
	public int above;
	public int below;
}

/*
A rule of the biome's caveDecoration (see DecorateCavesJob): swaps the "replace" voxels on the listed "faces" of caves (FLOOR, CEILING and WALL) for "block".
"depth" is how many voxels deep floors and ceilings are covered (1 to 4). "patch" works like in the decoration rules
*/
[Serializable]
public class CaveDecorationRuleProfile{
	public string[] faces;
	public string[] replace;
	public string block;
	public int depth = 1;
	public float[] patch;
	public float patchStep;
	public float patchYStep;
}
