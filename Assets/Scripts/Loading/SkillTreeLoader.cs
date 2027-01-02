using System;
using System.Collections.Generic;
using UnityEngine;

/*
Loads the skill trees registered in SKILL_LIST (Resources/Skills). Needs the items, the voxels and the actions
	A tree is a line of nodes, in the order of their levels: the player has every node up to its level
	Nodes with blocks decide who can extract them: a block only drops its items, and gives EXP, to a player with its node (Server.ApplyBreak)
*/
public class SkillTreeLoader : BaseLoader{
	private static readonly string SKILL_RESPATH = "Skills/";
	private static readonly string SKILL_LIST_RESPATH = "Skills/SKILL_LIST";

	private static Dictionary<SkillType, SkillNode[]> trees = new Dictionary<SkillType, SkillNode[]>();
	private static SkillNode[] blockNodes; // Indexed by block code. Null: anyone can extract the block
	private static Dictionary<ushort, SkillNode> actionNodes = new Dictionary<ushort, SkillNode>(); // By the ID of the action of ACTIVE nodes

	private bool failed = false;


	public override bool Load(){
		SkillType skill;

		trees.Clear();
		actionNodes.Clear();
		blockNodes = new SkillNode[VoxelLoader.GetLoadedBlockCount()];

		foreach(string name in LoaderList.Parse(SKILL_LIST_RESPATH, "SKILL_LIST")){
			if(!Enum.TryParse(name, out skill) || !Enum.IsDefined(typeof(SkillType), skill)){
				Error(name, "is in SKILL_LIST, but isn't a skill of SkillType");
				continue;
			}
			if(trees.ContainsKey(skill)){
				Error(name, "is registered twice in SKILL_LIST");
				continue;
			}

			LoadTree(name, skill);
		}

		if(this.failed)
			Application.Quit();

		return !this.failed;
	}

	public static bool HasTree(SkillType skill){return trees.ContainsKey(skill);}

	// The nodes of a skill, in the order of their levels. Null if it has no tree
	public static SkillNode[] GetTree(SkillType skill){
		SkillNode[] nodes;

		return trees.TryGetValue(skill, out nodes) ? nodes : null;
	}

	// The node a player needs to extract a voxel. Null if anyone can
	public static SkillNode GetNode(ushort voxel){
		if(blockNodes == null || voxel >= blockNodes.Length)
			return null;

		return blockNodes[voxel];
	}

	// The ACTIVE node that gives an action. Null if the action isn't from a skill
	public static SkillNode GetActionNode(ushort action){
		SkillNode node;

		return actionNodes.TryGetValue(action, out node) ? node : null;
	}

	private void LoadTree(string name, SkillType skill){
		TextAsset textAsset = Resources.Load<TextAsset>($"{SKILL_RESPATH}{name}");
		HashSet<string> ids = new HashSet<string>();
		SkillNode[] nodes;
		int lastLevel = 1;

		if(textAsset == null){
			Error(name, $"has no JSON in Resources/{SKILL_RESPATH} and wasn't loaded");
			return;
		}

		try{
			nodes = JsonUtility.FromJson<SkillNode.SkillNodeList>(JsonFormatter.RemoveComments(textAsset.text)).nodes;
		}
		catch(Exception e){
			Error(name, $"isn't a valid JSON: {e.Message}");
			return;
		}

		if(nodes == null || nodes.Length == 0){
			Error(name, "has no nodes");
			return;
		}

		foreach(SkillNode node in nodes){
			node.skill = skill;

			if(string.IsNullOrEmpty(node.id) || !ids.Add(node.id))
				Error(name, $"has a node without an id, or two with the id \"{node.id}\"");

			if(node.level < 1 || node.level > SkillExp.MAX_LEVEL)
				Error(name, $"has the node \"{node.id}\" at level {node.level}. It must be from 1 to {SkillExp.MAX_LEVEL}");
			else if(node.level < lastLevel)
				Error(name, $"has the node \"{node.id}\" (level {node.level}) after one of level {lastLevel}. Nodes must be in the order of their levels");
			else
				lastLevel = node.level;

			if(!ItemLoader.Contains(node.icon) || ItemLoader.GetID(node.icon) == 0)
				Error(name, $"has the icon \"{node.icon}\" in the node \"{node.id}\", which isn't in ITEM_LIST");

			if(node.exp < 0)
				Error(name, $"has a negative exp in the node \"{node.id}\"");

			ValidateType(name, node);
			RegisterBlocks(name, node);
		}

		trees.Add(skill, nodes);
	}

	private void ValidateType(string name, SkillNode node){
		if(!Enum.TryParse(node.type, out node.nodeType) || !Enum.IsDefined(typeof(SkillNodeType), node.nodeType)){
			Error(name, $"has the type \"{node.type}\" in the node \"{node.id}\". It must be PASSIVE or ACTIVE");
			return;
		}

		if(node.nodeType == SkillNodeType.PASSIVE && !string.IsNullOrEmpty(node.action))
			Error(name, $"has an action in the node \"{node.id}\", which is PASSIVE");
		else if(node.nodeType == SkillNodeType.ACTIVE)
			RegisterAction(name, node);
	}

	private void RegisterAction(string name, SkillNode node){
		ushort action;

		if(!ActionLoader.Contains(node.action)){
			Error(name, $"has the action \"{node.action}\" in the node \"{node.id}\", which isn't in ACTION_LIST");
			return;
		}

		action = ActionLoader.GetID(node.action);

		// It would be removed from the action hotbar when the inventory loads, since there's no item to connect it to
		if(ActionLoader.GetAction(action).connectedToStack)
			Error(name, $"has the action \"{node.action}\" in the node \"{node.id}\", which needs \"connectedToStack\": false");
		else if(!actionNodes.TryAdd(action, node))
			Error(name, $"has the action \"{node.action}\" in the node \"{node.id}\", but it's already in \"{actionNodes[action].id}\" of {actionNodes[action].skill}");
	}

	private void RegisterBlocks(string name, SkillNode node){
		ushort code;
		byte luminosity;

		if(node.blocks == null)
			return;

		foreach(string block in node.blocks){
			if(!VoxelLoader.HasVoxel(block) || !VoxelLoader.IsBlock(VoxelLoader.GetBlockID(block))){
				Error(name, $"has \"{block}\" in the node \"{node.id}\", which isn't in BLOCK_LIST");
				continue;
			}

			code = VoxelLoader.GetBlockID(block);

			// Its onBreak event does more than dropping items, so it can't be skipped
			if(VoxelLoader.CheckCustomBreak(code)){
				Error(name, $"has \"{block}\" in the node \"{node.id}\", which has a customBreak");
				continue;
			}
			// It updates the clients by itself, so it would skip the PlacedFlag (Server.ApplyPlace)
			if(VoxelLoader.CheckCustomPlace(code)){
				Error(name, $"has \"{block}\" in the node \"{node.id}\", which has a customPlace");
				continue;
			}

			luminosity = VoxelLoader.GetBlock(code).luminosity;

			// The highest 4 bits are the last state that gives light, and the PlacedFlag is state 1
			if((luminosity & 0x0F) > 0 && (luminosity >> 4) == 0){
				Error(name, $"has \"{block}\" in the node \"{node.id}\", which would stop giving light when placed. Add 16 to its luminosity ({luminosity})");
				continue;
			}
			if(blockNodes[code] != null){
				Error(name, $"has \"{block}\" in the node \"{node.id}\", but it's already in \"{blockNodes[code].id}\" of {blockNodes[code].skill}");
				continue;
			}

			blockNodes[code] = node;
		}
	}

	private void Error(string name, string message){
		Debug.LogError($"[SkillTreeLoader] {name} {message}");
		this.failed = true;
	}
}
