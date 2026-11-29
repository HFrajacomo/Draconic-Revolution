using System;

/*
Biome profile: one JSON per biome in "Resources/World Generation/Biomes/", registered in BIOME_LIST.
JsonUtility can't read enums from names, so layer, palette and rule modes are strings parsed by the BiomeLoader
*/
[Serializable]
public class BiomeProfile{
	public string name;
	public string layer;
	public string ambience;
	public bool naturalDampness;
	public string compressionPalette;
	public string[] structureGroups;
	public ClimateBoxProfile[] climate;
	public DecorationRuleProfile[] decoration;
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

[Serializable]
public class DecorationLayerProfile{
	public string block;
	public int depth;
}

[Serializable]
public class DecorationRuleProfile{
	public string type;
	public float[] patch;
	public float patchStep;
	public float patchYStep;
	public string where = "ANY";
	public DecorationLayerProfile[] layers;
	public bool skipFluid;
	public string block;
	public string[] replace;
	public bool exposedOnly;
	public int level;
	public string fillMode;
	public bool onlyAtBorders;
}
