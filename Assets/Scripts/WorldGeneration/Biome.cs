using System.Collections.Generic;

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
	public bool naturalDampness;
	public Pallete palette;
	public string ambienceName;
	public AmbientPreset ambience;
	public ClimateBox[] climate;

	// Chance of every outcrop of OUTCROPS.json in the biome. Null if it has none. Only filled in the server
	public float[] outcropChances;

	// Structure spawning, filled by the biome's structure groups (see StructureGroup)
	public List<StructureSpawnEntry> structures = new List<StructureSpawnEntry>();
}
