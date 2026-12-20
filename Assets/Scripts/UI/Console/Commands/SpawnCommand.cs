using System;
using UnityEngine;
using Unity.Mathematics;

/*
Spawn <entity> [count]: spawns MOBs 3 blocks in front of the player, on the ground, facing the player
	entity is the name of a MOB definition (Resources/Entities), case-insensitive. count goes from 1 to MAX_COUNT
	Several MOBs are spread around that point. Each one goes on the first spot of its column, from a little above the player's feet
	down, with ground under it and room for its body. Columns with no such spot are skipped
*/
public class SpawnCommand : ConsoleCommand {
	private static readonly int MAX_COUNT = 32;
	private static readonly float DISTANCE = 3f;
	// Highest and lowest spots searched, in blocks from the player's feet
	private static readonly int SEARCH_UP = 3;
	private static readonly int SEARCH_DOWN = 8;
	// Spread of a group: radius growth per MOB (sunflower pattern)
	private static readonly float SPREAD = 0.8f;
	private static readonly float GOLDEN_ANGLE = 2.39996f;

	public SpawnCommand() : base("Spawn",
		"Spawns MOBs 3 blocks in front of you, on the ground",
		true,
		new ConsoleParameter("entity", "Name of the MOB to spawn", () => EntityLoader.GetNames(EntityType.MOB)),
		new ConsoleParameter("count", "How many to spawn, from 1 to " + MAX_COUNT + ". 1 if left out", optional:true)){}

	protected override bool ValidateArguments(string[] args, out string error){
		int count;

		if(FindMob(args[0]) == null){
			error = "\"" + args[0] + "\" is not a MOB. Use one of: " + string.Join(", ", EntityLoader.GetNames(EntityType.MOB));
			return false;
		}

		if(args.Length > 1 && (!int.TryParse(args[1], out count) || count < 1 || count > MAX_COUNT)){
			error = "\"" + args[1] + "\" is not a count from 1 to " + MAX_COUNT;
			return false;
		}

		error = null;
		return true;
	}

	public override ConsoleCommandResult ExecuteServer(string[] args, ServerCommandContext context){
		EntityDefinition definition = FindMob(args[0]);
		EntityHandler_Server handler = context.server.entityHandler;
		PlayerData pdat;
		int count = args.Length > 1 ? int.Parse(args[1]) : 1;
		int spawned = 0;
		float yaw, angle, radius;
		Vector3 center, point, feet;

		if(!context.cl.regionHandler.allPlayerData.TryGetValue(context.accountID, out pdat))
			return ConsoleCommandResult.Fail("Your position isn't known yet");

		yaw = pdat.dirY;
		center = new Vector3(pdat.posX, pdat.posY, pdat.posZ) + new Vector3(Mathf.Sin(yaw * Mathf.Deg2Rad), 0f, Mathf.Cos(yaw * Mathf.Deg2Rad)) * DISTANCE;
		handler.terrain.Invalidate();

		for(int i=0; i < count; i++){
			angle = i * GOLDEN_ANGLE;
			radius = SPREAD * Mathf.Sqrt(i);
			point = center + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * radius;

			if(!FindGround(handler.terrain, definition, point, pdat.posY, out feet))
				continue;

			handler.SpawnMob(definition, new float3(feet.x, feet.y, feet.z), yaw + 180f, 0, true);
			spawned++;
		}

		if(spawned == 0)
			return ConsoleCommandResult.Fail("There is no room for " + definition.name + " in front of you");

		return ConsoleCommandResult.Ok("Spawned " + spawned + " " + definition.name + (spawned < count ? " (" + (count - spawned) + " had no room)" : ""));
	}

	// MOB definition with that name, ignoring case. Null if there is none
	public static EntityDefinition FindMob(string name){
		foreach(string mob in EntityLoader.GetNames(EntityType.MOB)){
			if(string.Equals(mob, name, StringComparison.OrdinalIgnoreCase))
				return EntityLoader.GetDefinition(mob);
		}

		return null;
	}

	/*
	First spot of the column of point, from above the player's feet down, where the body fits over solid ground
		The MOB is kept near the middle of the voxel, so its hitbox starts clear of the walls around it
	*/
	private static bool FindGround(TerrainReader terrain, EntityDefinition definition, Vector3 point, float playerY, out Vector3 feet){
		int x = Cell(point.x);
		int z = Cell(point.z);
		int top = Cell(playerY + 0.25f) + SEARCH_UP;
		int bodyCells = Mathf.Max(1, Mathf.CeilToInt(definition.hitbox.y - 0.01f));
		float jitter = Mathf.Max(0f, 0.5f - Mathf.Max(definition.hitbox.x, definition.hitbox.z) * 0.5f - 0.01f);

		feet = Vector3.zero;

		for(int y=top; y >= top - SEARCH_UP - SEARCH_DOWN; y--){
			if(!IsSolid(terrain, x, y - 1, z))
				continue;
			if(!IsFree(terrain, x, y, z, bodyCells))
				continue;

			feet = new Vector3(x + Mathf.Clamp(point.x - x, -jitter, jitter), y - 0.5f + 0.001f, z + Mathf.Clamp(point.z - z, -jitter, jitter));
			return true;
		}

		return false;
	}

	private static bool IsSolid(TerrainReader terrain, int x, int y, int z){
		ushort block;

		return terrain.TryGetBlock(x, y, z, out block) && NavTables.IsSolid(block);
	}

	private static bool IsFree(TerrainReader terrain, int x, int y, int z, int cells){
		ushort block;

		for(int k=0; k < cells; k++){
			if(!terrain.TryGetBlock(x, y + k, z, out block) || NavTables.IsSolid(block) || NavTables.IsLiquid(block))
				return false;
		}

		return true;
	}

	private static int Cell(float value){
		return Mathf.FloorToInt(value + 0.5f);
	}
}
