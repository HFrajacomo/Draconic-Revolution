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
[Serializable]
public class EntityDefinition{
	public string name;
	public string entityType;
	public Vector3 hitbox;
	public float skinWidth;
	public Vector3 eyeOffset;
	public float lifespanSeconds;
	public PathingProfile pathing;
	public ModelDescriptor model;

	[NonSerialized] public ushort id;
	[NonSerialized] public EntityType type;
	[NonSerialized] public EntityHitbox entityHitbox;
	[NonSerialized] public int lifespanTicks;
	[NonSerialized] public EntityBody body;
	[NonSerialized] public TerrainVision terrainVision;
	[NonSerialized] public PerceptionProfile[] perception;
	[NonSerialized] public AIBrain brain;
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

		PolymorphicJson.WarnUnknownKeys(json, typeof(EntityDefinition), fileName, "body", "terrainVision", "perception", "brain");

		value = PolymorphicJson.GetValue(json, "body");
		definition.body = value == null ? new ExternalBody() : AITypeRegistry.CreateBody(value, fileName + ".body");

		value = PolymorphicJson.GetValue(json, "terrainVision");
		definition.terrainVision = value == null ? null : AITypeRegistry.CreateTerrainVision(value, fileName + ".terrainVision");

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
		this.lifespanTicks = SecondsToTicks(this.lifespanSeconds);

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

		// Triggers register their age timers here
		this.ageTimerBuilder = new List<int>();
		this.brain.PostDeserialize(this);
		this.ageTimerTicks = this.ageTimerBuilder.ToArray();
		this.ageTimerBuilder = null;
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
}
