using System.Collections.Generic;
using UnityEngine;

/*
Client only. Plays the swings and hits of attacks, and weapons being drawn and put away (Resources/Audio/COMBAT_SOUNDS.json, see Game Details/Combat_Sounds.md)
	Swings come from the animations every client plays: AN_SwingSoundBehaviour (players) and MobVisual (MOBs). Nothing is sent for them
	Hits come from the Server (ATTACKHIT), since only it knows what an attack hit
	Impacts are projectiles stopping on something, even when it takes no damage. They come from the Server's PROJEND (ProjectileVisuals)
	Players being hurt or dying come from the Server too (PLAYERHURT). MOBs being hurt are played by MobSoundPlayer
	Weapons breaking come from the Server as well (WEAPONBREAK)
	Unsheathes and sheathes come from the animations too: AN_SheatheSoundBehaviour
	Attacks and styles that COMBAT_SOUNDS doesn't list are silent
*/
public class CombatSoundPlayer{
	private CombatSoundSettings settings;
	private SoundPool pool;
	// Indexed by attack code (AttackLoader). Null: silent
	private CombatSound[] sounds;
	// Time.time of the last swing of each player
	private Dictionary<ulong, float> lastSwings = new Dictionary<ulong, float>();
	// Indexed by style name
	private Dictionary<string, SheatheSound> styles = new Dictionary<string, SheatheSound>();
	// Time.time of the last unsheathe or sheathe of each player, for the main weapon and the off-hand item
	private Dictionary<ulong, float> lastSheathes = new Dictionary<ulong, float>();
	private Dictionary<ulong, float> lastOffHandSheathes = new Dictionary<ulong, float>();

	// The last ones heard, so they aren't repeated
	private Sound lastPlayerHurt;
	private Sound lastPlayerDeath;
	private Sound lastDodge;
	private Sound lastWeaponBreak;

	// Priorities of AudioSource (0 to 256, 128 for all other sounds): the highest numbers are dropped first when too many sounds play
	private static readonly int SWING_PRIORITY = 135;
	private static readonly int SHEATHE_PRIORITY = 135;
	private static readonly int HIT_PRIORITY = 120;
	// The third-person animator can play an attack or (un)sheathe clip in two layers at once, which runs its events twice. Repeats sooner than this are dropped
	private static readonly float MIN_REPEAT_SECONDS = 0.1f;


	public CombatSoundPlayer(ChunkLoader cl){
		AttackDefinition attack;

		this.settings = AudioLoader.GetCombatSoundSettings();
		this.pool = new SoundPool(cl, "SFX_Combat", this.settings.maxVoices);
		this.sounds = new CombatSound[AttackLoader.GetCount()];

		foreach(CombatSound sound in this.settings.attacks){
			if(!AttackLoader.TryGet(sound.attack, out attack)){
				Debug.LogError($"[CombatSoundPlayer] COMBAT_SOUNDS names the attack {sound.attack}, which isn't in ATTACK_LIST.txt. It was ignored");
				continue;
			}

			if(this.sounds[attack.code] != null)
				Debug.LogError($"[CombatSoundPlayer] COMBAT_SOUNDS lists the attack {sound.attack} twice. The last one is used");

			this.sounds[attack.code] = sound;
			Preload(cl, sound.swings);
			Preload(cl, sound.hits);
			Preload(cl, sound.impacts);
		}

		Preload(cl, this.settings.playerHurts);
		Preload(cl, this.settings.playerDeaths);
		Preload(cl, this.settings.dodges);
		Preload(cl, this.settings.weaponBreaks);

		foreach(SheatheSound sound in this.settings.styles){
			if(this.styles.ContainsKey(sound.style))
				Debug.LogError($"[CombatSoundPlayer] COMBAT_SOUNDS lists the style {sound.style} twice. The last one is used");

			this.styles[sound.style] = sound;
			Preload(cl, sound.unsheathe);
			Preload(cl, sound.sheathe);
		}
	}

	// A player swings, in a Unity position. directional: false for the local player, whose own swing has no direction
	public void PlayPlayerSwing(ulong player, int attack, Vector3 position, bool directional){
		if(!IsRepeat(this.lastSwings, player))
			PlaySwing(attack, position, directional);
	}

	/*
	A player draws (sheathe=false) or puts away the weapon of a style, in a Unity position
		offHand: the item is carried in the off-hand. It's quieter, and heard together with the main weapon
		directional: false for the local player
	*/
	public void PlaySheathe(ulong player, string style, bool sheathe, bool offHand, Vector3 position, bool directional){
		SheatheSound entry;
		Sound sound;

		if(!this.styles.TryGetValue(style, out entry) || IsRepeat(offHand ? this.lastOffHandSheathes : this.lastSheathes, player))
			return;

		sound = sheathe ? entry.sheathe : entry.unsheathe;

		if(sound != null)
			this.pool.Play(sound, position, offHand ? entry.volume * this.settings.offHandVolume : entry.volume, GetPitch(), SHEATHE_PRIORITY, directional);
	}

	// Something swings, in a Unity position
	public void PlaySwing(int attack, Vector3 position, bool directional=true){
		CombatSound entry = GetEntry(attack);
		Sound sound;

		if(entry == null)
			return;

		sound = SoundPicker.Pick(entry.swings, entry.lastSwing);

		if(sound != null && this.pool.Play(sound, position, entry.swingVolume, GetPitch(), SWING_PRIORITY, directional))
			entry.lastSwing = sound;
	}

	// An attack hit a creature or a voxel, in a Unity position
	public void PlayHit(int attack, bool isVoxel, Vector3 position){
		CombatSound entry = GetEntry(attack);
		Sound sound;

		if(entry == null)
			return;

		sound = SoundPicker.Pick(entry.hits, entry.lastHit);

		if(sound != null && this.pool.Play(sound, position, isVoxel ? entry.voxelHitVolume : entry.hitVolume, GetPitch(), HIT_PRIORITY))
			entry.lastHit = sound;
	}

	// The projectile of an attack stopped on a creature or a voxel, in a Unity position
	public void PlayImpact(int attack, Vector3 position){
		CombatSound entry = GetEntry(attack);
		Sound sound;

		if(entry == null)
			return;

		sound = SoundPicker.Pick(entry.impacts, entry.lastImpact);

		if(sound != null && this.pool.Play(sound, position, entry.impactVolume, GetPitch(), HIT_PRIORITY))
			entry.lastImpact = sound;
	}

	// A player lost health, in a Unity position. died: it was the last of it, which has its own sounds (without them, a hurt sound is heard)
	// directional: false for the local player
	public void PlayPlayerHurt(Vector3 position, bool died, bool directional){
		Sound sound;

		if(died && this.settings.playerDeaths.Length > 0){
			sound = SoundPicker.Pick(this.settings.playerDeaths, this.lastPlayerDeath);

			if(sound != null && this.pool.Play(sound, position, this.settings.playerDeathVolume, GetPitch(), HIT_PRIORITY, directional))
				this.lastPlayerDeath = sound;
			return;
		}

		sound = SoundPicker.Pick(this.settings.playerHurts, this.lastPlayerHurt);

		if(sound != null && this.pool.Play(sound, position, this.settings.playerHurtVolume, GetPitch(), HIT_PRIORITY, directional))
			this.lastPlayerHurt = sound;
	}

	// An entity dodged an attack, in a Unity position. directional: false for the local player. Nothing calls it yet: combat has no dodging
	public void PlayDodge(Vector3 position, bool directional){
		Sound sound = SoundPicker.Pick(this.settings.dodges, this.lastDodge);

		if(sound != null && this.pool.Play(sound, position, this.settings.dodgeVolume, GetPitch(), HIT_PRIORITY, directional))
			this.lastDodge = sound;
	}

	// The weapon of a player broke, in a Unity position. directional: false for the local player
	public void PlayWeaponBreak(Vector3 position, bool directional){
		Sound sound = SoundPicker.Pick(this.settings.weaponBreaks, this.lastWeaponBreak);

		if(sound != null && this.pool.Play(sound, position, this.settings.weaponBreakVolume, GetPitch(), HIT_PRIORITY, directional))
			this.lastWeaponBreak = sound;
	}

	public void Dispose(){
		this.pool.Dispose();
	}

	// True when the player's last event of this kind was just now. Otherwise, this one becomes the last
	private bool IsRepeat(Dictionary<ulong, float> lastTimes, ulong player){
		float last;

		if(lastTimes.TryGetValue(player, out last) && Time.time - last < MIN_REPEAT_SECONDS)
			return true;

		lastTimes[player] = Time.time;
		return false;
	}

	private CombatSound GetEntry(int attack){
		return attack >= 0 && attack < this.sounds.Length ? this.sounds[attack] : null;
	}

	private float GetPitch(){
		return Random.Range(this.settings.minPitch, this.settings.maxPitch);
	}

	private void Preload(ChunkLoader cl, Sound[] list){
		foreach(Sound sound in list)
			Preload(cl, sound);
	}

	private void Preload(ChunkLoader cl, Sound sound){
		if(sound != null)
			cl.audioManager.PreloadSFX(sound.name);
	}
}
