using System.Collections.Generic;
using UnityEngine;

/*
Loads combat: the factions (Resources/Combat/FACTIONS.json), the settings (Resources/Combat/COMBAT.json) and every attack listed in
Resources/Combat/Attacks/ATTACK_LIST.txt
	Runs before the AnimationLoader and the EntityLoader: battle styles and entities name attacks and factions
	Loads on clients too, so content errors show in every build and attack codes match. Only the Server resolves hits (CombatSystem)
	An attack's code is its position in the list
	See Game Details/Combat.md and SOPs/add_new_attack.md
*/
public class AttackLoader : BaseLoader {
	private static readonly string FACTIONS_RESPATH = "Combat/FACTIONS";
	private static readonly string CONFIG_RESPATH = "Combat/COMBAT";
	private static readonly string ATTACK_LIST_RESPATH = "Combat/Attacks/ATTACK_LIST";
	private static readonly string ATTACK_RESPATH = "Combat/Attacks/";

	private static CombatConfig config;
	private static AttackDefinition[] attacks = new AttackDefinition[0];
	private static Dictionary<string, AttackDefinition> attacksByName = new Dictionary<string, AttackDefinition>();


	// Clients and the Server load the same data
	public AttackLoader(bool client){}

	public override bool Load(){
		List<AttackDefinition> loaded = new List<AttackDefinition>();
		AttackDefinition attack;
		TextAsset textAsset;
		string json;

		// Factions
		textAsset = Resources.Load<TextAsset>(FACTIONS_RESPATH);

		if(textAsset == null)
			throw new DeserializationErrorException("[AttackLoader] Couldn't locate Combat/FACTIONS.json");

		json = JsonFormatter.RemoveComments(textAsset.text);
		PolymorphicJson.WarnUnknownKeys(json, typeof(FactionConfig), "FACTIONS");
		FactionTable.Build(JsonUtility.FromJson<FactionConfig>(json));

		// Settings
		textAsset = Resources.Load<TextAsset>(CONFIG_RESPATH);

		if(textAsset == null)
			throw new DeserializationErrorException("[AttackLoader] Couldn't locate Combat/COMBAT.json");

		json = JsonFormatter.RemoveComments(textAsset.text);
		config = JsonUtility.FromJson<CombatConfig>(json);
		PolymorphicJson.WarnUnknownKeys(json, typeof(CombatConfig), "COMBAT");
		config.PostDeserialize();

		// Attacks
		attacksByName.Clear();

		foreach(string entry in ParseAttackList()){
			textAsset = Resources.Load<TextAsset>(ATTACK_RESPATH + entry);

			if(textAsset == null)
				throw new DeserializationErrorException($"[AttackLoader] Attack {entry} has no JSON file");

			attack = AttackDefinition.Deserialize(textAsset.text, entry);

			if(attack.name != entry)
				throw new DeserializationErrorException($"[AttackLoader] Attack file {entry} has the name {attack.name}. They must be the same");
			if(attacksByName.ContainsKey(entry))
				throw new DeserializationErrorException($"[AttackLoader] Attack {entry} is listed twice");

			attack.PostDeserialize(loaded.Count);
			attacksByName.Add(entry, attack);
			loaded.Add(attack);
		}

		attacks = loaded.ToArray();
		return true;
	}

	public static CombatConfig GetConfig(){return config;}
	public static int GetCount(){return attacks.Length;}
	public static AttackDefinition Get(int code){return attacks[code];}
	public static bool IsValidCode(int code){return code >= 0 && code < attacks.Length;}
	public static bool TryGet(string name, out AttackDefinition attack){
		if(name == null){
			attack = null;
			return false;
		}

		return attacksByName.TryGetValue(name, out attack);
	}

	// An attack by name. Throws when it doesn't exist (load time only)
	public static AttackDefinition Find(string name, string context){
		AttackDefinition attack;

		if(!TryGet(name, out attack))
			throw new DeserializationErrorException($"[AttackLoader] {context}: attack {name} isn't in ATTACK_LIST.txt");

		return attack;
	}

	private List<string> ParseAttackList(){
		TextAsset textAsset = Resources.Load<TextAsset>(ATTACK_LIST_RESPATH);
		List<string> entries = new List<string>();

		if(textAsset == null)
			throw new DeserializationErrorException("[AttackLoader] Couldn't locate Combat/Attacks/ATTACK_LIST");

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
