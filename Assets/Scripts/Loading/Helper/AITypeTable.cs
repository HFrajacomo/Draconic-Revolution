using System;
using System.Collections.Generic;
using UnityEngine;

/*
The classes of one polymorphic kind of the AI (bodies, actions, triggers...), by the name in their "type" field. See AITypeRegistry
	Entries are added with Add<T>, so every class is named in code and IL2CPP keeps it: nothing is found by reflection at runtime
	handReadKeys are JSON keys that the class reads itself (children parsed by hand), so they aren't reported as unknown
	The AI Editor's schema (AISchemaExporter) lists the kinds and their classes through the non-generic AITypeTable
*/
public abstract class AITypeTable{
	// Name of the kind in the schema and in error messages ("action", "spawnCondition"...)
	public readonly string kind;
	// How the kind is named in error messages
	public readonly string label;

	protected readonly List<string> names = new List<string>();
	protected readonly List<Type> types = new List<Type>();

	protected AITypeTable(string kind, string label){
		this.kind = kind;
		this.label = label;
	}

	public abstract Type GetBaseType();
	public int Count(){return this.names.Count;}
	public string GetName(int i){return this.names[i];}
	public Type GetEntryType(int i){return this.types[i];}
}

public class AITypeTable<TBase> : AITypeTable where TBase : class{
	private readonly List<Func<string, string, TBase>> readers = new List<Func<string, string, TBase>>();


	public AITypeTable(string kind, string label) : base(kind, label){}

	public override Type GetBaseType(){return typeof(TBase);}

	public AITypeTable<TBase> Add<T>(string name, params string[] handReadKeys) where T : TBase{
		this.names.Add(name);
		this.types.Add(typeof(T));
		this.readers.Add((json, context) => Read<T>(json, context, handReadKeys));
		return this;
	}

	// Creates the class named by the "type" of an element. Load time only: a linear search over a few names
	public TBase Create(string json, string context){
		string type = PolymorphicJson.GetTypeName(json);

		if(string.IsNullOrEmpty(type))
			throw new DeserializationErrorException($"[AITypeRegistry] {context} has no \"type\"");

		for(int i=0; i < this.names.Count; i++){
			if(this.names[i] == type)
				return this.readers[i](json, context);
		}

		throw new DeserializationErrorException($"[AITypeRegistry] {context}: unknown {this.label} type \"{type}\"");
	}

	private static TBase Read<T>(string json, string context, string[] handReadKeys) where T : TBase{
		T obj = JsonUtility.FromJson<T>(json);
		PolymorphicJson.WarnUnknownKeys(json, typeof(T), context, handReadKeys);
		return obj;
	}
}
