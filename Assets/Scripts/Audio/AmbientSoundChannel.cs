using UnityEngine;

/*
One ambient loop (see AmbientSoundHandler). It eases its level toward a target, and keeps playing while it can be heard
	It has two AudioSources: near the end of the clip, the other one starts it again and both are crossfaded, so clips recorded with fades loop without a hole
	AMBIENCE_CLIP sounds are 2D. AMBIENCE_3D ones play from a direction, at a fixed distance of the listener, so distance never changes their volume
*/
public class AmbientSoundChannel{
	// Cutoff of a sound that isn't muffled
	public static readonly float OPEN_CUTOFF = 22000f;

	// Same volume as the other 3D SFX with volume 1 (see AudioTrackSFX3D)
	private static readonly float HARD_VOLUME_LIMIT = 0.2f;
	private static readonly float SOURCE_DISTANCE = 10f;
	// Distance up to which 3D sources are at full volume. Well past SOURCE_DISTANCE
	private static readonly float FULL_VOLUME_DISTANCE = 100f;
	// Ambient sounds are few and long, so they're among the last ones dropped when too many sounds play (0 to 256, others use 128 or more)
	private static readonly int PRIORITY = 32;
	// Most of the clip that can be spent in the crossfade
	private static readonly float MAX_OVERLAP_SHARE = 0.25f;
	// Time constant of the changes of direction and spread, so a sound turns around the listener instead of jumping
	private static readonly float TURN_SECONDS = 0.5f;

	private AudioManager audioManager;
	private AmbientSoundEntry entry;
	private bool is3D;
	private AudioSource[] sources = new AudioSource[2];
	private AudioLowPassFilter[] filters = new AudioLowPassFilter[2];
	private AudioClip clip;
	private int current = 0;
	private bool isPlaying = false;
	// The current source started at a random time of the clip, so it has no crossfade at its start
	private bool isFirstPass = false;

	// Eased toward target, from 0 to 1
	private float level = 0f;
	// Eased toward direction and spread
	private Vector3 easedDirection = Vector3.forward;
	private float easedSpread = 0f;

	// Set by the handler. target: how much it should be heard, eased by the fades. gain: multiplies the volume at once
	public float target = 0f;
	public float gain = 1f;
	public float cutoff = OPEN_CUTOFF;
	public float pitch = 1f;
	// Only used by AMBIENCE_3D sounds. direction is normalized, spread is the width in degrees (0 to 180)
	public Vector3 direction = Vector3.forward;
	public float spread = 0f;


	public AmbientSoundChannel(AudioManager audioManager, AmbientSoundEntry entry, Transform root, float spread=0f){
		this.audioManager = audioManager;
		this.entry = entry;
		this.spread = spread;

		if(!entry.HasSound())
			return;

		this.is3D = AudioLoader.GetSound(entry.sound).GetUsecaseType() == AudioUsecase.AMBIENCE_3D;
		audioManager.PreloadSFX(entry.sound, compressed:true);

		for(int i=0; i < this.sources.Length; i++)
			CreateSource(i, root);
	}

	public float GetLevel(){return this.level;}

	public void Update(float deltaTime, Vector3 listener){
		float seconds = this.target > this.level ? this.entry.fadeInSeconds : this.entry.fadeOutSeconds;

		// Sounds that aren't loaded yet, or don't exist, still have a level
		this.level = Mathf.MoveTowards(this.level, Mathf.Clamp01(this.target), deltaTime / seconds);

		if(!this.entry.HasSound() || (this.clip == null && !this.audioManager.TryGetClip(this.entry.sound, out this.clip)))
			return;

		if(this.level <= 0f){
			Stop();
			return;
		}

		if(!this.isPlaying){
			StartFirstPass();
			this.easedDirection = this.direction;
			this.easedSpread = this.spread;
		}

		EaseDirection(deltaTime);
		UpdateSources(listener);
	}

	private void CreateSource(int i, Transform root){
		GameObject go = new GameObject($"Ambience_{this.entry.sound}_{i}");
		AudioSource source = go.AddComponent<AudioSource>();

		go.transform.parent = root;
		source.playOnAwake = false;
		source.loop = false;
		source.volume = 0f;
		source.priority = PRIORITY;
		source.dopplerLevel = 0f;
		source.spatialBlend = this.is3D ? 1f : 0f;
		source.bypassReverbZones = !this.is3D;
		source.rolloffMode = AudioRolloffMode.Linear;
		source.minDistance = FULL_VOLUME_DISTANCE;
		source.maxDistance = FULL_VOLUME_DISTANCE * 2f;

		this.sources[i] = source;
		this.filters[i] = go.AddComponent<AudioLowPassFilter>();
		this.filters[i].enabled = false;
	}

	// Starts at a random time of the clip, so it doesn't sound the same every time it's heard
	private void StartFirstPass(){
		AudioSource source = this.sources[this.current];

		source.clip = this.clip;
		source.time = Random.Range(0f, Mathf.Max(0f, this.clip.length - GetOverlap() * 2f));
		source.Play();
		this.isFirstPass = true;
		this.isPlaying = true;
	}

	private void Stop(){
		if(!this.isPlaying)
			return;

		for(int i=0; i < this.sources.Length; i++)
			this.sources[i].Stop();

		this.isPlaying = false;
	}

	private void EaseDirection(float deltaTime){
		float step = 1f - Mathf.Exp(-deltaTime / TURN_SECONDS);

		this.easedDirection = Vector3.Slerp(this.easedDirection, this.direction, step);
		this.easedSpread = Mathf.Lerp(this.easedSpread, this.spread, step);
	}

	private void UpdateSources(Vector3 listener){
		AudioSource source = this.sources[this.current];
		float overlap = GetOverlap();
		float volume = HARD_VOLUME_LIMIT * (Configurations.ambienceVolume / 100f) * this.entry.volume * this.level * this.gain;
		float fadeIn = 1f;
		float fadeOut = 0f;

		// It ended or is about to: the other source takes over
		if(!source.isPlaying || source.time >= this.clip.length - overlap){
			this.current = 1 - this.current;
			source = this.sources[this.current];
			source.clip = this.clip;
			source.time = 0f;
			source.Play();
			this.isFirstPass = false;
		}

		// Equal power crossfade
		if(!this.isFirstPass && source.time < overlap){
			fadeIn = Mathf.Sin(source.time / overlap * Mathf.PI * 0.5f);
			fadeOut = Mathf.Cos(source.time / overlap * Mathf.PI * 0.5f);
		}

		Apply(this.current, volume * fadeIn, listener);
		Apply(1 - this.current, volume * fadeOut, listener);
	}

	private void Apply(int i, float volume, Vector3 listener){
		bool isMuffled = this.cutoff < OPEN_CUTOFF;

		this.sources[i].volume = Mathf.Clamp01(volume);
		this.sources[i].pitch = this.pitch;

		if(this.is3D){
			this.sources[i].transform.position = listener + this.easedDirection * SOURCE_DISTANCE;
			this.sources[i].spread = this.easedSpread;
		}

		if(this.filters[i].enabled != isMuffled)
			this.filters[i].enabled = isMuffled;
		if(isMuffled)
			this.filters[i].cutoffFrequency = this.cutoff;
	}

	private float GetOverlap(){
		return Mathf.Min(this.entry.loopOverlapSeconds, this.clip.length * MAX_OVERLAP_SHARE);
	}
}
