using System;
using System.Collections.Generic;
using UnityEngine;

// How a perception decides that something blocks its view. Only NONE exists until voxel rays are added (Phase 2)
public enum LineOfSightMode : byte {
	NONE
}

/*
A way an entity notices other entities (an element of "perception" in an EntityDefinition)
	States choose which perceptions scan (StateDef.perception). Each scan reports every accepted entity as a SEES_ENTITY event
	range is measured from the entity's eyes (EntityDefinition.eyeOffset)
	fovHorizontal and fovVertical are the full view angles in degrees. 0 or 360 (180 vertical) means all around
	scanIntervalSeconds spreads scans over time. Entities scan in different ticks, decided by their code
*/
[Serializable]
public class PerceptionProfile{
	public string name;
	public float range;
	public float fovHorizontal;
	public float fovVertical;
	public string lineOfSight;
	public string[] targets;
	public float scanIntervalSeconds;

	[NonSerialized] public EntityFilter[] filters;
	[NonSerialized] public EntityType[] targetTypes;
	[NonSerialized] public LineOfSightMode lineOfSightMode;
	[NonSerialized] public float rangeSqr;
	[NonSerialized] public int scanIntervalTicks;
	[NonSerialized] public bool limitedHorizontal;
	[NonSerialized] public bool limitedVertical;
	[NonSerialized] public float cosHalfHorizontal;
	[NonSerialized] public float sinHalfVertical;


	public static PerceptionProfile Deserialize(string json, string context){
		PerceptionProfile profile = JsonUtility.FromJson<PerceptionProfile>(json);
		List<string> elements;

		PolymorphicJson.WarnUnknownKeys(json, typeof(PerceptionProfile), context, "filters");

		elements = PolymorphicJson.SplitArray(PolymorphicJson.GetValue(json, "filters"));
		profile.filters = new EntityFilter[elements.Count];

		for(int i=0; i < elements.Count; i++)
			profile.filters[i] = AITypeRegistry.CreateFilter(elements[i], $"{context}.filters[{i}]");

		return profile;
	}

	public void PostDeserialize(EntityDefinition definition){
		string context = $"{definition.name}.perception[{this.name}]";

		if(this.range <= 0f)
			throw new DeserializationErrorException($"[PerceptionProfile] {context}: range must be bigger than 0");

		if(string.IsNullOrEmpty(this.lineOfSight) || this.lineOfSight == "NONE")
			this.lineOfSightMode = LineOfSightMode.NONE;
		else
			throw new DeserializationErrorException($"[PerceptionProfile] {context}: lineOfSight {this.lineOfSight} isn't available yet. Use NONE");

		if(this.targets == null || this.targets.Length == 0)
			throw new DeserializationErrorException($"[PerceptionProfile] {context}: has no targets");

		this.targetTypes = new EntityType[this.targets.Length];

		for(int i=0; i < this.targets.Length; i++){
			if(!Enum.TryParse(this.targets[i], out this.targetTypes[i]) || this.targetTypes[i] == EntityType.VOXEL)
				throw new DeserializationErrorException($"[PerceptionProfile] {context}: target {this.targets[i]} isn't an entity type");
		}

		this.rangeSqr = this.range * this.range;
		this.scanIntervalTicks = Math.Max(1, EntityDefinition.SecondsToTicks(this.scanIntervalSeconds));

		this.limitedHorizontal = this.fovHorizontal > 0f && this.fovHorizontal < 360f;
		this.limitedVertical = this.fovVertical > 0f && this.fovVertical < 180f;
		this.cosHalfHorizontal = Mathf.Cos(this.fovHorizontal * 0.5f * Mathf.Deg2Rad);
		this.sinHalfVertical = Mathf.Sin(this.fovVertical * 0.5f * Mathf.Deg2Rad);

		foreach(EntityFilter filter in this.filters)
			filter.PostDeserialize(definition);
	}

	public void Scan(AbstractAI ai, int index){
		EntityRadar.Scan(this, ai, index);
	}
}
