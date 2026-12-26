using System;
using UnityEngine;

// Root of Resources/Audio/UI_SOUNDS.json. Every field is explained there
[Serializable]
public class UISoundSettings{
	public string confirmSound = "";
	public float confirmVolume = 1f;
	public string backSound = "";
	public float backVolume = 1f;
	public string[] backButtons = new string[0];


	// Silences unknown sounds and keeps the volumes inside their range. Must run after the SOUNDS_LIST is loaded
	public void PostDeserializationSetup(){
		this.confirmSound = Validate(this.confirmSound, "confirmSound");
		this.backSound = Validate(this.backSound, "backSound");
		this.confirmVolume = SoundPicker.ClampVolume(this.confirmVolume, "[UISoundSettings] confirmVolume");
		this.backVolume = SoundPicker.ClampVolume(this.backVolume, "[UISoundSettings] backVolume");
	}

	// Whether a button with that object name goes back, cancels or says no
	public bool IsBackButton(string objectName){
		return Array.IndexOf(this.backButtons, objectName) >= 0;
	}

	private string Validate(string sound, string field){
		if(string.IsNullOrEmpty(sound))
			return "";

		if(!AudioLoader.IsSound(sound) || AudioLoader.GetSound(sound).GetUsecaseType() != AudioUsecase.SFX_CLIP){
			Debug.LogError($"[UISoundSettings] {field}: \"{sound}\" isn't an SFX_CLIP sound of the SOUNDS_LIST. It was ignored");
			return "";
		}

		return sound;
	}
}
