using System;

/*
A condition of a spawn rule (an element of "conditions" in a spawn table). The "type" field picks the class (AITypeRegistry.CreateSpawnCondition)
	Parse reads what JsonUtility can't (children of combinators, and which keys were given), PostDeserialize resolves names
	GetCost orders the conditions of a rule, cheapest first, so expensive ones (Light) only run for candidates that passed the rest
*/
[Serializable]
public abstract class SpawnCondition{
	public string type;

	public static readonly int COST_CHEAP = 0;
	public static readonly int COST_VOXEL = 1;
	public static readonly int COST_LIGHT = 2;


	public virtual void Parse(string json, string context){}

	public virtual void PostDeserialize(string context){}

	public virtual int GetCost(){return COST_CHEAP;}

	public abstract bool Test(SpawnContext candidate);
}
