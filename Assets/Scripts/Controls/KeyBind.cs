using System;

// An action of the player and the keys that do it. Its fields are explained in Resources/Controls/KEYBINDS.json
[Serializable]
public class KeyBind{
	public static readonly int SLOTS = 2; // Keys an action can have

	public string name = "";
	public string description = "";
	public string action = "";
	public string part = "";
	public string key = "";
	public string sharesWith = "";

	[NonSerialized]
	public string[] keys; // SLOTS of them, made by KeyBinds. Input System paths, like <Keyboard>/w. Empty for no key


	public bool HasKey(){
		foreach(string path in this.keys){
			if(path != "")
				return true;
		}

		return false;
	}

	// Two actions never have the same key, except the ones that can't be used at the same time (sharesWith in either of them)
	public bool CanShareWith(KeyBind other){
		return other != this && ((!string.IsNullOrEmpty(this.sharesWith) && this.sharesWith == other.name) || (!string.IsNullOrEmpty(other.sharesWith) && other.sharesWith == this.name));
	}

	// Escape cancels picking a key, so only the action that has it by default can use it
	public bool CanUseEscape(){return this.key == KeyBinds.ESCAPE;}

	public string GetTextKey(){return KeyBinds.TEXT_PREFIX + this.name;}
	public string GetDescriptionKey(){return KeyBinds.TEXT_PREFIX + (string.IsNullOrEmpty(this.description) ? this.name : this.description) + ".description";}
}
