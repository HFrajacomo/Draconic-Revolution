using System;

/*
Marks a string (or string array) field that must be one of a set of names, for the AI Editor
	Either the names of an enum (its values that the field accepts), or a fixed list of names
	Metadata only: nothing reads it at runtime
*/
[AttributeUsage(AttributeTargets.Field, Inherited = false)]
public class AIEnumAttribute : System.Attribute{
	public readonly Type enumType;
	public readonly string[] values;

	public AIEnumAttribute(Type enumType){
		this.enumType = enumType;
		this.values = null;
	}

	public AIEnumAttribute(params string[] values){
		this.enumType = null;
		this.values = values;
	}
}
