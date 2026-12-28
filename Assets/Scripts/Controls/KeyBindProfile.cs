using System;

// Root of Resources/Controls/KEYBINDS.json, which explains its fields
[Serializable]
public class KeyBindProfile{
	public KeyBindGroup[] groups = new KeyBindGroup[0];
	public KeyBind[] fixedBinds = new KeyBind[0];
}
