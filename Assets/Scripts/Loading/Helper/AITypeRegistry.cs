/*
Creates the polymorphic parts of an EntityDefinition and of spawn tables from the "type" field of their JSON
	Every class is listed in one of the tables below (AITypeTable): there is no reflection at runtime, so IL2CPP keeps working
	New types: Add<T> them to their table, give the class and each JSON field an [AIDoc] (and [AIChild], [AIRef], [AIEnum] or [AIOptional]
	where they apply), and document them in Game Details/Entity_AI.md. The AI Editor (DevScripts/AIEditor) picks them up after the next compile
*/
public static class AITypeRegistry{
	public static readonly AITypeTable<EntityBody> BODIES = new AITypeTable<EntityBody>("body", "body")
		.Add<ProjectileBody>("ProjectileBody")
		.Add<ExternalBody>("ExternalBody")
		.Add<WalkerBody>("WalkerBody");

	public static readonly AITypeTable<TerrainVision> TERRAIN_VISIONS = new AITypeTable<TerrainVision>("terrainVision", "terrainVision")
		.Add<PointTerrainVision>("Point")
		.Add<BoxTerrainVision>("Box");

	public static readonly AITypeTable<EntityFilter> FILTERS = new AITypeTable<EntityFilter>("filter", "filter")
		.Add<EF_MergeableStack>("MergeableStack")
		.Add<EF_PickupableDrop>("PickupableDrop");

	public static readonly AITypeTable<AITrigger> TRIGGERS = new AITypeTable<AITrigger>("trigger", "trigger")
		.Add<TR_SeesEntity>("SeesEntity")
		.Add<TR_Age>("Age")
		.Add<TR_BodyLanded>("BodyLanded")
		.Add<TR_BodyAirborne>("BodyAirborne")
		.Add<TR_PickedUp>("PickedUp")
		.Add<TR_ActionFinished>("ActionFinished")
		.Add<TR_TargetLost>("TargetLost");

	public static readonly AITypeTable<AIAction> ACTIONS = new AITypeTable<AIAction>("action", "action")
		.Add<AA_Despawn>("Despawn")
		.Add<AA_Idle>("Idle")
		.Add<AA_MergeStack>("MergeStack")
		.Add<AA_PickupItem>("PickupItem")
		.Add<AA_ClearOwner>("ClearOwner")
		.Add<AA_PickupFlight>("PickupFlight")
		.Add<AA_SetTarget>("SetTarget")
		.Add<AA_ClearTarget>("ClearTarget")
		.Add<AA_Wander>("Wander")
		.Add<AA_GoToEntity>("GoToEntity");

	public static readonly AITypeTable<MovementCapability> MOVEMENT = new AITypeTable<MovementCapability>("movement", "movement")
		.Add<MV_Walk>("Walk")
		.Add<MV_Jump>("Jump")
		.Add<MV_Fall>("Fall");

	public static readonly AITypeTable<StateSelector> SELECTORS = new AITypeTable<StateSelector>("selector", "selector")
		.Add<TriggerSelector>("Triggers");

	// Conditions of spawn rules (Resources/Spawning/Tables). Any and Not read their own children in Parse
	public static readonly AITypeTable<SpawnCondition> SPAWN_CONDITIONS = new AITypeTable<SpawnCondition>("spawnCondition", "spawn condition")
		.Add<SC_Biome>("Biome")
		.Add<SC_Height>("Height")
		.Add<SC_Light>("Light")
		.Add<SC_TimeOfDay>("TimeOfDay")
		.Add<SC_GroundBlock>("GroundBlock")
		.Add<SC_Any>("Any", "conditions")
		.Add<SC_Not>("Not", "condition");

	public static readonly AITypeTable<AIBrain> BRAINS = new AITypeTable<AIBrain>("brain", "brain")
		.Add<HierarchicalStateMachineBrain>("StateMachine", "selector", "anyState", "states");

	// Every kind, for the AI Editor's schema
	public static readonly AITypeTable[] KINDS = {BODIES, TERRAIN_VISIONS, FILTERS, TRIGGERS, ACTIONS, MOVEMENT, SELECTORS, SPAWN_CONDITIONS, BRAINS};


	public static EntityBody CreateBody(string json, string context){return BODIES.Create(json, context);}
	public static TerrainVision CreateTerrainVision(string json, string context){return TERRAIN_VISIONS.Create(json, context);}
	public static EntityFilter CreateFilter(string json, string context){return FILTERS.Create(json, context);}
	public static AITrigger CreateTrigger(string json, string context){return TRIGGERS.Create(json, context);}
	public static AIAction CreateAction(string json, string context){return ACTIONS.Create(json, context);}
	public static MovementCapability CreateMovement(string json, string context){return MOVEMENT.Create(json, context);}
	public static StateSelector CreateSelector(string json, string context){return SELECTORS.Create(json, context);}

	public static SpawnCondition CreateSpawnCondition(string json, string context){
		SpawnCondition condition = SPAWN_CONDITIONS.Create(json, context);

		condition.Parse(json, context);
		return condition;
	}

	public static AIBrain CreateBrain(string json, string context){
		AIBrain brain = BRAINS.Create(json, context);

		brain.Parse(json, context);
		return brain;
	}
}
