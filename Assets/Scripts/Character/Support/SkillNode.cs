using System;

/*
One node of a skill tree, read from the JSON of its skill in Resources/Skills (SkillTreeLoader). The player has it when the skill reaches its level
	The special skills that are taken by hand are a Prodigy. CharacterSheet.HasNode says if the player has either of them
*/
[Serializable]
public class SkillNode{
	public string id;
	public int level;
	public string type;
	public string icon;
	public string[] blocks;
	public int exp;
	public string action;

	[NonSerialized]
	public SkillType skill;
	[NonSerialized]
	public SkillNodeType nodeType;


	public bool IsReached(int skillLevel){return skillLevel >= this.level;}


	[Serializable]
	public class SkillNodeList{
		public SkillNode[] nodes;
		public Prodigy[] prodigies;
	}
}
