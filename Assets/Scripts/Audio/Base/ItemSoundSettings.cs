using System;
using UnityEngine;

// Root of Resources/Audio/ITEM_SOUNDS.json. Every field is explained there
[Serializable]
public class ItemSoundSettings{
	public string[] pickupSounds = new string[0];
	public float pickupVolume = 1f;
	public float minPitch = 0.95f;
	public float maxPitch = 1.05f;
	public float minRepeatSeconds = 0.07f;
	public int maxVoices = 8;

	[NonSerialized] public Sound[] pickups = new Sound[0];


	// Finds every sound and keeps the values inside the range the sounds can work with. Must run after the SOUNDS_LIST is loaded
	public void PostDeserializationSetup(){
		this.pickups = SoundPicker.Find(this.pickupSounds, "[ItemSoundSettings] pickupSounds");
		this.pickupVolume = SoundPicker.ClampVolume(this.pickupVolume, "[ItemSoundSettings] pickupVolume");
		this.minPitch = Mathf.Clamp(this.minPitch, 0.1f, 3f);
		this.maxPitch = Mathf.Clamp(this.maxPitch, this.minPitch, 3f);
		this.minRepeatSeconds = Mathf.Max(this.minRepeatSeconds, 0f);
		this.maxVoices = Mathf.Clamp(this.maxVoices, 1, 64);
	}
}
