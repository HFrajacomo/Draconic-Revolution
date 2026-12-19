using System;
using System.Collections.Generic;

/*
A spawn table (Resources/Spawning/Tables/<name>.json): the weighted rules a region uses for one category on one layer
	noise: boxes in the two noises of the category (danger, wildness), like the climate boxes of biomes. A region takes the table with
	the highest priority whose box holds the region's noise values, or else the table with the nearest box (see SpawnRegions)
	Tables with an empty rules list are allowed: they make regions where the category doesn't spawn
*/
[Serializable]
public class SpawnTable{
	public string name;
	public string category;
	public string layer;
	public SpawnNoiseBox[] noise;

	[NonSerialized] public SpawnCategory categoryType;
	[NonSerialized] public ChunkDepthID layerType;
	[NonSerialized] public SpawnRule[] rules;
	[NonSerialized] public int totalWeight;


	public static SpawnTable Deserialize(string rawJson, string fileName){
		string json = JsonFormatter.RemoveComments(rawJson);
		SpawnTable table = UnityEngine.JsonUtility.FromJson<SpawnTable>(json);
		List<string> elements;

		PolymorphicJson.WarnUnknownKeys(json, typeof(SpawnTable), fileName, "rules");

		if(!Enum.TryParse(table.category, out table.categoryType) || !Enum.IsDefined(typeof(SpawnCategory), table.categoryType))
			throw new DeserializationErrorException($"[SpawnTable] {fileName}: category {table.category} isn't HOSTILE, PASSIVE, AMBIENT or AQUATIC");
		if(!Enum.TryParse(table.layer, out table.layerType) || !Enum.IsDefined(typeof(ChunkDepthID), table.layerType))
			throw new DeserializationErrorException($"[SpawnTable] {fileName}: layer {table.layer} isn't SURFACE, UNDERGROUND, HELL or CORE");
		if(table.noise == null || table.noise.Length == 0)
			throw new DeserializationErrorException($"[SpawnTable] {fileName}: noise needs at least one box");

		for(int i=0; i < table.noise.Length; i++)
			table.noise[i].Validate($"{fileName}.noise[{i}]");

		elements = PolymorphicJson.SplitArray(PolymorphicJson.GetValue(json, "rules"));
		table.rules = new SpawnRule[elements.Count];

		for(int i=0; i < elements.Count; i++)
			table.rules[i] = SpawnRule.Deserialize(elements[i], $"{fileName}.rules[{i}]");

		return table;
	}

	public void PostDeserialize(){
		this.totalWeight = 0;

		for(int i=0; i < this.rules.Length; i++){
			this.rules[i].PostDeserialize(this.categoryType, $"{this.name}.rules[{i}]");

			if(this.rules[i].placementType == SpawnPlacement.SURFACE && this.layerType != ChunkDepthID.SURFACE)
				throw new DeserializationErrorException($"[SpawnTable] {this.name}.rules[{i}]: SURFACE placement only works in tables of the SURFACE layer");
			this.totalWeight += this.rules[i].weight;
		}
	}

	// A rule picked by weight. Null for empty tables
	public SpawnRule PickRule(Random random){
		int roll;

		if(this.totalWeight == 0)
			return null;

		roll = random.Next(this.totalWeight);

		for(int i=0; i < this.rules.Length; i++){
			roll -= this.rules[i].weight;

			if(roll < 0)
				return this.rules[i];
		}

		return this.rules[this.rules.Length-1];
	}

	public bool IsEmpty(){return this.totalWeight == 0;}
}
