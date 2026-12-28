using System;

// Actions shown together in Options > Controls. Its fields are explained in Resources/Controls/KEYBINDS.json
[Serializable]
public class KeyBindGroup{
	public string name = "";
	public bool debugOnly = false;
	public KeyBind[] binds = new KeyBind[0];


	public bool IsVisible(){return !this.debugOnly || Configurations.DEBUG_MODE;}
	public string GetTextKey(){return KeyBinds.GROUP_TEXT_PREFIX + this.name;}

	// Whether one of its actions has no key left
	public bool HasMissingKey(){
		foreach(KeyBind bind in this.binds){
			if(!bind.HasKey())
				return true;
		}

		return false;
	}
}
