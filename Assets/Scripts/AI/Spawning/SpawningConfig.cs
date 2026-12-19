using System;

/*
The global settings of natural spawning, read from Resources/Spawning/SPAWNING.json by the SpawnLoader
	The world of each layer is split into regions of regionChunks × regionChunks chunks. Each region gets one spawn table per category
	Populations are counted in spawn cells of cellChunks × cellChunks chunks, which hold a cap per category
	Only the cells at most playerRadiusCells from a player's cell spawn, however far the loaded chunks go
	Near a region border (closer than blendBlocks), attempts sometimes use the table of the region across it, so borders blend
	See Game Details/Entity_Spawning.md
*/
[AIDocument("Spawning settings", "Spawning/SPAWNING.json")]
[AIDoc("Natural spawning settings (Resources/Spawning/SPAWNING.json): cells, regions, rates and the categories")]
[Serializable]
public class SpawningConfig{
	[AIDoc("Size of a spawn cell, in chunks per side. Caps are counted per cell")]
	public int cellChunks;
	[AIDoc("Size of a region, in chunks per side. Must be a multiple of cellChunks")]
	public int regionChunks;
	[AIDoc("Near a region border (closer than this), up to 50% of attempts use the tables of the region across it")]
	public int blendBlocks;
	[AIDoc("Most spawn attempts the Server runs in one tick, over every category")]
	public int maxAttemptsPerTick;
	[AIDoc("Blocks. Nothing spawns closer than this to a player")]
	public float minPlayerDistance;
	[AIDoc("Blocks. The rest of a group spawns this close to its first MOB")]
	public float groupRadius;
	[AIDoc("Cells. Only cells this many cells from a player's cell spawn")]
	public int playerRadiusCells;
	[AIDoc("Every category that can spawn")]
	public SpawnCategoryDef[] categories;

	// Settings of each SpawnCategory by its value. Null for categories that aren't in the file (they never spawn)
	[NonSerialized] public SpawnCategoryDef[] byCategory;

	public static readonly int CATEGORY_COUNT = Enum.GetValues(typeof(SpawnCategory)).Length;


	public void PostDeserialize(){
		SpawnCategory category;

		if(this.cellChunks < 1)
			throw new DeserializationErrorException("[SpawningConfig] cellChunks must be at least 1");
		if(this.regionChunks < this.cellChunks || this.regionChunks % this.cellChunks != 0)
			throw new DeserializationErrorException("[SpawningConfig] regionChunks must be a multiple of cellChunks, so cells never cross regions");
		if(this.blendBlocks < 0 || this.blendBlocks * 2 > this.regionChunks * Chunk.chunkWidth)
			throw new DeserializationErrorException("[SpawningConfig] blendBlocks must be between 0 and half the size of a region");
		if(this.maxAttemptsPerTick < 1)
			throw new DeserializationErrorException("[SpawningConfig] maxAttemptsPerTick must be at least 1");
		if(this.minPlayerDistance < 0f || this.groupRadius < 0f)
			throw new DeserializationErrorException("[SpawningConfig] minPlayerDistance and groupRadius can't be negative");
		if(this.playerRadiusCells < 0)
			throw new DeserializationErrorException("[SpawningConfig] playerRadiusCells can't be negative (0 spawns only in the player's own cell)");

		this.byCategory = new SpawnCategoryDef[CATEGORY_COUNT];

		if(this.categories == null)
			return;

		foreach(SpawnCategoryDef def in this.categories){
			if(!Enum.TryParse(def.name, out category) || !Enum.IsDefined(typeof(SpawnCategory), category))
				throw new DeserializationErrorException($"[SpawningConfig] {def.name} isn't a spawn category. Use HOSTILE, PASSIVE, AMBIENT or AQUATIC");
			if(this.byCategory[(int)category] != null)
				throw new DeserializationErrorException($"[SpawningConfig] Category {def.name} is declared twice");
			if(def.capPerCell < 0 || def.attemptsPerCellPerMinute < 0f)
				throw new DeserializationErrorException($"[SpawningConfig] Category {def.name}: capPerCell and attemptsPerCellPerMinute can't be negative");
			if(def.noiseScale <= 0f)
				throw new DeserializationErrorException($"[SpawningConfig] Category {def.name}: noiseScale must be bigger than 0");

			def.category = category;
			this.byCategory[(int)category] = def;
		}
	}

	public SpawnCategoryDef Get(SpawnCategory category){return this.byCategory[(int)category];}
	public int GetRegionBlocks(){return this.regionChunks * Chunk.chunkWidth;}
}
