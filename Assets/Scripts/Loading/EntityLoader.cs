using System.Collections.Generic;
using UnityEngine;

/*
Loads every EntityDefinition listed in Resources/Entities/ENTITY_LIST
	The list is append only: a definition's ID is its position, and IDs are stored in saves and sent to clients
	Runs after every other loader, since definitions reference voxels and items by name
*/
public class EntityLoader : BaseLoader {
	private static readonly string ENTITY_LIST_RESPATH = "Entities/ENTITY_LIST";
	private static readonly string ENTITY_RESPATH = "Entities/";
	private static bool isClient;

	private static EntityDefinition[] definitions = new EntityDefinition[0];
	private static Dictionary<string, ushort> codenameToID = new Dictionary<string, ushort>();


	public EntityLoader(bool client){
		isClient = client;
	}

	public override bool Load(){
		List<string> entries = ParseEntityList();
		List<EntityDefinition> loaded = new List<EntityDefinition>();
		TextAsset textAsset;
		EntityDefinition definition;

		codenameToID.Clear();

		for(int i=0; i < entries.Count; i++){
			textAsset = Resources.Load<TextAsset>(ENTITY_RESPATH + entries[i]);

			if(textAsset == null)
				throw new DeserializationErrorException($"[EntityLoader] Entity {entries[i]} has no JSON file and wasn't loaded");

			definition = EntityDefinition.Deserialize(textAsset.text, entries[i]);

			if(definition.name != entries[i])
				throw new DeserializationErrorException($"[EntityLoader] Entity file {entries[i]} has the name {definition.name}. They must be the same");
			if(codenameToID.ContainsKey(entries[i]))
				throw new DeserializationErrorException($"[EntityLoader] Entity {entries[i]} is listed twice");

			definition.id = (ushort)i;
			codenameToID.Add(entries[i], (ushort)i);
			loaded.Add(definition);
		}

		definitions = loaded.ToArray();
		return true;
	}

	// Voxel tables first: line of sight, pathing profiles and walking bodies are built from them
	public override void RunPostDeserializationRoutine(){
		NavTables.Build();
		VoxelMoveEffects.Build();

		foreach(EntityDefinition definition in definitions)
			definition.PostDeserialize();
	}

	// Frees the native memory of every definition and of the voxel tables. Called by the Server when it closes, after the PathScheduler stopped
	public static void DisposeNative(){
		foreach(EntityDefinition definition in definitions)
			definition.Dispose();

		NavTables.Dispose();
		VoxelMoveEffects.Dispose();
	}

	public static int Count(){return definitions.Length;}

	// Names of the definitions of an EntityType, in ID order (console suggestions)
	public static string[] GetNames(EntityType type){
		List<string> names = new List<string>();

		foreach(EntityDefinition definition in definitions){
			if(definition.type == type)
				names.Add(definition.name);
		}

		return names.ToArray();
	}

	public static bool TryGetDefinition(string codename, out EntityDefinition definition){
		ushort id;

		if(codenameToID.TryGetValue(codename, out id)){
			definition = definitions[id];
			return true;
		}

		definition = null;
		return false;
	}

	public static EntityDefinition GetDefinition(ushort id){return definitions[id];}
	public static EntityDefinition GetDefinition(string codename){return definitions[codenameToID[codename]];}
	public static ushort GetID(string codename){return codenameToID[codename];}
	public static bool Contains(string codename){return codenameToID.ContainsKey(codename);}

	private List<string> ParseEntityList(){
		TextAsset textAsset = Resources.Load<TextAsset>(ENTITY_LIST_RESPATH);
		List<string> entries = new List<string>();

		if(textAsset == null)
			throw new DeserializationErrorException("[EntityLoader] Couldn't locate ENTITY_LIST while loading");

		foreach(string line in textAsset.text.Replace("\r", "").Split("\n")){
			if(line.Length == 0)
				continue;
			if(line[0] == '#')
				continue;
			if(line[0] == ' ')
				continue;

			entries.Add(line.Trim());
		}

		if(entries.Count > ushort.MaxValue)
			throw new UshortLimitException("[EntityLoader] Number of entities is bigger than the ushort limit");

		return entries;
	}
}
