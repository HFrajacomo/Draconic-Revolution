using System;

/*
Data of a stage, read from its JSON in Resources/UI/Stages (see SOPs/add_new_menu_stage.md, and the JSON of any stage for the meaning of every field).
Checked by the MenuStageLoader, so stages that reach the menus are always valid.

JsonUtility may give an empty object to optional parts that are missing from the JSON, so ask the Has methods instead of comparing them to null.
The numbers the blocks are made from are doubles, like in the viewer of DevScripts/MenuStages (see MenuStageBlocks)
*/
[Serializable]
public class MenuStageProfile{
	public int[] size; // Optional. 1x1 without it
	public string biome; // Optional
	public string layer; // Optional. SURFACE without it
	public MenuStageTerrain terrain; // Optional
	public MenuStageLiquid liquid; // Optional
	public MenuStageTerrain ceiling; // Optional
	public MenuStageStructure[] structures; // Optional
	public MenuStageBox[] blocks; // Optional if there is a terrain
	public MenuStageGrass grass; // Optional
	public float[] actor;
	public MenuStageCamera camera;
	public MenuStageView[] views; // Optional
	public MenuStageLight light;

	private static readonly int[] SINGLE_CHUNK = new int[]{1, 1};


	// Chunks along x and z
	public int[] GetSize(){return IsEmpty(this.size) ? SINGLE_CHUNK : this.size;}
	public ChunkDepthID GetLayer(){return string.IsNullOrEmpty(this.layer) ? ChunkDepthID.SURFACE : (ChunkDepthID)Enum.Parse(typeof(ChunkDepthID), this.layer);}
	public byte GetBiome(){return string.IsNullOrEmpty(this.biome) ? BiomeLoader.DEFAULT_BIOME : BiomeLoader.GetCode(this.biome);}

	// The ambience of its biome, or the one it names if it has no biome
	public AmbientPreset GetAmbience(){return string.IsNullOrEmpty(this.light.ambience) ? BiomeLoader.GetAmbience(GetBiome()) : AmbientLoader.Get(this.light.ambience);}

	public bool HasTerrain(){return this.terrain != null && !IsEmpty(this.terrain.layers);}
	public bool HasCeiling(){return this.ceiling != null && !IsEmpty(this.ceiling.layers);}
	public bool HasLiquid(){return this.liquid != null && !string.IsNullOrEmpty(this.liquid.voxel);}
	public bool HasGrass(){return this.grass != null && !IsEmpty(this.grass.on);}

	public static bool IsEmpty(Array array){return array == null || array.Length == 0;}
}

// The ground and, upside down, the ceiling
[Serializable]
public class MenuStageTerrain{
	public int seed;
	public double height;
	public int top; // Only for ceilings
	public MenuStageRoughness roughness; // Optional
	public MenuStageRim rim; // Optional
	public MenuStageHill[] hills; // Optional
	public MenuStageHill[] flats; // Optional
	public MenuStagePatch[] patches; // Optional
	public MenuStageBand[] bands; // Optional. Only for the ground
	public MenuStageLayer[] layers;

	public bool HasRoughness(){return this.roughness != null && this.roughness.scale > 0;}
	public bool HasRim(){return this.rim != null && this.rim.width > 0;}
}

[Serializable]
public class MenuStageRoughness{
	public double scale;
	public double height;
}

[Serializable]
public class MenuStageRim{
	public double width;
	public double height;
}

// A round hill, or a round place leveled to a height
[Serializable]
public class MenuStageHill{
	public double[] at;
	public double radius;
	public double height;
}

[Serializable]
public class MenuStagePatch{
	public string voxel;
	public double scale;
	public double amount;
}

// A band of rock between two heights, like the ones of the Badlands
[Serializable]
public class MenuStageBand{
	public string voxel;
	public int bottom;
	public int top;
}

[Serializable]
public class MenuStageLayer{
	public string voxel;
	public int depth; // 0 is the layer that fills the rest
}

[Serializable]
public class MenuStageLiquid{
	public string voxel;
	public int level;
	public MenuStageShore shore; // Optional
	public MenuStagePatch cover; // Optional. Patches of a solid block over it, like ice

	public bool HasShore(){return this.shore != null && !string.IsNullOrEmpty(this.shore.voxel);}
	public bool HasCover(){return this.cover != null && !string.IsNullOrEmpty(this.cover.voxel);}
}

[Serializable]
public class MenuStageShore{
	public string voxel;
	public double width;
	public int above;
}

[Serializable]
public class MenuStageStructure{
	public string name;
	public int[] at; // [x, z] on the ground, or [x, y, z]
	public int rotation = 0;
	public int raise = 0;
}

[Serializable]
public class MenuStageBox{
	public string voxel;
	public int[] from;
	public int[] to;
	public ushort state = 0;
}

[Serializable]
public class MenuStageGrass{
	public string[] on;
	public double density;
	public double clear;
}

[Serializable]
public class MenuStageCamera{
	public float[] target;
	public float[] targetScreen;
	public float distance;
	public float pitch;
	public float yaw;
	public float fieldOfView;
}

// A closer look at the actor. Everything else is as in the MenuStageCamera
[Serializable]
public class MenuStageView{
	public string name;
	public float height;
	public float distance;
}

[Serializable]
public class MenuStageLight{
	public string ambience; // Only for stages without a biome
	public float time;
	public float height;
	public float shadowDistance;
}
