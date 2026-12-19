/*
Creates the polymorphic parts of an EntityDefinition, of spawn tables and of attacks from the "type" field of their JSON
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
		.Add<EF_PickupableDrop>("PickupableDrop")
		.Add<EF_Relation>("Relation");

	public static readonly AITypeTable<AITrigger> TRIGGERS = new AITypeTable<AITrigger>("trigger", "trigger")
		.Add<TR_SeesEntity>("SeesEntity")
		.Add<TR_Age>("Age")
		.Add<TR_BodyLanded>("BodyLanded")
		.Add<TR_BodyAirborne>("BodyAirborne")
		.Add<TR_PickedUp>("PickedUp")
		.Add<TR_ActionFinished>("ActionFinished")
		.Add<TR_TargetLost>("TargetLost")
		.Add<TR_TargetInRange>("TargetInRange")
		.Add<TR_Hurt>("Hurt")
		.Add<TR_Staggered>("Staggered");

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
		.Add<AA_GoToEntity>("GoToEntity")
		.Add<AA_Attack>("Attack");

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

	// Attacks (Resources/Combat/Attacks): how they reach targets, what they do, and the parts of their amounts
	public static readonly AITypeTable<AttackDelivery> DELIVERIES = new AITypeTable<AttackDelivery>("delivery", "delivery")
		.Add<AD_Melee>("Melee")
		.Add<AD_Projectile>("Projectile");

	public static readonly AITypeTable<AttackEffect> ATTACK_EFFECTS = new AITypeTable<AttackEffect>("attackEffect", "attack effect")
		.Add<AE_Damage>("Damage", "terms")
		.Add<AE_Heal>("Heal", "terms")
		.Add<AE_Knockback>("Knockback");

	public static readonly AITypeTable<DamageTerm> DAMAGE_TERMS = new AITypeTable<DamageTerm>("damageTerm", "damage term")
		.Add<DT_Attribute>("Attribute")
		.Add<DT_Fixed>("Fixed")
		.Add<DT_WeaponDamage>("WeaponDamage");

	// Every kind, for the AI Editor's schema
	public static readonly AITypeTable[] KINDS = {BODIES, TERRAIN_VISIONS, FILTERS, TRIGGERS, ACTIONS, MOVEMENT, SELECTORS, SPAWN_CONDITIONS, BRAINS,
		DELIVERIES, ATTACK_EFFECTS, DAMAGE_TERMS};


	public static EntityBody CreateBody(string json, string context){return BODIES.Create(json, context);}
	public static TerrainVision CreateTerrainVision(string json, string context){return TERRAIN_VISIONS.Create(json, context);}
	public static EntityFilter CreateFilter(string json, string context){return FILTERS.Create(json, context);}
	public static AITrigger CreateTrigger(string json, string context){return TRIGGERS.Create(json, context);}
	public static AIAction CreateAction(string json, string context){return ACTIONS.Create(json, context);}
	public static MovementCapability CreateMovement(string json, string context){return MOVEMENT.Create(json, context);}
	public static StateSelector CreateSelector(string json, string context){return SELECTORS.Create(json, context);}
	public static AttackDelivery CreateDelivery(string json, string context){return DELIVERIES.Create(json, context);}
	public static DamageTerm CreateDamageTerm(string json, string context){return DAMAGE_TERMS.Create(json, context);}

	public static AttackEffect CreateAttackEffect(string json, string context){
		AttackEffect effect = ATTACK_EFFECTS.Create(json, context);

		effect.Parse(json, context);
		return effect;
	}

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
