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

	[NonSerialized]
	public string[] keys; // SLOTS of them, made by KeyBinds. Input System paths, like <Keyboard>/w. Empty for no key


	public bool HasKey(){
		foreach(string path in this.keys){
			if(path != "")
				return true;
		}

		return false;
	}

	// Escape cancels picking a key, so only the action that has it by default can use it
	public bool CanUseEscape(){return this.key == KeyBinds.ESCAPE;}

	public string GetTextKey(){return KeyBinds.TEXT_PREFIX + this.name;}
	public string GetDescriptionKey(){return KeyBinds.TEXT_PREFIX + (string.IsNullOrEmpty(this.description) ? this.name : this.description) + ".description";}
}
