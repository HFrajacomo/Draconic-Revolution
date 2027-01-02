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
	Nodes can have texts of their own, like "skill_tree.mining.stone.name" and "skill_tree.mining.stone.description". ACTIVE ones need them
		PASSIVE ones without them are the ones that only let the player extract something: they have the name of their item and the same description
	*/
	public static string GetNodeName(SkillNode node){
		if(node.nodeType == SkillNodeType.ACTIVE)
			return Localization.Get(GetNodeKey(node) + ".name");

		return Localization.GetOr(GetNodeKey(node) + ".name", ItemLoader.GetItem(node.icon).GetDisplayName());
	}

	public static string GetNodeDescription(SkillNode node){
		string text;

		if(node.nodeType == SkillNodeType.ACTIVE)
			return Localization.Get(GetNodeKey(node) + ".description");
		if(Localization.TryGet(GetNodeKey(node) + ".description", out text))
			return text;

		return Localization.Format("skill_tree.extract", ItemLoader.GetItem(node.icon).GetDisplayName());
	}

	private static string GetNodeKey(SkillNode node){
		return CreationArt.GetKey("skill_tree.", node.skill) + "." + node.id;
	}

	// The frame of a node: "reached", "next" or "locked". 44x44 pixels, a circle for PASSIVE and a square for ACTIVE. Drawn by DevScripts/Art/skill_nodes.py
	public static Sprite GetNodeFrame(SkillNodeType type, string state){
		return Resources.Load<Sprite>(NODE_RESPATH + (type == SkillNodeType.ACTIVE ? "square_" : "circle_") + state);
	}

	// What's behind the icon of a node, inside its frame. White, to be given a color
	public static Sprite GetNodeBack(SkillNodeType type){return GetNodeFrame(type, "back");}

	// Every skill, in the alphabetical order of its names in the player's language
	public static SkillType[] GetSorted(){
		SkillType[] skills = (SkillType[])Enum.GetValues(typeof(SkillType));
		CultureInfo culture = Localization.CurrentCulture();

		Array.Sort(skills, (a, b) => string.Compare(GetName(a), GetName(b), culture, CompareOptions.None));
		return skills;
	}
}
