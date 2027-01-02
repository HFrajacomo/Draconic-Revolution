using System;

/*
One of the two special skills of a skill tree, read from the "prodigies" of its JSON (SkillTreeLoader). Shown as a star in the tree
	The player takes it by hand when a level and an attribute are high enough. It uses one of the 3 slots of the character, and is never given back
	(CharacterSheet.CanTakeProdigy and AddProdigy, Server.TakeProdigy)
	It raises attributes (bonuses), has an ability that is written in code (ProdigyAbility), or both
	It's saved as its skill and its number, so the number of a Prodigy never changes
*/
[Serializable]
public class Prodigy : SkillNode{
	public static readonly int PER_TREE = 2;

	public int number;
	public string attribute;
	public int attributeLevel;
	public Bonus[] bonuses;
	public string ability;
	public int maxBlocks;
	public float wearMultiplier;

	[NonSerialized]
	public AttributeName attributeName;
	[NonSerialized]
	public ProdigyAbility abilityType;


	public int GetBonus(AttributeName name){
		int amount = 0;

		if(this.bonuses == null)
			return 0;

		foreach(Bonus bonus in this.bonuses){
			if(bonus.attributeName == name)
				amount += bonus.amount;
		}

		return amount;
	}


	// Points that a Prodigy adds to an attribute
	[Serializable]
	public class Bonus{
		public string attribute;
		public int amount;

		[NonSerialized]
		public AttributeName attributeName;
	}
}
