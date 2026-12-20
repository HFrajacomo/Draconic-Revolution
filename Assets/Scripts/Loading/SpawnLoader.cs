using System.Collections.Generic;
using UnityEngine;

/*
Loads natural spawning: the settings (Resources/Spawning/SPAWNING.json) and every spawn table listed in Resources/Spawning/Tables/SPAWN_TABLE_LIST
	Runs after the EntityLoader: tables name entities, biomes and voxels, which are checked in RunPostDeserializationRoutine
	Loads on clients too, so content errors show in every build. Only the Server spawns (SpawnScheduler)
	See Game Details/Entity_Spawning.md and SOPs/add_new_spawn_table.md
*/
public class SpawnLoader : BaseLoader {
	private static readonly string CONFIG_RESPATH = "Spawning/SPAWNING";
	private static readonly string TABLE_LIST_RESPATH = "Spawning/Tables/SPAWN_TABLE_LIST";
	private static readonly string TABLE_RESPATH = "Spawning/Tables/";
	private static bool isClient;

	private static SpawningConfig config;
	private static SpawnTable[] tables = new SpawnTable[0];
	private static Dictionary<string, SpawnTable> tablesByName = new Dictionary<string, SpawnTable>();


	public SpawnLoader(bool client){
		isClient = client;
	}

	public override bool Load(){
		TextAsset textAsset = Resources.Load<TextAsset>(CONFIG_RESPATH);
		List<SpawnTable> loaded = new List<SpawnTable>();
		SpawnTable table;

		if(textAsset == null)
			throw new DeserializationErrorException("[SpawnLoader] Couldn't locate Spawning/SPAWNING.json");

		config = JsonUtility.FromJson<SpawningConfig>(JsonFormatter.RemoveComments(textAsset.text));
		PolymorphicJson.WarnUnknownKeys(JsonFormatter.RemoveComments(textAsset.text), typeof(SpawningConfig), "SPAWNING");
		config.PostDeserialize();

		tablesByName.Clear();

		foreach(string entry in ParseTableList()){
			textAsset = Resources.Load<TextAsset>(TABLE_RESPATH + entry);

			if(textAsset == null)
				throw new DeserializationErrorException($"[SpawnLoader] Spawn table {entry} has no JSON file");

			table = SpawnTable.Deserialize(textAsset.text, entry);

			if(table.name != entry)
				throw new DeserializationErrorException($"[SpawnLoader] Spawn table file {entry} has the name {table.name}. They must be the same");
			if(tablesByName.ContainsKey(entry))
				throw new DeserializationErrorException($"[SpawnLoader] Spawn table {entry} is listed twice");

			tablesByName.Add(entry, table);
			loaded.Add(table);
		}

		tables = loaded.ToArray();
		return true;
	}

	// Entities, biomes and voxels are loaded by now
	public override void RunPostDeserializationRoutine(){
		foreach(SpawnTable table in tables){
			if(config.Get(table.categoryType) == null)
				throw new DeserializationErrorException($"[SpawnLoader] Spawn table {table.name} is {table.categoryType}, but SPAWNING.json has no such category");

			table.PostDeserialize();
		}

		SpawnLight.BuildTable();
	}

	public static SpawningConfig GetConfig(){return config;}
	public static SpawnTable[] GetTables(){return tables;}
	public static bool TryGetTable(string name, out SpawnTable table){return tablesByName.TryGetValue(name, out table);}

	private List<string> ParseTableList(){
		TextAsset textAsset = Resources.Load<TextAsset>(TABLE_LIST_RESPATH);
		List<string> entries = new List<string>();

		if(textAsset == null)
			throw new DeserializationErrorException("[SpawnLoader] Couldn't locate Spawning/Tables/SPAWN_TABLE_LIST");

		foreach(string line in textAsset.text.Replace("\r", "").Split("\n")){
			if(line.Length == 0)
				continue;
			if(line[0] == '#')
				continue;
			if(line[0] == ' ')
				continue;

			entries.Add(line.Trim());
		}

		return entries;
	}
}
