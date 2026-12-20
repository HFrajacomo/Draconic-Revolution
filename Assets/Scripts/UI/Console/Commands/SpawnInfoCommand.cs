using System.Text;
using UnityEngine;

/*
SpawnInfo: prints natural spawning at the player's position, and changes nothing
	The region and spawn cell, the table of each category (with its noise values), the neighbour table and blend chance near a border,
	the cell's populations against their caps, the estimated light where the player stands and the attempts of the last minute
*/
public class SpawnInfoCommand : ConsoleCommand {
	public SpawnInfoCommand() : base("SpawnInfo",
		"Shows the spawn tables, populations and spawn attempts where you stand",
		true){}

	public override ConsoleCommandResult ExecuteServer(string[] args, ServerCommandContext context){
		EntityHandler_Server handler = context.server.entityHandler;
		SpawnScheduler spawner = handler.spawner;
		StringBuilder builder = new StringBuilder();
		PlayerData pdat;
		SpawnRegions regions;
		SpawnCategoryDef def;
		SpawnTable table, neighbourTable;
		ChunkDepthID layer;
		int x, y, z, regionX, regionZ, neighbourX, neighbourZ, cellX, cellZ, chunkX, chunkZ, inCell, ofDefinition, attempts, spawns, natural, extra;
		float danger, wildness, distance;

		if(spawner == null)
			return ConsoleCommandResult.Fail("Natural spawning starts once the world is loaded");
		if(!context.cl.regionHandler.allPlayerData.TryGetValue(context.accountID, out pdat))
			return ConsoleCommandResult.Fail("Your position isn't known yet");

		regions = spawner.GetRegions();
		x = Mathf.FloorToInt(pdat.posX + 0.5f);
		y = Mathf.FloorToInt(pdat.posY + 0.5f);
		z = Mathf.FloorToInt(pdat.posZ + 0.5f);

		if(y < 0 || y >= TerrainReader.WORLD_HEIGHT)
			return ConsoleCommandResult.Fail("You are outside the world's layers");

		layer = (ChunkDepthID)(y / Chunk.chunkDepth);
		regionX = TerrainReader.FloorDiv(x, regions.GetRegionBlocks());
		regionZ = TerrainReader.FloorDiv(z, regions.GetRegionBlocks());
		chunkX = TerrainReader.FloorDiv(x, Chunk.chunkWidth);
		chunkZ = TerrainReader.FloorDiv(z, Chunk.chunkWidth);
		cellX = TerrainReader.FloorDiv(chunkX, spawner.GetCellChunks());
		cellZ = TerrainReader.FloorDiv(chunkZ, spawner.GetCellChunks());

		builder.Append("Layer ").Append(layer).Append(", region (").Append(regionX).Append(", ").Append(regionZ)
			.Append("), cell (").Append(cellX).Append(", ").Append(cellZ).Append("). Active cells: ").Append(spawner.GetActiveCells());

		if(regions.FindNearestBorder(x, z, regionX, regionZ, out neighbourX, out neighbourZ, out distance))
			builder.Append("\nNear region (").Append(neighbourX).Append(", ").Append(neighbourZ).Append("): ").Append(distance.ToString("0")).Append(" blocks, ")
				.Append((50f * (1f - distance / spawner.GetConfig().blendBlocks)).ToString("0")).Append("% of attempts use its tables");
		else
			neighbourX = int.MinValue;

		for(int c=0; c < SpawningConfig.CATEGORY_COUNT; c++){
			def = spawner.GetConfig().byCategory[c];

			if(def == null)
				continue;

			table = regions.GetTable(layer, (SpawnCategory)c, regionX, regionZ);
			regions.GetNoise((SpawnCategory)c, regionX, regionZ, out danger, out wildness);
			inCell = spawner.CountInCell(layer, cellX, cellZ, (SpawnCategory)c, -1, out ofDefinition);
			spawner.GetStats((SpawnCategory)c, out attempts, out spawns);

			builder.Append("\n").Append(def.name).Append(": ").Append(table == null ? "no table" : table.name)
				.Append(" (danger ").Append(danger.ToString("0.00")).Append(", wildness ").Append(wildness.ToString("0.00")).Append(')');

			if(neighbourX != int.MinValue){
				neighbourTable = regions.GetTable(layer, (SpawnCategory)c, neighbourX, neighbourZ);
				builder.Append(", neighbour ").Append(neighbourTable == null ? "no table" : neighbourTable.name);
			}

			builder.Append("\n  In cell: ").Append(inCell).Append('/').Append(def.capPerCell);

			if(table != null){
				foreach(SpawnRule rule in table.rules){
					if(rule.capPerCell <= 0)
						continue;

					spawner.CountInCell(layer, cellX, cellZ, (SpawnCategory)c, rule.definition.id, out ofDefinition);
					builder.Append(", ").Append(rule.entity).Append(' ').Append(ofDefinition).Append('/').Append(rule.capPerCell);
				}
			}

			builder.Append("\n  Last minute: ").Append(attempts).Append(" attempts, ").Append(spawns).Append(" spawned");
		}

		spawner.GetLight().Estimate(x, y, z, out natural, out extra);
		builder.Append("\nLight here (estimate): natural ").Append(natural).Append(", extra ").Append(extra)
			.Append(". Time ").Append(context.cl.time.hours.ToString("00")).Append(':').Append(context.cl.time.minutes.ToString("00"));

		return ConsoleCommandResult.Ok(builder.ToString());
	}
}
