using System;
using System.Collections.Generic;

/*
How every faction regards every other one: a directional matrix of FactionRelation, built from FACTIONS.json (FactionConfig)
	Get(from, to) is one array read. Faction -1 is "no faction": NEUTRAL to everything, and everything is NEUTRAL to it
	Built by the AttackLoader on clients and Server, before the EntityLoader resolves the factions of entities
*/
public static class FactionTable{
	private static string[] names = new string[0];
	private static Dictionary<string, int> indexes = new Dictionary<string, int>();
	private static byte[] matrix = new byte[0];
	private static int count;


	public static void Build(FactionConfig config){
		FactionRelation relation;
		int from, to;

		names = config.factions != null ? config.factions : new string[0];
		count = names.Length;
		indexes.Clear();

		for(int i=0; i < count; i++){
			if(string.IsNullOrEmpty(names[i]))
				throw new DeserializationErrorException($"[FactionTable] FACTIONS.json: faction {i} has no name");
			if(indexes.ContainsKey(names[i]))
				throw new DeserializationErrorException($"[FactionTable] FACTIONS.json: faction {names[i]} is listed twice");

			indexes.Add(names[i], i);
		}

		matrix = new byte[count * count];

		for(int a=0; a < count; a++){
			for(int b=0; b < count; b++)
				matrix[a * count + b] = (byte)(a == b ? FactionRelation.ALLY : FactionRelation.NEUTRAL);
		}

		if(config.relations == null)
			return;

		for(int i=0; i < config.relations.Length; i++){
			FactionRelationDef def = config.relations[i];
			string context = $"FACTIONS.json relations[{i}]";

			from = GetIndex(def.from, context);
			to = GetIndex(def.to, context);

			if(!Enum.TryParse(def.relation, out relation) || !Enum.IsDefined(typeof(FactionRelation), relation) || relation == FactionRelation.SELF)
				throw new DeserializationErrorException($"[FactionTable] {context}: relation {def.relation} isn't HOSTILE, NEUTRAL or ALLY");

			matrix[from * count + to] = (byte)relation;

			if(def.mutual)
				matrix[to * count + from] = (byte)relation;
		}
	}

	// Index of a faction name. Throws when it doesn't exist (load time only)
	public static int GetIndex(string name, string context){
		int index;

		if(name == null || !indexes.TryGetValue(name, out index))
			throw new DeserializationErrorException($"[FactionTable] {context}: faction {name} isn't in FACTIONS.json");

		return index;
	}

	public static bool Contains(string name){return name != null && indexes.ContainsKey(name);}
	public static int Count(){return count;}
	public static string GetName(int index){return index >= 0 && index < count ? names[index] : "none";}

	// How from regards to
	public static FactionRelation Get(int from, int to){
		if(from < 0 || to < 0)
			return FactionRelation.NEUTRAL;

		return (FactionRelation)matrix[from * count + to];
	}
}
