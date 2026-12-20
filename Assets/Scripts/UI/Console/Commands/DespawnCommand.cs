using System;
using System.Collections.Generic;
using UnityEngine;

/*
Despawn <entity|all> [radius]: removes the MOBs around the player, from the world and from every client
	entity is the name of a MOB definition (case-insensitive), or all for every MOB. radius is in blocks, DEFAULT_RADIUS if left out
*/
public class DespawnCommand : ConsoleCommand {
	private static readonly string ALL = "all";
	private static readonly float DEFAULT_RADIUS = 32f;
	private static readonly float MAX_RADIUS = 1024f;

	private List<MobAI> cachedMobs = new List<MobAI>();

	public DespawnCommand() : base("Despawn",
		"Removes the MOBs around you",
		true,
		new ConsoleParameter("entity", "Name of the MOB to remove, or all", GetOptions),
		new ConsoleParameter("radius", "Distance in blocks, up to " + MAX_RADIUS + ". " + DEFAULT_RADIUS + " if left out", optional:true)){}

	private static string[] GetOptions(){
		string[] mobs = EntityLoader.GetNames(EntityType.MOB);
		string[] options = new string[mobs.Length + 1];

		options[0] = ALL;
		Array.Copy(mobs, 0, options, 1, mobs.Length);
		return options;
	}

	protected override bool ValidateArguments(string[] args, out string error){
		float radius;

		if(!IsAll(args[0]) && SpawnCommand.FindMob(args[0]) == null){
			error = "\"" + args[0] + "\" is not a MOB. Use all or one of: " + string.Join(", ", EntityLoader.GetNames(EntityType.MOB));
			return false;
		}

		if(args.Length > 1 && (!float.TryParse(args[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out radius) || radius <= 0f || radius > MAX_RADIUS)){
			error = "\"" + args[1] + "\" is not a radius from 1 to " + MAX_RADIUS;
			return false;
		}

		error = null;
		return true;
	}

	public override ConsoleCommandResult ExecuteServer(string[] args, ServerCommandContext context){
		EntityDefinition definition = IsAll(args[0]) ? null : SpawnCommand.FindMob(args[0]);
		float radius = args.Length > 1 ? float.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture) : DEFAULT_RADIUS;
		PlayerData pdat;
		Vector3 center, delta;
		int removed = 0;

		if(!context.cl.regionHandler.allPlayerData.TryGetValue(context.accountID, out pdat))
			return ConsoleCommandResult.Fail("Your position isn't known yet");

		center = new Vector3(pdat.posX, pdat.posY, pdat.posZ);

		// Despawning changes the list of MOBs
		this.cachedMobs.Clear();
		this.cachedMobs.AddRange(context.server.entityHandler.GetMobs());

		foreach(MobAI mob in this.cachedMobs){
			if(definition != null && mob.definition != definition)
				continue;

			delta = mob.position - center;

			if(delta.sqrMagnitude > radius*radius)
				continue;

			mob.Despawn();
			removed++;
		}

		this.cachedMobs.Clear();

		return ConsoleCommandResult.Ok("Removed " + removed + (definition == null ? " MOBs" : " " + definition.name));
	}

	private static bool IsAll(string text){
		return string.Equals(text, ALL, StringComparison.OrdinalIgnoreCase);
	}
}
