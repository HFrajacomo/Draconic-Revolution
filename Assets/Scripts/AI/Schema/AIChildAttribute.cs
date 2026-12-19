using System;

/*
Marks a [NonSerialized] field that is read by hand from the JSON key of the same name (an element or an array), for the AI Editor
	kind: the AITypeRegistry kind of its elements ("action", "trigger", "body"...), whose "type" field picks the class
	No kind: the elements are of the field's own class (StateDef, TriggerRule, PerceptionProfile, SpawnRule)
	Metadata only: nothing reads it at runtime
*/
[AttributeUsage(AttributeTargets.Field, Inherited = false)]
public class AIChildAttribute : System.Attribute{
	public readonly string kind;

	public AIChildAttribute(){
		this.kind = null;
	}

	public AIChildAttribute(string kind){
		this.kind = kind;
	}
}
