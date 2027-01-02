using System;
using System.Globalization;
using UnityEngine;

/*
Client only. What the UI shows of a skill: its name and description in the player's language, its icon (Resources/UI/Skills), and the order skills are listed in
	Also the names, descriptions and pictures of the nodes of its skill tree
*/
public static class SkillUI{
	private static readonly string ICON_RESPATH = "UI/Skills/Icons/";
	private static readonly string MARK_RESPATH = "UI/Skills/Marks/";
	private static readonly string NODE_RESPATH = "UI/Skills/Nodes/";
	private static readonly string PRODIGY_RESPATH = "UI/Skills/Prodigies/";
	private static readonly string SERIAL_MINING_KEY = "serial_mining"; // In KEYBINDS.json


	public static string GetName(SkillType skill){
		return Localization.Get(CreationArt.GetKey("skill.", skill) + ".name");
	}

	public static string GetDescription(SkillType skill){
		return Localization.Get(CreationArt.GetKey("skill.", skill) + ".description");
	}

	// 32x32 pixels. The same in every UI theme
	public static Sprite GetIcon(SkillType skill){
		return Resources.Load<Sprite>(ICON_RESPATH + skill);
	}

	// The star of the main skill, or of the secondary one. 11x11 pixels
	public static Sprite GetMark(bool isMain){
		return Resources.Load<Sprite>(MARK_RESPATH + (isMain ? "main" : "secondary"));
	}

	/*
	Nodes can have texts of their own, like "skill_tree.mining.stone.name" and "skill_tree.mining.stone.description". ACTIVE ones and Prodigies need them
		PASSIVE ones without them are the ones that only let the player extract something: they have the name of their item and the same description
	*/
	public static string GetNodeName(SkillNode node){
		if(node.nodeType == SkillNodeType.ACTIVE || node is Prodigy)
			return Localization.Get(GetNodeKey(node) + ".name");

		return Localization.GetOr(GetNodeKey(node) + ".name", ItemLoader.GetItem(node.icon).GetDisplayName());
	}

	public static string GetNodeDescription(SkillNode node){
		string text;

		if(node is Prodigy)
			return Localization.Format(GetNodeKey(node) + ".description", GetDescriptionValues((Prodigy)node));
		if(node.nodeType == SkillNodeType.ACTIVE)
			return Localization.Get(GetNodeKey(node) + ".description");
		if(Localization.TryGet(GetNodeKey(node) + ".description", out text))
			return text;

		return Localization.Format("skill_tree.extract", ItemLoader.GetItem(node.icon).GetDisplayName());
	}

	// What the description of a Prodigy has in its {0}, {1}...: the values of its ability, or the points of its bonuses in their order
	private static object[] GetDescriptionValues(Prodigy prodigy){
		object[] values;
		string keys;

		if(prodigy.abilityType == ProdigyAbility.SERIAL_MINING){
			keys = KeyBinds.GetKeyText(SERIAL_MINING_KEY);
			return new object[]{prodigy.maxBlocks, Mathf.RoundToInt((prodigy.wearMultiplier - 1f) * 100f), keys == "" ? Localization.Get("skill_tree.no_key") : keys};
		}

		values = new object[prodigy.bonuses == null ? 0 : prodigy.bonuses.Length];

		for(int i=0; i < values.Length; i++)
			values[i] = prodigy.bonuses[i].amount;

		return values;
	}

	// 32x32 pixels for the nodes, which show an item, and 20x20 for Prodigies
	public static Texture GetNodeIcon(SkillNode node){
		if(node is Prodigy)
			return Resources.Load<Texture2D>(PRODIGY_RESPATH + node.icon);

		return ItemLoader.GetSprite(ItemLoader.GetID(node.icon));
	}

	// The name of an attribute, like in the Character section
	public static string GetAttributeName(AttributeName attribute){
		return Localization.Get(CreationArt.GetKey("attribute.", attribute) + ".name");
	}

	private static string GetNodeKey(SkillNode node){
		return CreationArt.GetKey("skill_tree.", node.skill) + "." + node.id;
	}

	// The frame of a node: "reached", "next" or "locked". Drawn by DevScripts/Art/skill_nodes.py
	// A circle for PASSIVE and a square for ACTIVE, of 44x44 pixels. A star of 50x50 for Prodigies, whatever their type
	public static Sprite GetNodeFrame(SkillNode node, string state){
		string shape = node is Prodigy ? "star_" : node.nodeType == SkillNodeType.ACTIVE ? "square_" : "circle_";

		return Resources.Load<Sprite>(NODE_RESPATH + shape + state);
	}

	// What's behind the icon of a node, inside its frame. White, to be given a color
	public static Sprite GetNodeBack(SkillNode node){return GetNodeFrame(node, "back");}

	// Every skill, in the alphabetical order of its names in the player's language
	public static SkillType[] GetSorted(){
		SkillType[] skills = (SkillType[])Enum.GetValues(typeof(SkillType));
		CultureInfo culture = Localization.CurrentCulture();

		Array.Sort(skills, (a, b) => string.Compare(GetName(a), GetName(b), culture, CompareOptions.None));
		return skills;
	}
}
