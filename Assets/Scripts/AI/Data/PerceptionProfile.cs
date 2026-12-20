using System;
using System.Collections.Generic;
using UnityEngine;

/*
How a perception decides that something blocks its view
	NONE: sees through everything
	RAY: a voxel ray from the eyes to the middle of the other entity, then to its eyes if the middle is hidden (see LineOfSight)
*/
public enum LineOfSightMode : byte {
	NONE,
	RAY
}

/*
A way an entity notices other entities (an element of "perception" in an EntityDefinition)
	States choose which perceptions scan (StateDef.perception). Each scan reports every accepted entity as a SEES_ENTITY event
	range is measured from the entity's eyes (EntityDefinition.eyeOffset)
	fovHorizontal and fovVertical are the full view angles in degrees. 0 or 360 (180 vertical) means all around
	scanIntervalSeconds spreads scans over time. Entities scan in different ticks, decided by their code

	Line of sight (lineOfSight RAY):
		blockedBy is the base set of voxels that block the view: COLLIDERS (what players collide with, the default), OPAQUE (not transparent) or ANY (anything drawn)
		seeThrough and alsoBlockedBy are voxel names taken out of or added to that set. liquidsBlock makes liquids block too
	nearestOnly: only the nearest accepted entity becomes a SEES_ENTITY, one per scan
	tracksTarget: keeps the remembered target of the brain (BrainState.target) up to date while it's seen,
		and posts TARGET_LOST if it dies or isn't seen for memorySeconds
*/
[AIDoc("A way the entity sees other entities. States turn it on by name, and it reports what it sees as SEES_ENTITY events")]
[Serializable]
public class PerceptionProfile{
	[AIDoc("Name states use to turn this perception on")]
	public string name;
	[AIDoc("Distance in blocks from the eyes it sees entities at")]
	public float range;
	[AIDoc("View angle in degrees, around where it faces. 0 sees all around")]
	public float fovHorizontal;
	[AIDoc("Vertical view angle in degrees. 0 sees all around")]
	public float fovVertical;
	[AIDoc("NONE sees through every block. RAY needs a voxel ray from its eyes to the target"), AIEnum("NONE", "RAY")]
	public string lineOfSight;
	[AIDoc("EntityTypes it looks for"), AIEnum("PLAYER", "MOB", "DROP")]
	public string[] targets;
	[AIDoc("Time between scans. 0 scans every tick")]
	public float scanIntervalSeconds;
	[AIDoc("Voxels that block the ray: COLLIDERS (what players collide with), OPAQUE or ANY"), AIEnum("COLLIDERS", "OPAQUE", "ANY"), AIOptional]
	public string blockedBy;
	[AIDoc("Voxels taken out of blockedBy (like glass)"), AIRef("VOXEL"), AIOptional]
	public string[] seeThrough;
	[AIDoc("Voxels added to blockedBy"), AIRef("VOXEL"), AIOptional]
	public string[] alsoBlockedBy;
	[AIDoc("Whether liquids block the ray too"), AIOptional]
	public bool liquidsBlock;
	[AIDoc("Only reports the nearest entity it sees"), AIOptional]
	public bool nearestOnly;
	[AIDoc("Keeps track of the brain's target while it sees it, and reports TargetLost when it's gone"), AIOptional]
	public bool tracksTarget;
	[AIDoc("Forgets the target after not seeing it for this long (TargetLost)"), AIOptional]
	public float memorySeconds;

	[AIDoc("Extra tests an entity must pass to be reported"), AIChild("filter"), AIOptional]
	[NonSerialized] public EntityFilter[] filters;
	[NonSerialized] public EntityType[] targetTypes;
	[NonSerialized] public LineOfSightMode lineOfSightMode;
	[NonSerialized] public float rangeSqr;
	[NonSerialized] public int scanIntervalTicks;
	[NonSerialized] public bool limitedHorizontal;
	[NonSerialized] public bool limitedVertical;
	[NonSerialized] public float cosHalfHorizontal;
	[NonSerialized] public float sinHalfVertical;
	// Voxel codes that block the view (RAY). Made by the first scan (GetViewBlockers), so clients never build it
	[NonSerialized] private bool[] viewBlockers;
	[NonSerialized] public int memoryTicks;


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
		else if(this.lineOfSight == "RAY")
			this.lineOfSightMode = LineOfSightMode.RAY;
		else
			throw new DeserializationErrorException($"[PerceptionProfile] {context}: lineOfSight must be NONE or RAY, not {this.lineOfSight}");

		// Names are checked now, so mistakes show when loading
		if(this.lineOfSightMode == LineOfSightMode.RAY){
			GetBlockedByMask(context);
			CheckNames(this.seeThrough, context);
			CheckNames(this.alsoBlockedBy, context);
		}

		if(this.tracksTarget && this.memorySeconds <= 0f)
			throw new DeserializationErrorException($"[PerceptionProfile] {context}: tracksTarget needs a memorySeconds bigger than 0");

		this.memoryTicks = EntityDefinition.SecondsToTicks(this.memorySeconds);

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

	// Voxel codes that block the view of a RAY perception, built on the first call
	public bool[] GetViewBlockers(){
		if(this.viewBlockers != null)
			return this.viewBlockers;

		byte mask = GetBlockedByMask(this.name);

		if(this.liquidsBlock)
			mask |= NavTables.LIQUID;

		this.viewBlockers = new bool[NavTables.CODE_COUNT];

		for(int i=0; i < NavTables.CODE_COUNT; i++)
			this.viewBlockers[i] = (NavTables.flags[i] & mask) != 0;

		SetBlockers(this.seeThrough, false);
		SetBlockers(this.alsoBlockedBy, true);

		// Unloaded chunks always block
		this.viewBlockers[NavTables.WALL_CODE] = true;
		return this.viewBlockers;
	}

	private byte GetBlockedByMask(string context){
		if(string.IsNullOrEmpty(this.blockedBy) || this.blockedBy == "COLLIDERS")
			return NavTables.SOLID;
		if(this.blockedBy == "OPAQUE")
			return NavTables.OPAQUE;
		if(this.blockedBy == "ANY")
			return NavTables.VISIBLE;

		throw new DeserializationErrorException($"[PerceptionProfile] {context}: blockedBy must be COLLIDERS, OPAQUE or ANY, not {this.blockedBy}");
	}

	private static void CheckNames(string[] names, string context){
		if(names == null)
			return;

		foreach(string voxel in names){
			if(!VoxelLoader.HasVoxel(voxel))
				throw new DeserializationErrorException($"[PerceptionProfile] {context}: voxel {voxel} doesn't exist");
		}
	}

	private void SetBlockers(string[] names, bool value){
		if(names == null)
			return;

		foreach(string voxel in names)
			this.viewBlockers[VoxelLoader.GetBlockID(voxel)] = value;
	}

	public void Scan(AbstractAI ai, int index){
		EntityRadar.Scan(this, ai, index);
	}
}
