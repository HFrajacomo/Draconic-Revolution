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
	public string menuMusic = "";
	public float menuMusicVolume = 1f;
	public float menuMusicFadeTime = 3f;


	// Silences unknown sounds and keeps the volumes inside their range. Must run after the SOUNDS_LIST is loaded
	public void PostDeserializationSetup(){
		this.confirmSound = Validate(this.confirmSound, "confirmSound", AudioUsecase.SFX_CLIP);
		this.backSound = Validate(this.backSound, "backSound", AudioUsecase.SFX_CLIP);
		this.menuMusic = Validate(this.menuMusic, "menuMusic", AudioUsecase.MUSIC_CLIP);
		this.confirmVolume = SoundPicker.ClampVolume(this.confirmVolume, "[UISoundSettings] confirmVolume");
		this.backVolume = SoundPicker.ClampVolume(this.backVolume, "[UISoundSettings] backVolume");
		this.menuMusicVolume = SoundPicker.ClampVolume(this.menuMusicVolume, "[UISoundSettings] menuMusicVolume");
		this.menuMusicFadeTime = Mathf.Max(0f, this.menuMusicFadeTime);
	}

	// Whether a button with that object name goes back, cancels or says no
	public bool IsBackButton(string objectName){
		return Array.IndexOf(this.backButtons, objectName) >= 0;
	}

	private string Validate(string sound, string field, AudioUsecase usecase){
		if(string.IsNullOrEmpty(sound))
			return "";

		if(!AudioLoader.IsSound(sound) || AudioLoader.GetSound(sound).GetUsecaseType() != usecase){
			Debug.LogError($"[UISoundSettings] {field}: \"{sound}\" isn't a sound of type {usecase} of the SOUNDS_LIST. It was ignored");
			return "";
		}

		return sound;
	}
}
