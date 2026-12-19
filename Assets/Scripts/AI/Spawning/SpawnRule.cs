using System;
using System.Collections.Generic;

/*
One rule of a spawn table: which MOB, how often (weight), how many together, where it stands and when it may appear
	conditions are ANDed. They're sorted cheapest first at load, so the light estimate only runs for spots that passed the rest
	A Height condition at the top level of conditions also limits where the search for a spot starts (see SpawnScheduler)
*/
[AIDoc("Something a spawn table can spawn, with how many, where and under which conditions")]
[Serializable]
public class SpawnRule{
	[AIDoc("Name of a MOB in ENTITY_LIST.txt"), AIRef("MOB")]
	public string entity;
	[AIDoc("Chance of this rule against the other rules of the table")]
	public int weight;
	[AIDoc("Fewest MOBs spawned together")]
	public int groupMin;
	[AIDoc("Most MOBs spawned together (fewer if a cap is reached)")]
	public int groupMax;
	[AIDoc("GROUND (on a solid voxel, caves included), SURFACE (on top of the terrain), AIR (floating) or LIQUID (inside a liquid)"), AIEnum(typeof(SpawnPlacement))]
	public string placement;
	[AIDoc("Most of this entity in a spawn cell, on top of the category cap. 0: only the category cap")]
	public int capPerCell;

	[NonSerialized] public EntityDefinition definition;
	[NonSerialized] public SpawnPlacement placementType;
	[AIDoc("All of them must pass. Tested cheapest first"), AIChild("spawnCondition"), AIOptional]
	[NonSerialized] public SpawnCondition[] conditions;
	// Layer heights the search for a spot stays in (from a top level Height condition, else the whole layer)
	[NonSerialized] public int minLayerY;
	[NonSerialized] public int maxLayerY;
	// Voxels a MOB of this rule needs free above its feet
	[NonSerialized] public int bodyCells;


	public static SpawnRule Deserialize(string json, string context){
		SpawnRule rule = UnityEngine.JsonUtility.FromJson<SpawnRule>(json);
		List<string> elements;

		PolymorphicJson.WarnUnknownKeys(json, typeof(SpawnRule), context, "conditions");

		if(PolymorphicJson.GetValue(json, "groupMin") == null)
			rule.groupMin = 1;
		if(PolymorphicJson.GetValue(json, "groupMax") == null)
			rule.groupMax = rule.groupMin;
		if(PolymorphicJson.GetValue(json, "placement") == null)
			rule.placement = "GROUND";

		elements = PolymorphicJson.SplitArray(PolymorphicJson.GetValue(json, "conditions"));
		rule.conditions = new SpawnCondition[elements.Count];

		for(int i=0; i < elements.Count; i++)
			rule.conditions[i] = AITypeRegistry.CreateSpawnCondition(elements[i], $"{context}.conditions[{i}]");

		return rule;
	}

	// Runs after the EntityLoader, so the entity can be checked
	public void PostDeserialize(SpawnCategory category, string context){
		if(string.IsNullOrEmpty(this.entity) || !EntityLoader.TryGetDefinition(this.entity, out this.definition))
			throw new DeserializationErrorException($"[SpawnRule] {context}: {this.entity} isn't an entity of ENTITY_LIST");
		if(this.definition.type != EntityType.MOB)
			throw new DeserializationErrorException($"[SpawnRule] {context}: {this.entity} isn't a MOB. Only MOBs spawn naturally");
		if(!this.definition.hasSpawnCategory)
			throw new DeserializationErrorException($"[SpawnRule] {context}: {this.entity} has no spawnCategory, so it can't spawn naturally");
		if(this.definition.spawnCategoryType != category)
			throw new DeserializationErrorException($"[SpawnRule] {context}: {this.entity} is {this.definition.spawnCategoryType}, but the table is {category}");
		if(this.weight < 1)
			throw new DeserializationErrorException($"[SpawnRule] {context}: weight must be at least 1");
		if(this.groupMin < 1 || this.groupMax < this.groupMin)
			throw new DeserializationErrorException($"[SpawnRule] {context}: groupMin must be at least 1 and groupMax at least groupMin");
		if(this.capPerCell < 0)
			throw new DeserializationErrorException($"[SpawnRule] {context}: capPerCell can't be negative (0 means no cap of its own)");
		if(!Enum.TryParse(this.placement, out this.placementType) || !Enum.IsDefined(typeof(SpawnPlacement), this.placementType))
			throw new DeserializationErrorException($"[SpawnRule] {context}: placement {this.placement} isn't GROUND, SURFACE, AIR or LIQUID");

		this.bodyCells = Math.Max(1, (int)Math.Ceiling(this.definition.hitbox.y - 0.01f));
		this.minLayerY = 0;
		this.maxLayerY = Chunk.chunkDepth - 1;

		for(int i=0; i < this.conditions.Length; i++){
			this.conditions[i].PostDeserialize($"{context}.conditions[{i}]");

			if(this.conditions[i] is SC_Height height){
				this.minLayerY = Math.Max(this.minLayerY, height.min);
				this.maxLayerY = Math.Min(this.maxLayerY, height.max);
			}
		}

		if(this.minLayerY > this.maxLayerY)
			throw new DeserializationErrorException($"[SpawnRule] {context}: its Height conditions don't overlap");

		SortByCost(this.conditions);
	}

	public bool Test(SpawnContext candidate){
		for(int i=0; i < this.conditions.Length; i++){
			if(!this.conditions[i].Test(candidate))
				return false;
		}

		return true;
	}

	// Cheapest first. Stable, so conditions of the same cost keep the order of the file
	public static void SortByCost(SpawnCondition[] conditions){
		SpawnCondition current;
		int j;

		for(int i=1; i < conditions.Length; i++){
			current = conditions[i];
			j = i - 1;

			while(j >= 0 && conditions[j].GetCost() > current.GetCost()){
				conditions[j+1] = conditions[j];
				j--;
			}

			conditions[j+1] = current;
		}
	}
}
