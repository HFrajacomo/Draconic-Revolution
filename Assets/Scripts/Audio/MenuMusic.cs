using UnityEngine;

/*
Client only. Plays the theme of the Menu scene in loop (menuMusic of Resources/Audio/UI_SOUNDS.json, see Game Details/UI_Sounds.md)
	MenuManager starts it when the Menu scene opens and stops it when the scene closes. It lives in the AudioManager's object,
	which is kept between scenes, so the fade out goes on while the next scene loads
	It doesn't use the AudioTrackMusic2D, so it never gets in the way of the biomes' music
*/
public class MenuMusic : MonoBehaviour{
	private static MenuMusic self;

	private AudioSource source;
	private bool isMenuOpen = false;
	// How much of the song is heard, from 0 to 1
	private float fade = 0f;

	// The loudest the source gets, like the other 2D tracks
	private static readonly float HARD_VOLUME_LIMIT = 0.2f;
	// Longest step of the fade, in seconds. A frame that takes long, like the ones that load a scene, would cut the song instead of fading it
	private static readonly float MAX_FADE_STEP = 0.05f;


	// Starts the song from its beginning or, if it was still fading out, brings it back from where it is
	public static void Play(){
		string sound = AudioLoader.GetUISoundSettings().menuMusic;
		AudioManager audioManager = AudioManager.Get();

		if(sound == "" || audioManager == null)
			return;

		if(self == null)
			self = audioManager.gameObject.AddComponent<MenuMusic>();

		audioManager.PreloadSFX(sound, compressed:true);
		self.isMenuOpen = true;
		self.enabled = true;
	}

	// Fades the song out
	public static void Stop(){
		if(self != null)
			self.isMenuOpen = false;
	}

	void Awake(){
		this.source = this.gameObject.AddComponent<AudioSource>();
		this.source.playOnAwake = false;
		this.source.loop = true;
		this.source.spatialBlend = 0f;
		this.source.spread = 180f;
		this.source.bypassReverbZones = true;
		this.source.volume = 0f;
	}

	// Only runs while the song is heard or about to be
	void Update(){
		if(!this.source.isPlaying && !StartSong())
			return;

		UpdateFade();

		if(this.fade <= 0f && !this.isMenuOpen){
			this.source.Stop();
			this.enabled = false;
			return;
		}

		UpdateVolume();
	}

	// Returns false if the song didn't start: its clip is still loading, or the menu closed before it loaded
	private bool StartSong(){
		AudioClip clip;

		if(!this.isMenuOpen){
			this.enabled = false;
			return false;
		}

		if(!AudioManager.Get().TryGetClip(AudioLoader.GetUISoundSettings().menuMusic, out clip))
			return false;

		// The beginning of the song is heard in full
		this.fade = 1f;
		UpdateVolume();
		this.source.clip = clip;
		this.source.Play();
		return true;
	}

	private void UpdateFade(){
		float fadeTime = AudioLoader.GetUISoundSettings().menuMusicFadeTime;
		float target = this.isMenuOpen ? 1f : 0f;

		if(fadeTime <= 0f)
			this.fade = target;
		else
			this.fade = Mathf.MoveTowards(this.fade, target, Mathf.Min(Time.unscaledDeltaTime, MAX_FADE_STEP) / fadeTime);
	}

	// Every frame, so the song follows the slider of Options while it's dragged
	private void UpdateVolume(){
		this.source.volume = HARD_VOLUME_LIMIT * (Configurations.music2DVolume/100f) * AudioLoader.GetUISoundSettings().menuMusicVolume * this.fade;
	}
}
