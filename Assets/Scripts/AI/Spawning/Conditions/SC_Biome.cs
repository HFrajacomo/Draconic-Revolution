using System;

/*
Biome (type "Biome"): passes when the chunk of the spot has one of the biomes
	biomes: codenames of BIOME_LIST (like BASE_Plains)
*/
[AIDoc("Passes when the chunk of the spot has one of the biomes")]
[Serializable]
public class SC_Biome : SpawnCondition{
	[AIDoc("Codenames of BIOME_LIST.txt"), AIRef("BIOME")]
	public string[] biomes;

	// Indexed by biome code
	[NonSerialized] private bool[] allowed;


	public override void PostDeserialize(string context){
		if(this.biomes == null || this.biomes.Length == 0)
			throw new DeserializationErrorException($"[SC_Biome] {context}: biomes is empty");

		this.allowed = new bool[BiomeLoader.Count()];

		foreach(string biome in this.biomes){
			if(!BiomeLoader.HasCodename(biome))
				throw new DeserializationErrorException($"[SC_Biome] {context}: {biome} isn't a biome of BIOME_LIST");

			this.allowed[BiomeLoader.GetCode(biome)] = true;
		}
	}

	public override bool Test(SpawnContext candidate){
		return candidate.biome < this.allowed.Length && this.allowed[candidate.biome];
	}
}
