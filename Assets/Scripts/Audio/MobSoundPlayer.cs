using System.Collections.Generic;
using UnityEngine;

/*
Client only. Plays the sounds MOBs make themselves: idleSounds, hurtSounds and deathSounds of their model (see Game Details/Combat_Sounds.md)
	MobVisual decides when each MOB makes an idle sound. Hurt and death sounds come with MOBHEALTH, when it lowers their health. Nothing else is sent for them
	It has its own SoundPool, so a crowd of MOBs never replaces the swings and hits of a fight
*/
public class MobSoundPlayer{
	private SoundPool pool;
	// Sounds of each entity definition that has any
	private Dictionary<ushort, MobSounds> sounds = new Dictionary<ushort, MobSounds>();

	private class MobSounds{
		public Sound[] idles = new Sound[0];
		public float idleVolume;
		public Sound[] hurts;
		public float hurtVolume;
		public Sound[] deaths;
		public float deathVolume;
		// The last ones heard, so they aren't repeated
		public Sound lastHurt;
		public Sound lastDeath;
	}

	private static readonly int MAX_VOICES = 8;
	// Priorities of AudioSource (0 to 256, 128 for all other sounds): the highest numbers are dropped first when too many sounds play
	private static readonly int IDLE_PRIORITY = 160;
	private static readonly int HURT_PRIORITY = 125;
	private static readonly int DEATH_PRIORITY = 120;
	private static readonly float MIN_PITCH = 0.9f;
	private static readonly float MAX_PITCH = 1.1f;


	public MobSoundPlayer(ChunkLoader cl){
		ModelDescriptor model;
		MobSounds entry;
		string context;

		this.pool = new SoundPool(cl, "SFX_Mob", MAX_VOICES);

		for(int i=0; i < EntityLoader.Count(); i++){
			if(!EntityLoader.GetDefinition((ushort)i).hasModel)
				continue;

			model = EntityLoader.GetDefinition((ushort)i).model;

			if(model.idleSounds == null && model.hurtSounds.Length == 0 && model.deathSounds.Length == 0)
				continue;

			context = $"[MobSoundPlayer] {EntityLoader.GetDefinition((ushort)i).name}";
			entry = new MobSounds();

			if(model.idleSounds != null){
				entry.idles = SoundPicker.Find(model.idleSounds.sounds, context + " idleSounds");
				entry.idleVolume = SoundPicker.ClampVolume(model.idleSounds.volume, context + " idleSounds");
			}

			entry.hurts = SoundPicker.Find(model.hurtSounds, context + " hurtSounds");
			entry.hurtVolume = SoundPicker.ClampVolume(model.hurtVolume, context + " hurtVolume");
			entry.deaths = SoundPicker.Find(model.deathSounds, context + " deathSounds");
			entry.deathVolume = SoundPicker.ClampVolume(model.deathVolume, context + " deathVolume");
			this.sounds.Add((ushort)i, entry);
			Preload(cl, entry.idles);
			Preload(cl, entry.hurts);
			Preload(cl, entry.deaths);
		}
	}

	// Plays one of the idle sounds of an entity in a Unity position. Returns the one that should be passed as last the next time
	public Sound PlayIdle(ushort definition, Vector3 position, Sound last){
		MobSounds entry;
		Sound sound;

		if(!this.sounds.TryGetValue(definition, out entry))
			return last;

		sound = SoundPicker.Pick(entry.idles, last);

		if(sound == null || !this.pool.Play(sound, position, entry.idleVolume, GetPitch(), IDLE_PRIORITY))
			return last;

		return sound;
	}

	// An entity lost health, in a Unity position
	public void PlayHurt(ushort definition, Vector3 position){
		MobSounds entry;
		Sound sound;

		if(!this.sounds.TryGetValue(definition, out entry))
			return;

		sound = SoundPicker.Pick(entry.hurts, entry.lastHurt);

		if(sound != null && this.pool.Play(sound, position, entry.hurtVolume, GetPitch(), HURT_PRIORITY))
			entry.lastHurt = sound;
	}

	// An entity died, in a Unity position. Without death sounds, its killing blow is heard as any other that hurts it
	public void PlayDeath(ushort definition, Vector3 position){
		MobSounds entry;
		Sound sound;

		if(!this.sounds.TryGetValue(definition, out entry))
			return;

		if(entry.deaths.Length == 0){
			PlayHurt(definition, position);
			return;
		}

		sound = SoundPicker.Pick(entry.deaths, entry.lastDeath);

		if(sound != null && this.pool.Play(sound, position, entry.deathVolume, GetPitch(), DEATH_PRIORITY))
			entry.lastDeath = sound;
	}

	public void Dispose(){
		this.pool.Dispose();
	}

	private float GetPitch(){
		return Random.Range(MIN_PITCH, MAX_PITCH);
	}

	private void Preload(ChunkLoader cl, Sound[] list){
		foreach(Sound sound in list)
			cl.audioManager.PreloadSFX(sound.name);
	}
}
