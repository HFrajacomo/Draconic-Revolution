using UnityEngine;
using UnityEngine.UI;

/*
Client only. Put next to a legacy Dropdown to show its options in the player's language: keys[i] is the key of option i
	Code that reads the Dropdown must use the option's index (value), never its text, since the text changes with the language
	It renames the options when shown and when the language changes, like LocalizedText
*/
[DisallowMultipleComponent]
[RequireComponent(typeof(Dropdown))]
public class LocalizedDropdown : MonoBehaviour{
	[Tooltip("Key of each option, in the Dropdown's order")]
	public string[] keys;

	private Dropdown dropdown;


	void Awake(){
		this.dropdown = GetComponent<Dropdown>();
	}

	void OnEnable(){
		Localization.LanguageChanged += Refresh;
		Refresh();
	}

	void OnDisable(){
		Localization.LanguageChanged -= Refresh;
	}

	public void Refresh(){
		if(this.keys == null || !Localization.IsLoaded())
			return;

		for(int i = 0; i < this.keys.Length && i < this.dropdown.options.Count; i++){
			if(!string.IsNullOrEmpty(this.keys[i]))
				this.dropdown.options[i].text = Localization.Get(this.keys[i]);
		}

		this.dropdown.RefreshShownValue();
	}
}
