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

	// Structure spawning, filled by the biome's structure groups (see StructureGroup)
	public List<string> structNames = new List<string>();
	public List<int> amountStructs = new List<int>();
	public List<float> percentageStructs = new List<float>();
	public List<int> depthValues = new List<int>();
	public List<int> hardSetDepth = new List<int>();
	public List<bool> hasRange = new List<bool>();
	public List<int> minHeight = new List<int>();
}
