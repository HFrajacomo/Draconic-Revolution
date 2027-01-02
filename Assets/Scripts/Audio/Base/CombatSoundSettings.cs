using System;
using UnityEngine;

// Sounds of one attack. Every field is explained in COMBAT_SOUNDS.json
[Serializable]
public class CombatSound{
	public string attack;
	public string[] swingSounds;
	public string[] hitSounds;
	public string[] impactSounds = new string[0];
	public float swingVolume = 1f;
	public float hitVolume = 1f;
	public float voxelHitVolume = 0.4f;
	public float impactVolume = 1f;

	[NonSerialized] public Sound[] swings;
	[NonSerialized] public Sound[] hits;
	[NonSerialized] public Sound[] impacts;
	// The last ones heard, so they aren't repeated
	[NonSerialized] public Sound lastSwing;
	[NonSerialized] public Sound lastHit;
	[NonSerialized] public Sound lastImpact;


	// Must run after the SOUNDS_LIST is loaded
	public void PostDeserializationSetup(){
		string context = $"[CombatSound] {this.attack}";

		this.swings = SoundPicker.Find(this.swingSounds, context);
		this.hits = SoundPicker.Find(this.hitSounds, context);
		this.impacts = SoundPicker.Find(this.impactSounds, context);
		this.swingVolume = SoundPicker.ClampVolume(this.swingVolume, context);
		this.hitVolume = SoundPicker.ClampVolume(this.hitVolume, context);
		this.voxelHitVolume = SoundPicker.ClampVolume(this.voxelHitVolume, context);
		this.impactVolume = SoundPicker.ClampVolume(this.impactVolume, context);
	}
}

// Sounds of drawing and putting away the weapon of a style. Every field is explained in COMBAT_SOUNDS.json
[Serializable]
public class SheatheSound{
	public string style;
	public string unsheatheSound;
	public string sheatheSound;
	public float volume = 1f;

	// Null: silent
	[NonSerialized] public Sound unsheathe;
	[NonSerialized] public Sound sheathe;


	// Must run after the SOUNDS_LIST is loaded
	public void PostDeserializationSetup(){
		string context = $"[SheatheSound] {this.style}";

		this.unsheathe = Find(this.unsheatheSound, context);
		this.sheathe = Find(this.sheatheSound, context);
		this.volume = SoundPicker.ClampVolume(this.volume, context);
	}

	private static Sound Find(string name, string context){
		Sound[] found;

		if(string.IsNullOrEmpty(name))
			return null;

		found = SoundPicker.Find(new string[]{name}, context);

		return found.Length > 0 ? found[0] : null;
	}
}

// Root of Resources/Audio/COMBAT_SOUNDS.json: the sounds of attacks and styles, and the settings they share
[Serializable]
public class CombatSoundSettings{
	public float minPitch = 0.95f;
	public float maxPitch = 1.05f;
	public int maxVoices = 16;
	public float offHandVolume = 0.5f;
	public string[] playerHurtSounds = new string[0];
	public float playerHurtVolume = 1f;
	public string[] playerDeathSounds = new string[0];
	public float playerDeathVolume = 1f;
	public string[] dodgeSounds = new string[0];
	public float dodgeVolume = 1f;
	public string[] weaponBreakSounds = new string[0];
	public float weaponBreakVolume = 1f;
	public CombatSound[] attacks = new CombatSound[0];
	public SheatheSound[] styles = new SheatheSound[0];

	[NonSerialized] public Sound[] playerHurts;
	[NonSerialized] public Sound[] playerDeaths;
	[NonSerialized] public Sound[] dodges;
	[NonSerialized] public Sound[] weaponBreaks;


	// Finds every sound and keeps the values inside the range the sounds can work with
	public void PostDeserializationSetup(){
		this.minPitch = Mathf.Clamp(this.minPitch, 0.1f, 3f);
		this.maxPitch = Mathf.Clamp(this.maxPitch, this.minPitch, 3f);
		this.maxVoices = Mathf.Clamp(this.maxVoices, 1, 64);

		this.offHandVolume = Mathf.Clamp01(this.offHandVolume);
		this.playerHurts = SoundPicker.Find(this.playerHurtSounds, "[CombatSoundSettings] playerHurtSounds");
		this.playerHurtVolume = SoundPicker.ClampVolume(this.playerHurtVolume, "[CombatSoundSettings] playerHurtVolume");
		this.playerDeaths = SoundPicker.Find(this.playerDeathSounds, "[CombatSoundSettings] playerDeathSounds");
		this.playerDeathVolume = SoundPicker.ClampVolume(this.playerDeathVolume, "[CombatSoundSettings] playerDeathVolume");
		this.dodges = SoundPicker.Find(this.dodgeSounds, "[CombatSoundSettings] dodgeSounds");
		this.dodgeVolume = SoundPicker.ClampVolume(this.dodgeVolume, "[CombatSoundSettings] dodgeVolume");
		this.weaponBreaks = SoundPicker.Find(this.weaponBreakSounds, "[CombatSoundSettings] weaponBreakSounds");
		this.weaponBreakVolume = SoundPicker.ClampVolume(this.weaponBreakVolume, "[CombatSoundSettings] weaponBreakVolume");

		foreach(CombatSound sound in this.attacks)
			sound.PostDeserializationSetup();

		foreach(SheatheSound sound in this.styles)
			sound.PostDeserializationSetup();
	}
}
