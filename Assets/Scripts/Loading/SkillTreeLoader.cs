using System;
using System.Collections.Generic;
using UnityEngine;

/*
Loads the skill trees registered in SKILL_LIST (Resources/Skills). Needs the items, the voxels and the actions
	A tree is a line of nodes, in the order of their levels: the player has every node up to its level
	Every tree also has 2 Prodigies, which the player takes by hand (Prodigy)
	Nodes with blocks decide who can extract them: a block only drops its items, and gives EXP, to a player with its node (Server.ApplyBreak)
*/
public class SkillTreeLoader : BaseLoader{
	private static readonly string SKILL_RESPATH = "Skills/";
	private static readonly string SKILL_LIST_RESPATH = "Skills/SKILL_LIST";

	private static Dictionary<SkillType, SkillNode[]> trees = new Dictionary<SkillType, SkillNode[]>();
	private static Dictionary<SkillType, Prodigy[]> prodigies = new Dictionary<SkillType, Prodigy[]>(); // By their number, from 1
	private static SkillNode[] blockNodes; // Indexed by block code. Null: anyone can extract the block
	private static Dictionary<ushort, SkillNode> actionNodes = new Dictionary<ushort, SkillNode>(); // By the ID of the action of ACTIVE nodes

	private bool failed = false;


	public override bool Load(){
		SkillType skill;

		trees.Clear();
		prodigies.Clear();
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

	// The Prodigies of a skill, in the order of their numbers. Null if it has no tree
	public static Prodigy[] GetProdigies(SkillType skill){
		Prodigy[] found;

		return prodigies.TryGetValue(skill, out found) ? found : null;
	}

	// A Prodigy by its number, which starts at 1. Null if it doesn't exist
	public static Prodigy GetProdigy(SkillType skill, int number){
		Prodigy[] found = GetProdigies(skill);

		return found == null || number < 1 || number > found.Length ? null : found[number - 1];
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
		SkillNode.SkillNodeList list;
		SkillNode[] nodes;
		int lastLevel = 1;

		if(textAsset == null){
			Error(name, $"has no JSON in Resources/{SKILL_RESPATH} and wasn't loaded");
			return;
		}

		try{
			list = JsonUtility.FromJson<SkillNode.SkillNodeList>(JsonFormatter.RemoveComments(textAsset.text));
			nodes = list.nodes;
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

		LoadProdigies(name, skill, list.prodigies, ids);
		trees.Add(skill, nodes);
	}

	private void LoadProdigies(string name, SkillType skill, Prodigy[] list, HashSet<string> ids){
		Prodigy[] sorted = new Prodigy[Prodigy.PER_TREE];

		if(list == null || list.Length != Prodigy.PER_TREE){
			Error(name, $"has {(list == null ? 0 : list.Length)} prodigies. Every tree has {Prodigy.PER_TREE}");
			return;
		}

		foreach(Prodigy prodigy in list){
			prodigy.skill = skill;

			if(string.IsNullOrEmpty(prodigy.id) || !ids.Add(prodigy.id))
				Error(name, $"has a prodigy without an id, or with the id \"{prodigy.id}\" of another node");

			if(prodigy.number < 1 || prodigy.number > Prodigy.PER_TREE || sorted[prodigy.number - 1] != null)
				Error(name, $"has the number {prodigy.number} in the prodigy \"{prodigy.id}\". They must be from 1 to {Prodigy.PER_TREE}, without repeating");
			else
				sorted[prodigy.number - 1] = prodigy;

			if(prodigy.level < 1 || prodigy.level > SkillExp.MAX_LEVEL)
				Error(name, $"has the prodigy \"{prodigy.id}\" at level {prodigy.level}. It must be from 1 to {SkillExp.MAX_LEVEL}");

			if(string.IsNullOrEmpty(prodigy.icon))
				Error(name, $"has no icon in the prodigy \"{prodigy.id}\"");

			if((prodigy.blocks != null && prodigy.blocks.Length > 0) || prodigy.exp != 0)
				Error(name, $"has blocks or exp in the prodigy \"{prodigy.id}\". Only nodes have them");

			ValidateType(name, prodigy);
			ValidateAttributes(name, prodigy);
			ValidateAbility(name, prodigy);
		}

		prodigies.Add(skill, sorted);
	}

	private void ValidateAttributes(string name, Prodigy prodigy){
		if(!TryParseAttribute(prodigy.attribute, out prodigy.attributeName))
			Error(name, $"has the attribute \"{prodigy.attribute}\" in the prodigy \"{prodigy.id}\", which isn't in AttributeName");

		if(prodigy.bonuses == null)
			return;

		foreach(Prodigy.Bonus bonus in prodigy.bonuses){
			if(!TryParseAttribute(bonus.attribute, out bonus.attributeName))
				Error(name, $"has a bonus of \"{bonus.attribute}\" in the prodigy \"{prodigy.id}\", which isn't in AttributeName");
		}
	}

	private static bool TryParseAttribute(string text, out AttributeName attribute){
		return Enum.TryParse(text, out attribute) && Enum.IsDefined(typeof(AttributeName), attribute);
	}

	private void ValidateAbility(string name, Prodigy prodigy){
		if(string.IsNullOrEmpty(prodigy.ability))
			prodigy.abilityType = ProdigyAbility.NONE;
		else if(!Enum.TryParse(prodigy.ability, out prodigy.abilityType) || !Enum.IsDefined(typeof(ProdigyAbility), prodigy.abilityType))
			Error(name, $"has the ability \"{prodigy.ability}\" in the prodigy \"{prodigy.id}\", which isn't in ProdigyAbility");

		if(prodigy.abilityType != ProdigyAbility.SERIAL_MINING)
			return;

		if(prodigy.maxBlocks < 2)
			Error(name, $"has maxBlocks {prodigy.maxBlocks} in the prodigy \"{prodigy.id}\". It must be at least 2");
		if(prodigy.wearMultiplier < 0f)
			Error(name, $"has a negative wearMultiplier in the prodigy \"{prodigy.id}\"");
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
