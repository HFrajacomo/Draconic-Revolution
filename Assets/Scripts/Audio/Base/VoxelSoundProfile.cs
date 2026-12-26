using System;
using System.Collections.Generic;
using UnityEngine;

// What happened to a voxel that makes a sound
public enum VoxelSoundAction : byte{
	WALK,
	HIT,
	BREAK,
	PLACE,
	FELL,
	WET_WALK
}

/*
Sounds of the voxels that name this profile in their JSON ("soundProfile"), deserialized from Resources/Audio/VOXEL_SOUND_PROFILES.json
	Every field is explained in the JSON file. A profile without hit or fell sounds uses its break sounds,
	one without wet walk sounds uses its walk sounds, and any other empty list is silent
*/
[Serializable]
public class VoxelSoundProfile{
	public string name;
	public string[] walkSounds;
	public string[] wetWalkSounds;
	public string[] hitSounds;
	public string[] breakSounds;
	public string[] placeSounds;
	public string[] fellSounds;
	public float walkVolume = 1f;
	public float wetWalkVolume = 1f;
	public float hitVolume = 1f;
	public float breakVolume = 1f;
	public float placeVolume = 1f;
	public float fellVolume = 1f;

	// Indexed by VoxelSoundAction
	private Sound[][] sounds;
	private float[] volumes;
	private Sound[] lastPlayed;

	// 3D SFX play at up to 0.2 volume (AudioTrackSFX3D), so an AudioSource can't get louder than 5 times that
	public static readonly float MAX_VOLUME = 5f;


	// Must run after the SOUNDS_LIST is loaded
	public void PostDeserializationSetup(){
		Sound[] walking = FindSounds(this.walkSounds);
		Sound[] wetWalking = FindSounds(this.wetWalkSounds);
		Sound[] breaking = FindSounds(this.breakSounds);
		Sound[] hitting = FindSounds(this.hitSounds);
		Sound[] felling = FindSounds(this.fellSounds);
		bool hasWetWalk = wetWalking.Length > 0;
		bool hasHit = hitting.Length > 0;
		bool hasFell = felling.Length > 0;

		this.sounds = new Sound[][]{walking, hasHit ? hitting : breaking, breaking, FindSounds(this.placeSounds), hasFell ? felling : breaking, hasWetWalk ? wetWalking : walking};
		this.volumes = new float[]{ClampVolume(this.walkVolume), ClampVolume(hasHit ? this.hitVolume : this.breakVolume), ClampVolume(this.breakVolume), ClampVolume(this.placeVolume), ClampVolume(hasFell ? this.fellVolume : this.breakVolume), ClampVolume(hasWetWalk ? this.wetWalkVolume : this.walkVolume)};
		this.lastPlayed = new Sound[this.sounds.Length];
	}

	public bool HasSound(VoxelSoundAction action){return this.sounds[(int)action].Length > 0;}
	public float GetVolume(VoxelSoundAction action){return this.volumes[(int)action];}
	public Sound[] GetSounds(VoxelSoundAction action){return this.sounds[(int)action];}

	// The last sound of an action that was actually heard, whoever caused it
	public Sound GetLastPlayed(VoxelSoundAction action){return this.lastPlayed[(int)action];}
	public void SetLastPlayed(VoxelSoundAction action, Sound sound){this.lastPlayed[(int)action] = sound;}

	// Picks a sound at random, never the previous one if there are others. Null if the action is silent
	public Sound Pick(VoxelSoundAction action, Sound previous){
		Sound[] options = this.sounds[(int)action];
		int last;

		if(options.Length == 0)
			return null;
		if(options.Length == 1)
			return options[0];

		last = Array.IndexOf(options, previous);

		if(last < 0)
			return options[UnityEngine.Random.Range(0, options.Length)];

		// Any of the others: the options after the last one, wrapping around
		return options[(last + UnityEngine.Random.Range(1, options.Length)) % options.Length];
	}

	private Sound[] FindSounds(string[] names){
		List<Sound> found = new List<Sound>();

		if(names == null)
			return new Sound[0];

		foreach(string sound in names){
			if(!AudioLoader.IsSound(sound) || AudioLoader.GetSound(sound).GetUsecaseType() != AudioUsecase.SFX_3D){
				Debug.LogError($"[VoxelSoundProfile] {this.name}: \"{sound}\" isn't an SFX_3D sound of the SOUNDS_LIST. It was ignored");
				continue;
			}

			found.Add(AudioLoader.GetSound(sound));
		}

		return found.ToArray();
	}

	private float ClampVolume(float volume){
		if(volume < 0f || volume > MAX_VOLUME)
			Debug.LogWarning($"[VoxelSoundProfile] {this.name}: the volume {volume} is outside of 0 to {MAX_VOLUME}, so it was clamped");

		return Mathf.Clamp(volume, 0f, MAX_VOLUME);
	}
}

// Settings shared by every voxel sound. Every field is explained in VOXEL_SOUND_PROFILES.json
[Serializable]
public class VoxelSoundSettings{
	public float strideBase = 1f;
	public float stridePerSpeed = 0.25f;
	public float minStepSeconds = 0.22f;
	public float minSpeed = 0.4f;
	public float minAirSeconds = 0.2f;
	public float minPitch = 0.92f;
	public float maxPitch = 1.08f;
	public int maxVoices = 24;

	// Keeps every value inside the range the sounds can work with
	public void Validate(){
		this.strideBase = Mathf.Max(this.strideBase, 0.1f);
		this.stridePerSpeed = Mathf.Max(this.stridePerSpeed, 0f);
		this.minStepSeconds = Mathf.Max(this.minStepSeconds, 0f);
		this.minSpeed = Mathf.Max(this.minSpeed, 0.01f);
		this.minAirSeconds = Mathf.Max(this.minAirSeconds, 0f);
		this.minPitch = Mathf.Clamp(this.minPitch, 0.1f, 3f);
		this.maxPitch = Mathf.Clamp(this.maxPitch, this.minPitch, 3f);
		this.maxVoices = Mathf.Clamp(this.maxVoices, 1, 64);
	}
}

// Root of VOXEL_SOUND_PROFILES.json
[Serializable]
public class VoxelSoundProfileList{
	public VoxelSoundSettings settings = new VoxelSoundSettings();
	public VoxelSoundProfile[] profiles = new VoxelSoundProfile[0];
}
