using System;
using Unity.Collections;

/*
Rock deposits: "Resources/World Generation/Generation/ROCKS.json". Shared by the Surface and the Underground, so deposits line up across both layers.
The amount of each rock is set by the biome profiles (see BiomeRockProfile)
*/
[Serializable]
public class RocksProfile{
	public string replace;
	public int deepHeight;
	public RockProfile[] rocks;

	public NativeArray<RockData> BuildRocks(GenerationBuilder builder){
		if(this.deepHeight < 1 || this.deepHeight >= Chunk.chunkDepth)
			builder.Error($"deepHeight: must be within the chunk (1 to {Chunk.chunkDepth-1})");

		// Jobs can't take empty buffers
		if(this.rocks == null || this.rocks.Length == 0){
			builder.Error("rocks: needs at least one rock. Biomes without a rock just don't list it");
			return default(NativeArray<RockData>);
		}

		RockData[] data = new RockData[this.rocks.Length];

		for(int i=0; i < this.rocks.Length; i++)
			data[i] = this.rocks[i].ToData(builder, $"rocks[{i}]");

		if(builder.failed)
			return default(NativeArray<RockData>);

		return new NativeArray<RockData>(data, Allocator.Persistent);
	}
}

[Serializable]
public class RockProfile{
	public string block;
	public Noise3DProfile noise;
	public WarpProfile fold;
	public SplineProfile baseWeight;

	public RockData ToData(GenerationBuilder builder, string field){
		if(this.noise.step1 <= 0f || this.noise.yStep1 <= 0f || this.noise.step2 <= 0f || this.noise.yStep2 <= 0f)
			builder.Error($"{field}.noise: every step must be above 0");

		// Weights above 1 would let the rocks go over the share limit checked in the biome profiles
		if(this.baseWeight.y != null){
			foreach(float weight in this.baseWeight.y){
				if(weight < 0f || weight > 1f)
					builder.Error($"{field}.baseWeight.y: {weight} must be between 0 and 1");
			}
		}

		return new RockData{
			block = builder.Block(this.block, $"{field}.block"),
			noise = this.noise.ToData(),
			fold = this.fold.ToData(),
			baseWeight = builder.Add(this.baseWeight, $"{field}.baseWeight")
		};
	}
}
