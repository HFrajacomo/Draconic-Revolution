using System;
using System.Collections.Generic;
using UnityEngine;
using Unity.Mathematics;

/*
Everything that describes a kind of entity, read from Resources/Entities/<name>.json by the EntityLoader
	Shared by every entity of the kind and never changed after loading
	Durations in JSON are in seconds and are converted to ticks here, so definitions don't depend on the tick rate
	See Game Details/Entity_AI.md and SOPs/add_new_entity.md
*/
[AIDocument("Entities", "Entities/", "ENTITY_LIST.txt", true)]
[AIDoc("A kind of entity (a monster, the dropped item, the player): its body, senses, brain, stats and model. One file per kind in Resources/Entities, listed in ENTITY_LIST.txt")]
[Serializable]
public class EntityDefinition{
	[AIDoc("Must match the file's name and its line in ENTITY_LIST.txt")]
	public string name;
	[AIDoc("EntityType it's stored, saved and sent to clients as"), AIEnum("PLAYER", "MOB", "DROP")]
	public string entityType;
	[AIDoc("Size of the body in blocks. The position is the middle of its feet")]
	public Vector3 hitbox;
	[AIDoc("Tolerance around the hitbox for collisions")]
	public float skinWidth;
	[AIDoc("Where it sees from, relative to its position")]
	public Vector3 eyeOffset;
	[AIDoc("Despawns after this long. 0: never despawns by age")]
	public float lifespanSeconds;
	[AIDoc("How the pathfinder plans its paths. Left out: it never asks for paths"), AIOptional]
	public PathingProfile pathing;
	[AIDoc("How clients draw and animate it. Left out: clients don't draw it from a model"), AIOptional]
	public ModelDescriptor model;
	// MOBs only: the stats every MOB of the kind starts with (see MonsterSheet)
	[AIDoc("The stats every MOB of the kind starts with (MonsterSheet). MOBs only, and they need them"), AIOptional]
	public MonsterStats stats;
	// MOBs only: how it dies (fall animation, lying, sinking). Values left out use COMBAT.json. See DeathSettings
	[AIDoc("MOBs only: how it dies (death animation, lying, sinking into the ground). Values left out use COMBAT.json"), AIOptional]
	public DeathSettings death;
	// SAVE (default) or DESPAWN: what happens to it when its chunk leaves every player's render distance. See EntityUnloadBehaviour
	[AIDoc("SAVE (default) or DESPAWN: what happens to it when its chunk leaves every player's render distance"), AIEnum(typeof(EntityUnloadBehaviour)), AIOptional]
	public string onUnload;
	// MOBs only: HOSTILE, PASSIVE, AMBIENT or AQUATIC. MOBs without it never spawn naturally. See SpawnCategory
	[AIDoc("MOBs only: the category it spawns naturally in. Left out: only spawned by commands"), AIEnum(typeof(SpawnCategory)), AIOptional]
	public string spawnCategory;
	// Blocks. 0: always simulated. Otherwise it stops (dormant) while no player is this close. See EntityHandler_Server.UpdateDormancy
	[AIDoc("Stops (dormant, costs nothing) while no player is this close. 0: always simulated")]
	public float activationRadius;
	// Blocks. MOBs with a WalkerBody closer than this push each other apart. 0: off
	[AIDoc("MOBs with a WalkerBody closer than this push each other apart. 0: off")]
	public float separationRadius;
	// A faction of Resources/Combat/FACTIONS.json. Decides who it attacks and who can hit it (TargetResolver). Left out: NEUTRAL to everything
	[AIDoc("Faction of FACTIONS.json: decides who it attacks and who can hit it. Left out: NEUTRAL to everything"), AIRef("FACTION"), AIOptional]
	public string faction;
	// Takes no damage at all (quest characters). See TargetResolver
	[AIDoc("Takes no damage at all. Immortal entities (stats.isImmortal) are hit but never die"), AIOptional]
	public bool invulnerable;
	// Changes the damage type and element of attacks this kind uses, without touching the attack files. See AttackOverride
	[AIDoc("Changes the damage type and element of attacks this entity uses, without touching the attack files. MOBs only"), AIOptional]
	public AttackOverride[] attackOverrides = new AttackOverride[0];

	[NonSerialized] public ushort id;
	[NonSerialized] public EntityType type;
	[NonSerialized] public EntityHitbox entityHitbox;
	[NonSerialized] public EntityUnloadBehaviour unloadBehaviour;
	[NonSerialized] public SpawnCategory spawnCategoryType;
	[NonSerialized] public bool hasSpawnCategory;
	[NonSerialized] public int lifespanTicks;
	// Index in the FactionTable. -1: no faction
	[NonSerialized] public int factionIndex = -1;
	[AIDoc("How it moves through the world. Left out: an ExternalBody (moved by someone else)"), AIChild("body"), AIOptional]
	[NonSerialized] public EntityBody body;
	[AIDoc("The voxels around it that it knows about. Left out: it knows none"), AIChild("terrainVision"), AIOptional]
	[NonSerialized] public TerrainVision terrainVision;
	[AIDoc("How it sees other entities. States turn them on by name"), AIChild, AIOptional]
	[NonSerialized] public PerceptionProfile[] perception;
	[AIDoc("Decides what it does from what happens to it"), AIChild("brain")]
	[NonSerialized] public AIBrain brain;
	[AIDoc("The ways its body can move. The pathfinder and the body both follow them"), AIChild("movement"), AIOptional]
	[NonSerialized] public MovementCapability[] movement;
	// Movement capabilities of each kind, null when the definition doesn't have it
	[NonSerialized] public MV_Walk walk;
	[NonSerialized] public MV_Jump jump;
	[NonSerialized] public MV_Fall fall;
	// JsonUtility always creates nested objects, so these tell if the JSON actually had them
	[NonSerialized] public bool hasPathing;
	[NonSerialized] public bool hasModel;
	[NonSerialized] public bool hasStats;
	[NonSerialized] public bool hasDeath;
	// Delay of each age timer (TR_Age), in ticks. Indexes are the timer indexes of EntityTimers
	[NonSerialized] public int[] ageTimerTicks = new int[0];
	[NonSerialized] private List<int> ageTimerBuilder;

	// Perceptions are selected by bits of a uint
	private static readonly int MAX_PERCEPTIONS = 32;


	public static int SecondsToTicks(float seconds){
		if(seconds <= 0f)
			return 0;

		return Mathf.Max(1, Mathf.RoundToInt(seconds * TimeOfDay.tickRate));
	}

	// Reads a definition file. Polymorphic parts are created through the AITypeRegistry
	public static EntityDefinition Deserialize(string rawJson, string fileName){
		string json = JsonFormatter.RemoveComments(rawJson);
		EntityDefinition definition = JsonUtility.FromJson<EntityDefinition>(json);
		List<string> elements;
		string value;

		PolymorphicJson.WarnUnknownKeys(json, typeof(EntityDefinition), fileName, "body", "terrainVision", "perception", "brain", "movement");

		definition.hasPathing = PolymorphicJson.GetValue(json, "pathing") != null;
		definition.hasModel = PolymorphicJson.GetValue(json, "model") != null;

		if(!definition.hasPathing)
			definition.pathing = null;
		if(!definition.hasModel)
			definition.model = null;
		else
			PolymorphicJson.WarnUnknownKeys(PolymorphicJson.GetValue(json, "model"), typeof(ModelDescriptor), fileName + ".model");

		value = PolymorphicJson.GetValue(json, "stats");
		definition.hasStats = value != null;

		if(!definition.hasStats)
			definition.stats = null;
		else{
			PolymorphicJson.WarnUnknownKeys(value, typeof(MonsterStats), fileName + ".stats");
			definition.stats.ReadPresentKeys(value);
		}

		if(definition.attackOverrides == null)
			definition.attackOverrides = new AttackOverride[0];

		elements = PolymorphicJson.SplitArray(PolymorphicJson.GetValue(json, "attackOverrides"));

		for(int i=0; i < elements.Count; i++)
			PolymorphicJson.WarnUnknownKeys(elements[i], typeof(AttackOverride), $"{fileName}.attackOverrides[{i}]");

		value = PolymorphicJson.GetValue(json, "death");
		definition.hasDeath = value != null;

		if(definition.death == null)
			definition.death = new DeathSettings();
		if(definition.hasDeath)
			PolymorphicJson.WarnUnknownKeys(value, typeof(DeathSettings), fileName + ".death");

		definition.death.ReadPresentKeys(value);

		value = PolymorphicJson.GetValue(json, "body");
		definition.body = value == null ? new ExternalBody() : AITypeRegistry.CreateBody(value, fileName + ".body");

		value = PolymorphicJson.GetValue(json, "terrainVision");
		definition.terrainVision = value == null ? null : AITypeRegistry.CreateTerrainVision(value, fileName + ".terrainVision");

		elements = PolymorphicJson.SplitArray(PolymorphicJson.GetValue(json, "movement"));
		definition.movement = new MovementCapability[elements.Count];

		for(int i=0; i < elements.Count; i++)
			definition.movement[i] = AITypeRegistry.CreateMovement(elements[i], $"{fileName}.movement[{i}]");

		elements = PolymorphicJson.SplitArray(PolymorphicJson.GetValue(json, "perception"));
		definition.perception = new PerceptionProfile[elements.Count];

		for(int i=0; i < elements.Count; i++)
			definition.perception[i] = PerceptionProfile.Deserialize(elements[i], $"{fileName}.perception[{i}]");

		value = PolymorphicJson.GetValue(json, "brain");

		if(value == null)
			throw new DeserializationErrorException($"[EntityDefinition] {fileName} has no brain");

		definition.brain = AITypeRegistry.CreateBrain(value, fileName + ".brain");

		return definition;
	}

	// Resolves names and converts units. Runs after every loader is done, so voxels and items can be referenced
	public void PostDeserialize(){
		EntityType parsedType;

		if(!Enum.TryParse(this.entityType, out parsedType) || parsedType == EntityType.VOXEL)
			throw new DeserializationErrorException($"[EntityDefinition] {this.name}: entityType {this.entityType} isn't an entity type");

		this.type = parsedType;
		this.entityHitbox = new EntityHitbox(new float3(this.hitbox.x, this.hitbox.y, this.hitbox.z), this.skinWidth);

		if(string.IsNullOrEmpty(this.onUnload))
			this.unloadBehaviour = EntityUnloadBehaviour.SAVE;
		else if(this.type == EntityType.PLAYER)
			throw new DeserializationErrorException($"[EntityDefinition] {this.name}: players are saved in their own files, so they can't have onUnload");
		else if(!Enum.TryParse(this.onUnload, out this.unloadBehaviour) || !Enum.IsDefined(typeof(EntityUnloadBehaviour), this.unloadBehaviour))
			throw new DeserializationErrorException($"[EntityDefinition] {this.name}: onUnload {this.onUnload} isn't SAVE or DESPAWN");

		// Players have a CharacterSheet. Only monsters are built from stats, and they need them
		if(this.type == EntityType.MOB && !this.hasStats)
			throw new DeserializationErrorException($"[EntityDefinition] {this.name}: MOBs need stats");
		if(this.type != EntityType.MOB && this.hasStats)
			throw new DeserializationErrorException($"[EntityDefinition] {this.name}: only MOBs have stats");
		if(this.hasStats)
			this.stats.PostDeserialize(this);

		// Every MOB dies the same way (AbstractAI.TickDeath), tuned by its death block or COMBAT.json
		if(this.type != EntityType.MOB && this.hasDeath)
			throw new DeserializationErrorException($"[EntityDefinition] {this.name}: only MOBs die with a death animation, so only they have a death block");
		if(this.type == EntityType.MOB)
			this.death.PostDeserialize(this);
		else
			this.death = null;

		this.hasSpawnCategory = !string.IsNullOrEmpty(this.spawnCategory);

		if(this.hasSpawnCategory && this.type != EntityType.MOB)
			throw new DeserializationErrorException($"[EntityDefinition] {this.name}: only MOBs spawn naturally, so only they have a spawnCategory");
		if(this.hasSpawnCategory && (!Enum.TryParse(this.spawnCategory, out this.spawnCategoryType) || !Enum.IsDefined(typeof(SpawnCategory), this.spawnCategoryType)))
			throw new DeserializationErrorException($"[EntityDefinition] {this.name}: spawnCategory {this.spawnCategory} isn't HOSTILE, PASSIVE, AMBIENT or AQUATIC");
		this.lifespanTicks = SecondsToTicks(this.lifespanSeconds);
		this.factionIndex = string.IsNullOrEmpty(this.faction) ? -1 : FactionTable.GetIndex(this.faction, $"Entity {this.name}");

		if(this.activationRadius < 0f || this.separationRadius < 0f)
			throw new DeserializationErrorException($"[EntityDefinition] {this.name}: activationRadius and separationRadius can't be negative");

		// Movement first: terrain vision, body, pathing and actions read it
		foreach(MovementCapability capability in this.movement){
			capability.PostDeserialize(this);

			if(capability is MV_Walk)
				this.walk = (MV_Walk)SetOnce(this.walk, capability);
			else if(capability is MV_Jump)
				this.jump = (MV_Jump)SetOnce(this.jump, capability);
			else if(capability is MV_Fall)
				this.fall = (MV_Fall)SetOnce(this.fall, capability);
		}

		if(this.perception.Length > MAX_PERCEPTIONS)
			throw new DeserializationErrorException($"[EntityDefinition] {this.name} has more than {MAX_PERCEPTIONS} perceptions");

		for(int i=0; i < this.perception.Length; i++){
			if(string.IsNullOrEmpty(this.perception[i].name))
				throw new DeserializationErrorException($"[EntityDefinition] {this.name}: perception {i} has no name");

			for(int j=0; j < i; j++){
				if(this.perception[j].name == this.perception[i].name)
					throw new DeserializationErrorException($"[EntityDefinition] {this.name}: perception {this.perception[i].name} is declared twice");
			}

			this.perception[i].PostDeserialize(this);
		}

		// Bodies read the terrain vision
		if(this.terrainVision != null)
			this.terrainVision.PostDeserialize(this);

		this.body.PostDeserialize(this);

		if(this.hasPathing)
			this.pathing.PostDeserialize(this);

		if(this.hasModel)
			this.model.PostDeserialize(this);

		// Before the brain: its Attack actions and triggers take the overridden attacks (GetAttack)
		if(this.attackOverrides.Length > 0 && this.type != EntityType.MOB)
			throw new DeserializationErrorException($"[EntityDefinition] {this.name}: only MOBs attack through Attack actions, so only they have attackOverrides");

		for(int i=0; i < this.attackOverrides.Length; i++){
			this.attackOverrides[i].PostDeserialize(this, i);

			for(int j=0; j < i; j++){
				if(this.attackOverrides[j].attack == this.attackOverrides[i].attack)
					throw new DeserializationErrorException($"[EntityDefinition] {this.name}: attack {this.attackOverrides[i].attack} is overridden twice");
			}
		}

		// Triggers register their age timers here
		this.ageTimerBuilder = new List<int>();
		this.brain.PostDeserialize(this);
		this.ageTimerTicks = this.ageTimerBuilder.ToArray();
		this.ageTimerBuilder = null;

		foreach(AttackOverride attackOverride in this.attackOverrides){
			if(!attackOverride.used)
				Debug.LogWarning($"[EntityDefinition] {this.name}: attackOverrides has {attackOverride.attack}, but no Attack action or TargetInRange trigger of its brain uses it");
		}

		// Stances and expressions of the brain states (needs the states' parents)
		if(this.hasModel)
			this.model.ResolveStates(this);
	}

	// Frees the native memory of the definition (Server only)
	public void Dispose(){
		if(this.hasPathing)
			this.pathing.Dispose();
	}

	/*
	The attack this kind of entity uses for a name: its variant when attackOverrides has it (AttackOverride), else the attack itself
		Actions and triggers that use attacks ask here in their PostDeserialize, so overrides reach them. Throws when the attack doesn't exist
	*/
	public AttackDefinition GetAttack(string attackName, string context){
		for(int i=0; i < this.attackOverrides.Length; i++){
			if(this.attackOverrides[i].attack == attackName){
				this.attackOverrides[i].used = true;
				return this.attackOverrides[i].variant;
			}
		}

		return AttackLoader.Find(attackName, context);
	}

	public int GetPerceptionIndex(string perceptionName){
		for(int i=0; i < this.perception.Length; i++){
			if(this.perception[i].name == perceptionName)
				return i;
		}

		throw new DeserializationErrorException($"[EntityDefinition] {this.name}: perception {perceptionName} doesn't exist");
	}

	// Adds an age timer and returns its index
	public int RegisterAgeTimer(float seconds){
		if(this.ageTimerBuilder == null)
			throw new DeserializationErrorException($"[EntityDefinition] {this.name}: age timers can only be registered while loading");
		if(this.ageTimerBuilder.Count >= ushort.MaxValue)
			throw new DeserializationErrorException($"[EntityDefinition] {this.name} has too many age timers");

		this.ageTimerBuilder.Add(SecondsToTicks(seconds));
		return this.ageTimerBuilder.Count - 1;
	}

	private MovementCapability SetOnce(MovementCapability current, MovementCapability capability){
		if(current != null)
			throw new DeserializationErrorException($"[EntityDefinition] {this.name}: movement {capability.type} is declared twice");

		return capability;
	}
}
