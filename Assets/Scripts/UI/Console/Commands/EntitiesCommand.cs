using System.Collections.Generic;
using System.Text;

/*
Entities: prints the state of the Server's entity simulation
	How many entities of each type exist and how many are awake, the dormant MOBs, MOBs by kind, and the work of the PathScheduler
*/
public class EntitiesCommand : ConsoleCommand {
	private static readonly EntityType[] TYPES = {EntityType.PLAYER, EntityType.NPC, EntityType.MOB, EntityType.OBJECT, EntityType.DROP};

	private Dictionary<string, int> cachedKinds = new Dictionary<string, int>();

	public EntitiesCommand() : base("Entities",
		"Shows how many entities exist and are awake, the dormant MOBs and the pathfinding work",
		true){}

	public override ConsoleCommandResult ExecuteServer(string[] args, ServerCommandContext context){
		EntityHandler_Server handler = context.server.entityHandler;
		EntityRegistry registry = handler.registry;
		PathScheduler paths = handler.paths;
		StringBuilder builder = new StringBuilder();

		builder.Append("Entities: ").Append(registry.Count).Append(" (tick ").Append(handler.currentTick).Append(')');

		foreach(EntityType type in TYPES){
			builder.Append("\n  ").Append(type).Append(": ").Append(registry.CountOf(type))
				.Append(", awake ").Append(registry.ActiveCount(type));
		}

		builder.Append("\nDormant MOBs: ").Append(handler.GetDormantMobCount()).Append(" (updated every 0.5 s)");

		this.cachedKinds.Clear();

		foreach(MobAI mob in handler.GetMobs()){
			int amount;

			this.cachedKinds.TryGetValue(mob.definition.name, out amount);
			this.cachedKinds[mob.definition.name] = amount + 1;
		}

		if(this.cachedKinds.Count > 0){
			builder.Append("\nMOBs by kind:");

			foreach(KeyValuePair<string, int> kind in this.cachedKinds)
				builder.Append("\n  ").Append(kind.Key).Append(": ").Append(kind.Value);
		}

		builder.Append("\nPaths: ").Append(paths.GetQueueLength()).Append(" waiting, ")
			.Append(paths.startedLastTick).Append(" started in the last tick (at most ").Append(PathScheduler.MAX_PATHS_PER_TICK).Append(')');

		builder.Append("\n  Searched: ").Append(paths.totalPaths).Append(", failed: ").Append(paths.totalFailed);

		if(paths.totalPaths > 0){
			builder.Append("\n  Average: ").Append((paths.totalNodes / paths.totalPaths)).Append(" nodes, ")
				.Append((paths.totalSnapshotMilliseconds / paths.totalPaths).ToString("0.000")).Append(" ms copying the terrain (main thread)");
		}

		return ConsoleCommandResult.Ok(builder.ToString());
	}
}
