using System.Collections.Generic;
using UnityEngine;

/*
Client only. A fixed pool of AudioSources that plays short 3D SFX anywhere (VoxelSoundPlayer, CombatSoundPlayer)
	Sources are created as they're first needed, so playing a sound never creates a GameObject after that. When all of them are playing,
	the one that started first is replaced
	They don't belong to a voxel nor an entity, so many can play in the same place
	The sources are children of a root of the scene, so FloatingOrigin moves them with the world
*/
public class SoundPool{
	private ChunkLoader cl;
	private string sourceName;
	private int maxVoices;
	private List<Voice> voices = new List<Voice>();
	// Volume falloff of each hearing distance
	private Dictionary<AudioVolume, AnimationCurve> falloffs = new Dictionary<AudioVolume, AnimationCurve>();

	private class Voice{
		public AudioSource source;
		public AudioVolume range = AudioVolume.NONE;
		public float startTime;
	}


	// sourceName: name of the GameObjects of the sources, to tell pools apart in the Hierarchy
	public SoundPool(ChunkLoader cl, string sourceName, int maxVoices){
		this.cl = cl;
		this.sourceName = sourceName;
		this.maxVoices = maxVoices;
	}

	/*
	Plays a sound in a Unity position. False if it wasn't played: too far to be heard, or its clip isn't loaded
		volume: 1 is the volume of any other 3D SFX. priority: that of AudioSource
		directional: false plays it at full volume with no direction, ignoring the position (sounds of the local player itself)
	*/
	public bool Play(Sound sound, Vector3 position, float volume, float pitch, int priority, bool directional=true){
		AudioClip clip;
		Voice voice;
		float range = (float)sound.GetVolume();

		if(directional && (position - this.cl.audioListenerObject.transform.position).sqrMagnitude >= range*range)
			return false;
		if(!this.cl.audioManager.TryGetClip(sound.name, out clip))
			return false;

		voice = GetVoice();

		if(voice == null)
			return false;

		if(voice.range != sound.GetVolume()){
			voice.range = sound.GetVolume();
			voice.source.maxDistance = range;
			voice.source.SetCustomCurve(AudioSourceCurveType.CustomRolloff, GetFalloff(voice.range));
		}

		voice.startTime = Time.unscaledTime;
		voice.source.transform.position = position;
		voice.source.spatialBlend = directional ? 1f : 0f;
		voice.source.priority = priority;
		voice.source.volume = Mathf.Clamp01(AudioTrackSFX3D.GetMaxVolume() * volume);
		voice.source.pitch = pitch;
		voice.source.clip = clip;
		voice.source.Play();

		return true;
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

		if(this.voices.Count < this.maxVoices)
			return CreateVoice();

		return oldest;
	}

	private Voice CreateVoice(){
		Voice voice = new Voice();
		GameObject go = Object.Instantiate(this.cl.sfx.prefab, this.cl.sfx.prefabCategory.transform);

		go.name = this.sourceName;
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
