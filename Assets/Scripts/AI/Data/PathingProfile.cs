using System;
using Unity.Collections;
using UnityEngine;

/*
How an entity finds paths through the voxels (the "pathing" of an EntityDefinition), used by the PathScheduler and FindPathJob
	How high it climbs and how deep it drops come from its movement capabilities (Jump height and Fall maxHeight), not from here
	agentWidth and agentHeight are the voxels its body takes (0 uses the hitbox, rounded up)
	avoidBlocks are voxel names it never walks into, and walking next to them costs more
	enterLiquids lets paths go into liquids: wading where they're shallow and swimming at the surface where they're deep (the body floats there).
	Each step with the body in a liquid costs liquidCost more, on top of the liquid's slowdown. Avoided liquids (lava) are still never entered.
	Without it, liquids block paths and the body never walks into one
	searchRadiusHorizontal and searchRadiusVertical are the size of the terrain snapshot around the entity: paths never leave it, and goals beyond it
	get a path to its edge. maxSearchNodes caps the work of one search. repathSeconds is the least time between two searches of the same entity
*/
[AIDoc("How the pathfinder plans the entity's paths (Burst A* over a snapshot of the voxels around it)")]
[Serializable]
public class PathingProfile{
	[AIDoc("Voxels its body takes sideways. 0 uses the hitbox, rounded up")]
	public int agentWidth;
	[AIDoc("Voxels its body takes upwards. 0 uses the hitbox, rounded up")]
	public int agentHeight;
	[AIDoc("Voxels it never walks into. Walking next to them costs more"), AIRef("VOXEL")]
	public string[] avoidBlocks;
	[AIDoc("Paths may wade into liquids and swim at their surface")]
	public bool enterLiquids;
	[AIDoc("Extra cost of each step in a liquid, on top of its slowdown")]
	public float liquidCost;
	[AIDoc("Blocks around it the pathfinder sees sideways")]
	public int searchRadiusHorizontal;
	[AIDoc("Blocks around it the pathfinder sees up and down")]
	public int searchRadiusVertical;
	[AIDoc("Most voxels one search may expand before it gives up with the closest path")]
	public int maxSearchNodes;
	[AIDoc("Least time between two searches of the same entity")]
	public float repathSeconds;

	// Voxel flags with the avoided blocks marked, made by the first search (GetFlags)
	[NonSerialized] private NativeArray<byte> flags;
	[NonSerialized] private bool ownsFlags;
	[NonSerialized] public int repathTicks;
	[NonSerialized] public int jumpHeight;
	[NonSerialized] public int fallHeight;

	private static readonly int MAX_SEARCH_NODES = 65536;
	private static readonly int MAX_RADIUS_HORIZONTAL = 64;
	private static readonly int MAX_RADIUS_VERTICAL = 32;


	public void PostDeserialize(EntityDefinition definition){
		string context = definition.name + ".pathing";

		if(this.agentWidth <= 0)
			this.agentWidth = Mathf.Max(1, Mathf.CeilToInt(Mathf.Max(definition.hitbox.x, definition.hitbox.z) - 0.01f));
		if(this.agentHeight <= 0)
			this.agentHeight = Mathf.Max(1, Mathf.CeilToInt(definition.hitbox.y - 0.01f));

		if(this.searchRadiusHorizontal <= 0 || this.searchRadiusHorizontal > MAX_RADIUS_HORIZONTAL)
			throw new DeserializationErrorException($"[PathingProfile] {context}: searchRadiusHorizontal must be between 1 and {MAX_RADIUS_HORIZONTAL}");
		if(this.searchRadiusVertical <= 0 || this.searchRadiusVertical > MAX_RADIUS_VERTICAL)
			throw new DeserializationErrorException($"[PathingProfile] {context}: searchRadiusVertical must be between 1 and {MAX_RADIUS_VERTICAL}");
		if(this.maxSearchNodes <= 0 || this.maxSearchNodes > MAX_SEARCH_NODES)
			throw new DeserializationErrorException($"[PathingProfile] {context}: maxSearchNodes must be between 1 and {MAX_SEARCH_NODES}");
		if(definition.walk == null)
			throw new DeserializationErrorException($"[PathingProfile] {context}: an entity needs a Walk movement to find paths");
		if(this.liquidCost < 0f)
			throw new DeserializationErrorException($"[PathingProfile] {context}: liquidCost can't be negative");

		this.repathTicks = Math.Max(1, EntityDefinition.SecondsToTicks(this.repathSeconds));
		this.jumpHeight = definition.jump != null ? definition.jump.height : 0;
		this.fallHeight = definition.fall != null ? definition.fall.maxHeight : 0;

		if(this.avoidBlocks == null)
			this.avoidBlocks = new string[0];

		foreach(string block in this.avoidBlocks){
			if(!VoxelLoader.HasVoxel(block))
				throw new DeserializationErrorException($"[PathingProfile] {context}: avoided block {block} doesn't exist");
		}
	}

	// Voxel flags for FindPathJob: the shared NavTables copy when nothing is avoided, or a copy of this profile with the avoided blocks marked
	public NativeArray<byte> GetFlags(){
		byte[] table;

		if(this.avoidBlocks.Length == 0)
			return NavTables.GetNativeFlags();

		if(this.ownsFlags)
			return this.flags;

		table = (byte[])NavTables.flags.Clone();

		foreach(string block in this.avoidBlocks)
			table[VoxelLoader.GetBlockID(block)] |= NavTables.AVOID;

		this.flags = new NativeArray<byte>(table, Allocator.Persistent);
		this.ownsFlags = true;
		return this.flags;
	}

	public int GetCellCount(){
		return (2*this.searchRadiusHorizontal + 1) * (2*this.searchRadiusVertical + 1) * (2*this.searchRadiusHorizontal + 1);
	}

	public void Dispose(){
		if(this.ownsFlags)
			this.flags.Dispose();

		this.ownsFlags = false;
	}
}
