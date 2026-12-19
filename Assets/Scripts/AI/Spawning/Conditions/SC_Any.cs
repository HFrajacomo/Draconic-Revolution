using System;
using System.Collections.Generic;

/*
Any (type "Any"): passes when at least one of its conditions passes. Its conditions are tested cheapest first
*/
[AIDoc("Passes when at least one of its conditions passes")]
[Serializable]
public class SC_Any : SpawnCondition{
	[AIDoc("Conditions, tested cheapest first"), AIChild("spawnCondition")]
	[NonSerialized] public SpawnCondition[] conditions;


	public override void Parse(string json, string context){
		List<string> elements = PolymorphicJson.SplitArray(PolymorphicJson.GetValue(json, "conditions"));

		if(elements.Count == 0)
			throw new DeserializationErrorException($"[SC_Any] {context}: conditions is empty");

		this.conditions = new SpawnCondition[elements.Count];

		for(int i=0; i < elements.Count; i++)
			this.conditions[i] = AITypeRegistry.CreateSpawnCondition(elements[i], $"{context}.conditions[{i}]");
	}

	public override void PostDeserialize(string context){
		for(int i=0; i < this.conditions.Length; i++)
			this.conditions[i].PostDeserialize($"{context}.conditions[{i}]");

		SpawnRule.SortByCost(this.conditions);
	}

	// As cheap as its cheapest condition: it can pass on that one alone
	public override int GetCost(){
		int cost = int.MaxValue;

		foreach(SpawnCondition condition in this.conditions){
			if(condition.GetCost() < cost)
				cost = condition.GetCost();
		}

		return cost;
	}

	public override bool Test(SpawnContext candidate){
		for(int i=0; i < this.conditions.Length; i++){
			if(this.conditions[i].Test(candidate))
				return true;
		}

		return false;
	}
}
