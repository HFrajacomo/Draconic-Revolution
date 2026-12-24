using UnityEngine;
using UnityEngine.UI;
using TMPro;

/*
Client only. Put next to a Text or TMP text to show the text of a key in the player's language (see Localization)
	It writes the text when the object is shown and when the language changes, never every frame
	Texts that code fills (world names, numbers, the countdown...) must not have it, or it would overwrite them
	Most are added by Editor Tools/Localization/Bind Scene Texts (LocalizationSetup), which knows each text's key
	Without the Loader (opening a scene directly in the Editor), it leaves the text that is in the scene
*/
[DisallowMultipleComponent]
public class LocalizedText : MonoBehaviour{
	[Tooltip("Key of the text in Resources/Localization/<language>/*.json, like menu.main.singleplayer")]
	public string key;
	[Tooltip("Optional. Shown when no language has the key, instead of [key]: for content whose English name lives in its own file")]
	public string fallbackText;

	private Text legacyText;
	private TMP_Text tmpText;


	void Awake(){
		this.legacyText = GetComponent<Text>();
		this.tmpText = GetComponent<TMP_Text>();
	}

	void OnEnable(){
		Localization.LanguageChanged += Refresh;
		Refresh();
	}

	void OnDisable(){
		Localization.LanguageChanged -= Refresh;
	}

	// Shows another key. With a fallbackText, that text is shown when no language has the key (see Localization.GetOr)
	public void SetKey(string newKey, string newFallbackText=null){
		this.key = newKey;
		this.fallbackText = newFallbackText;
		Refresh();
	}

	public void Refresh(){
		string text;

		if(string.IsNullOrEmpty(this.key) || !Localization.IsLoaded())
			return;

		text = string.IsNullOrEmpty(this.fallbackText) ? Localization.Get(this.key) : Localization.GetOr(this.key, this.fallbackText);

		if(this.legacyText != null)
			this.legacyText.text = text;
		else if(this.tmpText != null)
			this.tmpText.text = text;
	}
}
