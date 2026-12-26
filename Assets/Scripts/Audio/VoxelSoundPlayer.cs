using System;
using System.Collections.Generic;
using UnityEngine;

using Object = UnityEngine.Object;

/*
Client only. Plays the sounds of voxels being walked on, hit, broken and placed, from the sound profile of the voxel (VoxelSoundProfile)
	Sounds come from a fixed pool of AudioSources, created as they're first needed, so playing one never creates a GameObject after that
	They don't belong to a voxel nor an entity: many can play in the same voxel, together with its block SFX (like the fire of a torch)
	The sources are children of a root of the scene, so FloatingOrigin moves them with the world
*/
public class VoxelSoundPlayer{
	private ChunkLoader cl;
	private VoxelSoundSettings settings;
	private List<Voice> voices = new List<Voice>();
	// Volume falloff of each hearing distance
	private Dictionary<AudioVolume, AnimationCurve> falloffs = new Dictionary<AudioVolume, AnimationCurve>();

	// Priorities of AudioSource (0 to 256, 128 for all other sounds): the highest numbers are dropped first when too many sounds play
	private static readonly int STEP_PRIORITY = 200;
	private static readonly int VOXEL_PRIORITY = 140;

	private class Voice{
		public AudioSource source;
		public AudioVolume range = AudioVolume.NONE;
		public float startTime;
	}


	public VoxelSoundPlayer(ChunkLoader cl){
		this.cl = cl;
		this.settings = AudioLoader.GetVoxelSoundSettings();

		foreach(VoxelSoundProfile profile in AudioLoader.GetVoxelSoundProfiles()){
			foreach(VoxelSoundAction action in Enum.GetValues(typeof(VoxelSoundAction))){
				foreach(Sound sound in profile.GetSounds(action))
					cl.audioManager.PreloadSFX(sound.name);
			}
		}
	}

	/*
	Plays the sound of an action on a voxel, in a Unity position. Silent voxels and sounds too far to be heard do nothing
		previous: sound that must not be repeated. If null, it's the last one heard of that action and profile
		Returns the sound that was played, or null if none was
	*/
	public Sound Play(ushort voxel, VoxelSoundAction action, Vector3 position, Sound previous=null){
		VoxelSoundProfile profile = VoxelLoader.GetSoundProfile(voxel);
		Sound sound;
		AudioClip clip;
		Voice voice;
		float range;

		if(profile == null)
			return null;

		sound = profile.Pick(action, previous != null ? previous : profile.GetLastPlayed(action));

		if(sound == null)
			return null;

		range = (float)sound.GetVolume();

		if((position - this.cl.audioListenerObject.transform.position).sqrMagnitude >= range*range)
			return null;
		if(!this.cl.audioManager.TryGetClip(sound.name, out clip))
			return null;

		voice = GetVoice();

		if(voice == null)
			return null;

		if(voice.range != sound.GetVolume()){
			voice.range = sound.GetVolume();
			voice.source.maxDistance = range;
			voice.source.SetCustomCurve(AudioSourceCurveType.CustomRolloff, GetFalloff(voice.range));
		}

		voice.startTime = Time.unscaledTime;
		voice.source.transform.position = position;
		voice.source.priority = action == VoxelSoundAction.WALK || action == VoxelSoundAction.WET_WALK ? STEP_PRIORITY : VOXEL_PRIORITY;
		voice.source.volume = Mathf.Clamp01(AudioTrackSFX3D.GetMaxVolume() * profile.GetVolume(action));
		voice.source.pitch = UnityEngine.Random.Range(this.settings.minPitch, this.settings.maxPitch);
		voice.source.clip = clip;
		voice.source.Play();
		profile.SetLastPlayed(action, sound);

		return sound;
	}

	public void Dispose(){
		foreach(Voice voice in this.voices){
			if(voice.source != null)
				Object.Destroy(voice.source.gameObject);
		}

		this.voices.Clear();
	}

	// A source that isn't playing, a new one if the pool isn't full, or the one that started playing first
	private Voice GetVoice(){
		Voice oldest = null;

		for(int i=0; i < this.voices.Count; i++){
			// Destroyed with the scene
			if(this.voices[i].source == null)
				return null;
			if(!this.voices[i].source.isPlaying)
				return this.voices[i];
			if(oldest == null || this.voices[i].startTime < oldest.startTime)
				oldest = this.voices[i];
		}

		if(this.voices.Count < this.settings.maxVoices)
			return CreateVoice();

		return oldest;
	}

	private Voice CreateVoice(){
		Voice voice = new Voice();
		GameObject go = Object.Instantiate(this.cl.sfx.prefab, this.cl.sfx.prefabCategory.transform);

		go.name = "SFX_Voxel";
		voice.source = go.GetComponent<AudioSource>();
		voice.source.playOnAwake = false;
		voice.source.loop = false;
		AudioTrackSFX3D.SetupAudioSource(voice.source);
		// Sources jump between positions, which would sound as movement
		voice.source.dopplerLevel = 0f;
		this.voices.Add(voice);

		return voice;
	}

	// Same falloff as AudioTrackSFX3D
	private AnimationCurve GetFalloff(AudioVolume range){
		AnimationCurve curve;

		if(!this.falloffs.TryGetValue(range, out curve)){
			curve = AnimationCurve.EaseInOut(0f, 1f, (float)range, 0f);
			this.falloffs.Add(range, curve);
		}

		return curve;
	}
}
