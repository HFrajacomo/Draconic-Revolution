using System;

/*
Not (type "Not"): passes when its condition fails
*/
[AIDoc("Passes when its condition fails")]
[Serializable]
public class SC_Not : SpawnCondition{
	[AIDoc("The condition it inverts"), AIChild("spawnCondition")]
	[NonSerialized] public SpawnCondition condition;


	public override void Parse(string json, string context){
		string value = PolymorphicJson.GetValue(json, "condition");

		if(value == null)
			throw new DeserializationErrorException($"[SC_Not] {context} has no condition");

		this.condition = AITypeRegistry.CreateSpawnCondition(value, context + ".condition");
	}

	public override void PostDeserialize(string context){
		this.condition.PostDeserialize(context + ".condition");
	}

	public override int GetCost(){return this.condition.GetCost();}

	public override bool Test(SpawnContext candidate){
		return !this.condition.Test(candidate);
	}
}
