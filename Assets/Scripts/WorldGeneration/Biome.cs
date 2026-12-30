using System.Collections.Generic;
using UnityEngine;

// A box of the biome selection space: [min, max) ranges of Base, Erosion, Peaks and Valleys, Temperature and Humidity
public struct ClimateBox{
	public static readonly int DIMENSIONS = 5;

	public float[] min;
	public float[] max;
	public int priority;

	public bool Contains(float[] values){
		for(int i=0; i < DIMENSIONS; i++){
			if(values[i] < this.min[i])
				return false;
			// The top of the space is inclusive, so values of 1 still fall in a box
			if(values[i] >= this.max[i] && this.max[i] < 1f)
				return false;
		}
		return true;
	}

	public float SquaredDistance(float[] values){
		float distance = 0f;
		float d;

		for(int i=0; i < DIMENSIONS; i++){
			d = 0f;

			if(values[i] < this.min[i])
				d = this.min[i] - values[i];
			else if(values[i] > this.max[i])
				d = values[i] - this.max[i];

			distance += d*d;
		}

		return distance;
	}
}

// A biome loaded from its profile (see BiomeLoader). Its code is its position in BIOME_LIST
public class Biome{
	public string codename;
	public string name;
	public byte code;
	public ChunkDepthID layer;
	public bool canStart; // A new world can start in it (see BiomeLoader.GetStartingBiomes)
	public bool naturalDampness;
	public Pallete palette;
	public string ambienceName;
	public AmbientPreset ambience;
	public ClimateBox[] climate;

	// Gradient of the Foliage grass blades, from their root to their tip (see FoliageRenderer)
	public Color grassBaseColor;
	public Color grassTipColor;

	// Chance of every outcrop of OUTCROPS.json in the biome. Null if it has none. Only filled in the server
	public float[] outcropChances;

	// Chance of every PerlinWormCave type of PERLIN_WORM_CAVES.json in the biome. Null if it has none. Only filled in the server
	public float[] perlinWormCaveChances;

	// Chances of every river type of RIVERS.json in the biome: that a source exists, that a source high enough is a spring or a gorge, that a source is a standalone
	// lake, and that such a lake overflows into a river. Null if it has none. Only filled in the server
	public float[] riverChances;
	public float[] springChances;
	public float[] gorgeChances;
	public float[] lakeChances;
	public float[] outletChances;

	// Foliage rules, like grass blades, in the order they're tried (see FoliageGenerator). Null if it has none. Only filled in the server
	public FoliageRule[] foliage;

	// Structure spawning, filled by the biome's structure groups (see StructureGroup)
	public List<StructureSpawnEntry> structures = new List<StructureSpawnEntry>();
}
