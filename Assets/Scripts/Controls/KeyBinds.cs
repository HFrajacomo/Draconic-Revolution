using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;

/*
Client only. The keys of the player's actions, picked in Options > Controls
	The actions and their default keys come from Resources/Controls/KEYBINDS.json. The player's keys are in controls.cfg, next to config.cfg, and are read
	and written with it (Configurations). Apply gives them to the actions of PlayerControls.inputactions when a world opens, and when they change inside one
	A key is saved by its position on the keyboard, under the name it has in an American one: <Keyboard>/w is Z on a French keyboard. KeyNames gives the
	name that the player sees
	Two actions never have the same key: SetKey takes it from the one that had it. Only actions that are never used together can share one (sharesWith)
See Game Details/Controls.md
*/
public static class KeyBinds{
	public static readonly string ESCAPE = "<Keyboard>/escape";
	public static readonly string TEXT_PREFIX = "options.controls.";
	public static readonly string GROUP_TEXT_PREFIX = "options.group.";

	private static readonly string PROFILE_RESPATH = "Controls/KEYBINDS";
	private static readonly string FILE_NAME = "controls.cfg";
	private static readonly string NO_KEY = "none";
	private static readonly string FILE_HEADER = "# The keys of each action, in the order of Options > Controls: \"action: first key, second key\". \"none\" is no key.\n" +
		"# Keys have the name of their position on an American keyboard. An action that isn't here, or a key that doesn't exist, uses the default\n";

	private static KeyBindProfile profile; // null until it's first needed


	public static IReadOnlyList<KeyBindGroup> GetGroups(){
		LoadIfNeeded();
		return profile.groups;
	}

	/*
	Gives a key to an action, in one of its slots. An empty path only removes the key that is there
		Returns the action that lost the key, or null if none did. Actions the player can't see (the ones of Debug Mode) lose it without being told
	*/
	public static KeyBind SetKey(KeyBind bind, int slot, string path){
		KeyBind loser = null;

		if(path != ""){
			foreach(KeyBindGroup group in GetGroups()){
				foreach(KeyBind other in group.binds){
					if(bind.CanShareWith(other))
						continue;

					if(RemoveKey(other, path) && other != bind && group.IsVisible())
						loser = other;
				}
			}
		}

		bind.keys[slot] = path;
		return loser;
	}

	public static void RestoreDefaults(){
		foreach(KeyBindGroup group in GetGroups()){
			foreach(KeyBind bind in group.binds)
				SetDefault(bind);
		}
	}

	// The names of the keys of an action, like "Left Ctrl / F". Empty if it has none
	public static string GetKeyText(string name){
		StringBuilder sb = new StringBuilder();

		foreach(KeyBindGroup group in GetGroups()){
			foreach(KeyBind bind in group.binds){
				if(bind.name != name)
					continue;

				foreach(string path in bind.keys){
					if(path != "")
						sb.Append(sb.Length > 0 ? " / " : "").Append(KeyNames.Get(path));
				}

				return sb.ToString();
			}
		}

		Debug.LogError($"[KeyBinds] The action \"{name}\" isn't in Resources/{PROFILE_RESPATH}");
		return "";
	}

	// Reads the player's keys, which undoes the changes since the last Save
	public static void Load(){
		Dictionary<string, string[]> lines;
		Dictionary<string, KeyBind> used = new Dictionary<string, KeyBind>(); // The first action that took each key

		LoadProfile();
		lines = ReadFile();

		// The keys of the file first: a default key never takes one of them
		foreach(KeyBindGroup group in profile.groups){
			foreach(KeyBind bind in group.binds){
				string[] keys;

				if(!lines.TryGetValue(bind.name, out keys))
					continue;

				for(int i=0; i < KeyBind.SLOTS; i++)
					bind.keys[i] = keys[i] == "" || (keys[i] == ESCAPE && !bind.CanUseEscape()) || !TryUse(used, keys[i], bind) ? "" : keys[i];
			}
		}

		foreach(KeyBindGroup group in profile.groups){
			foreach(KeyBind bind in group.binds){
				if(lines.ContainsKey(bind.name))
					continue;

				SetDefault(bind);

				if(!TryUse(used, bind.key, bind))
					bind.keys[0] = "";
			}
		}
	}

	public static void Save(){
		StringBuilder sb = new StringBuilder(FILE_HEADER);

		foreach(KeyBindGroup group in GetGroups()){
			sb.Append('\n');

			foreach(KeyBind bind in group.binds){
				sb.Append(bind.name).Append(": ");

				for(int i=0; i < KeyBind.SLOTS; i++)
					sb.Append(i > 0 ? ", " : "").Append(bind.keys[i] == "" ? NO_KEY : bind.keys[i]);

				sb.Append('\n');
			}
		}

		File.WriteAllText(GetFilePath(), sb.ToString());
	}

	// Gives the player's keys to the actions of a PlayerInput
	public static void Apply(PlayerInput input){
		bool wasActive = input.inputIsActive;

		// The input is off meanwhile, or every key would set all of them up again
		if(wasActive)
			input.DeactivateInput();

		foreach(KeyBindGroup group in GetGroups()){
			foreach(KeyBind bind in group.binds){
				for(int i=0; i < KeyBind.SLOTS; i++)
					SetBinding(input.actions, bind, i, bind.keys[i]);
			}
		}

		// Fixed keys give way to the ones of the player
		foreach(KeyBind bind in profile.fixedBinds)
			SetBinding(input.actions, bind, 0, IsUsed(bind.key) ? "" : bind.key);

		if(wasActive)
			input.ActivateInput();
	}

	// slot counts the bindings of the action, or of one of its parts (up, down, left and right in Movement). An empty path turns the binding off
	private static void SetBinding(InputActionAsset actions, KeyBind bind, int slot, string path){
		InputAction action = actions.FindAction(bind.action);
		int found = 0;

		if(action == null){
			Debug.LogError($"[KeyBinds] The action \"{bind.action}\" of {bind.name} isn't in {actions.name}");
			return;
		}

		for(int i=0; i < action.bindings.Count; i++){
			InputBinding binding = action.bindings[i];
			bool matches = string.IsNullOrEmpty(bind.part) ? !binding.isComposite && !binding.isPartOfComposite : binding.isPartOfComposite && binding.name == bind.part;

			if(!matches || found++ != slot)
				continue;

			action.ApplyBindingOverride(i, path);
			return;
		}

		Debug.LogError($"[KeyBinds] The action \"{bind.action}\" has no binding {slot + 1} for {bind.name} in {actions.name}");
	}

	// Takes a key for an action while loading. False if another action has it, or this one in its other slot
	private static bool TryUse(Dictionary<string, KeyBind> used, string path, KeyBind bind){
		KeyBind owner;

		if(!used.TryGetValue(path, out owner)){
			used.Add(path, bind);
			return true;
		}

		return bind.CanShareWith(owner);
	}

	private static bool IsUsed(string path){
		foreach(KeyBindGroup group in profile.groups){
			foreach(KeyBind bind in group.binds){
				if(Array.IndexOf(bind.keys, path) >= 0)
					return true;
			}
		}

		return false;
	}

	private static bool RemoveKey(KeyBind bind, string path){
		int slot = Array.IndexOf(bind.keys, path);

		if(slot < 0)
			return false;

		bind.keys[slot] = "";
		return true;
	}

	// Its default key in the first slot, and nothing in the others
	private static void SetDefault(KeyBind bind){
		for(int i=0; i < KeyBind.SLOTS; i++)
			bind.keys[i] = i == 0 ? bind.key : "";
	}

	private static void LoadIfNeeded(){
		if(profile == null)
			Load();
	}

	private static void LoadProfile(){
		TextAsset json;

		if(profile != null)
			return;

		json = Resources.Load<TextAsset>(PROFILE_RESPATH);

		if(json == null){
			Debug.LogError($"[KeyBinds] Resources/{PROFILE_RESPATH} was not found");
			profile = new KeyBindProfile();
			return;
		}

		profile = JsonUtility.FromJson<KeyBindProfile>(JsonFormatter.RemoveComments(json.text));

		foreach(KeyBindGroup group in profile.groups){
			foreach(KeyBind bind in group.binds){
				bind.keys = new string[KeyBind.SLOTS];
				SetDefault(bind);
			}
		}
	}

	// The lines of controls.cfg that can be used, by the name of their action. Empty if the player never saved
	private static Dictionary<string, string[]> ReadFile(){
		Dictionary<string, string[]> lines = new Dictionary<string, string[]>();
		string path = GetFilePath();

		if(!File.Exists(path))
			return lines;

		foreach(string line in File.ReadAllLines(path)){
			int separator = line.IndexOf(':');
			string[] texts;
			string[] keys = new string[KeyBind.SLOTS];
			bool valid = true;

			if(line.StartsWith("#") || separator < 0)
				continue;

			texts = line.Substring(separator + 1).Split(',');

			for(int i=0; i < keys.Length; i++){
				string text = i < texts.Length ? texts[i].Trim() : NO_KEY;

				keys[i] = text == NO_KEY ? "" : text;
				valid &= keys[i] == "" || KeyNames.Exists(keys[i]);
			}

			if(valid)
				lines[line.Substring(0, separator).Trim()] = keys;
		}

		return lines;
	}

	private static string GetFilePath(){return EnvironmentVariablesCentral.clientExeDir + "\\" + FILE_NAME;}
}
