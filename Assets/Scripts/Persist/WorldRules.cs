using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

/*
Rules of one world, kept in <world folder>/rules.cfg (one "name=value" per line, lines starting with # are comments)
	The file is written with the default of every rule when it's missing, and again by the SetRule command. Unknown names are kept
	out of it and logged, so an old file never breaks a world
	Read by the Server through ChunkLoader_Server.worldRules. On the Client, only CreateWorldMenu uses it, to write the rules of a new world. Rules:
		mobVoxelDamage (default true): attacks of anything that isn't a player (monsters, their projectiles) can damage voxels
		startingBiome (default none): codename of the biome the world spawn is searched in (see SpawnFinder). none searches around the world origin.
			The spawn is only searched when the first player joins, or when the saved one isn't solid ground anymore
	To add a rule: a field, an entry in NAMES and DESCRIPTIONS, and its case in Get and TrySet
*/
public class WorldRules{
	public static readonly string NO_BIOME = "none";

	public bool mobVoxelDamage = true;
	public string startingBiome = NO_BIOME; // Codename in BIOME_LIST, or NO_BIOME

	public static readonly string FILE_NAME = "rules.cfg";
	public static readonly string[] NAMES = {"mobVoxelDamage", "startingBiome"};
	private static readonly string[] DESCRIPTIONS = {
		"true: attacks of monsters and their projectiles can damage voxels. false: only players damage voxels",
		"Codename of the biome where players start, like BASE_Desert, or none. Only used before the first player joins, or if the spawn stops being solid ground"
	};

	private string path;


	public WorldRules(string worldDir){
		this.path = worldDir != null ? worldDir + FILE_NAME : null;
		Load();
	}

	// The value of a rule as text. null when there's no rule with that name
	public string Get(string name){
		switch(name){
			case "mobVoxelDamage":
				return this.mobVoxelDamage ? "true" : "false";
			case "startingBiome":
				return this.startingBiome;
			default:
				return null;
		}
	}

	// Sets a rule from text, without saving it. error explains what is wrong
	public bool TrySet(string name, string value, out string error){
		bool flag;

		switch(name){
			case "mobVoxelDamage":
				if(!TryParseBool(value, out flag)){
					error = "\"" + value + "\" is not true or false";
					return false;
				}

				this.mobVoxelDamage = flag;
				break;
			case "startingBiome":
				string codename = FindStartingBiome(value);

				if(codename == null){
					error = "\"" + value + "\" is not a biome players can start in. Use " + NO_BIOME + ", " + string.Join(", ", BiomeLoader.GetStartingBiomes().ConvertAll(biome => biome.codename));
					return false;
				}

				this.startingBiome = codename;
				break;
			default:
				error = "\"" + name + "\" is not a rule. Rules: " + string.Join(", ", NAMES);
				return false;
		}

		error = null;
		return true;
	}

	// The rule's real name, whatever the case it was typed in. null when there's none
	public static string FindName(string name){
		for(int i=0; i < NAMES.Length; i++){
			if(string.Equals(NAMES[i], name, StringComparison.OrdinalIgnoreCase))
				return NAMES[i];
		}

		return null;
	}

	// The codename of a starting biome, or NO_BIOME, whatever the case it was typed in. null when it's neither
	private static string FindStartingBiome(string value){
		if(string.Equals(value, NO_BIOME, StringComparison.OrdinalIgnoreCase))
			return NO_BIOME;

		foreach(Biome biome in BiomeLoader.GetStartingBiomes()){
			if(string.Equals(value, biome.codename, StringComparison.OrdinalIgnoreCase))
				return biome.codename;
		}

		return null;
	}

	public static string GetDescription(string name){
		for(int i=0; i < NAMES.Length; i++){
			if(NAMES[i] == name)
				return DESCRIPTIONS[i];
		}

		return "";
	}

	public void Save(){
		StringBuilder builder = new StringBuilder();

		if(this.path == null)
			return;

		builder.Append("# Rules of this world. Change them here while the server is closed, or with the SetRule command\n");

		for(int i=0; i < NAMES.Length; i++){
			builder.Append("# ").Append(DESCRIPTIONS[i]).Append('\n');
			builder.Append(NAMES[i]).Append('=').Append(Get(NAMES[i])).Append('\n');
		}

		try{
			File.WriteAllText(this.path, builder.ToString());
		}
		catch(Exception e){
			Debug.LogError("[WorldRules] Couldn't write " + this.path + ": " + e.Message);
		}
	}

	private void Load(){
		string[] lines;
		string line, name, error;
		int separator;

		if(this.path == null)
			return;

		if(!File.Exists(this.path)){
			Save();
			return;
		}

		try{
			lines = File.ReadAllLines(this.path);
		}
		catch(Exception e){
			Debug.LogError("[WorldRules] Couldn't read " + this.path + ", using the default rules: " + e.Message);
			return;
		}

		for(int i=0; i < lines.Length; i++){
			line = lines[i].Trim();

			if(line.Length == 0 || line[0] == '#')
				continue;

			separator = line.IndexOf('=');

			if(separator <= 0){
				Debug.LogWarning("[WorldRules] " + FILE_NAME + " line " + (i+1) + " isn't name=value: ignored");
				continue;
			}

			name = FindName(line.Substring(0, separator).Trim());

			if(name == null){
				Debug.LogWarning("[WorldRules] " + FILE_NAME + " line " + (i+1) + ": \"" + line.Substring(0, separator).Trim() + "\" is not a rule: ignored");
				continue;
			}

			if(!TrySet(name, line.Substring(separator + 1).Trim(), out error))
				Debug.LogWarning("[WorldRules] " + FILE_NAME + " line " + (i+1) + ": " + error + ". Using " + Get(name));
		}
	}

	// true/false, also on/off and 1/0
	public static bool TryParseBool(string value, out bool flag){
		switch(value.ToLowerInvariant()){
			case "true":
			case "on":
			case "1":
				flag = true;
				return true;
			case "false":
			case "off":
			case "0":
				flag = false;
				return true;
		}

		flag = false;
		return false;
	}
}
