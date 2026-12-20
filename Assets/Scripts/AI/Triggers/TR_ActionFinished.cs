using System;

// Fires when the durative action of the current state ends. result: ANY, SUCCESS or FAIL
[AIDoc("The durative action of the current state ended")]
[Serializable]
public class TR_ActionFinished : AITrigger{
	[AIDoc("Result it fires on: ANY, SUCCESS or FAIL"), AIEnum("ANY", "SUCCESS", "FAIL")]
	public string result;

	[NonSerialized] private int expected = -1;

	public override void PostDeserialize(EntityDefinition definition){
		if(string.IsNullOrEmpty(this.result) || this.result == "ANY")
			this.expected = -1;
		else if(this.result == "SUCCESS")
			this.expected = 1;
		else if(this.result == "FAIL")
			this.expected = 0;
		else
			throw new DeserializationErrorException($"[TR_ActionFinished] Entity {definition.name}: result must be ANY, SUCCESS or FAIL, not {this.result}");
	}

	public override EntityEventType GetEventType(){return EntityEventType.ACTION_FINISHED;}

	public override bool Evaluate(AbstractAI ai, in EntityEvent e){
		return this.expected < 0 || e.meta == this.expected;
	}
}
