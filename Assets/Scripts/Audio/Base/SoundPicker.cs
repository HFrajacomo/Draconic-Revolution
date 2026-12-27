using System;
using System.Collections.Generic;
using UnityEngine;

// Lists of interchangeable sounds: finds them by name and picks one at random (VoxelSoundProfile, CombatSound)
public static class SoundPicker{
	// 3D SFX play at up to 0.2 volume (AudioTrackSFX3D), so an AudioSource can't get louder than 5 times that
	public static readonly float MAX_VOLUME = 5f;


	// The SFX_3D sounds with those names. Unknown ones log an error and are left out. Must run after the SOUNDS_LIST is loaded
	public static Sound[] Find(string[] names, string context){
		List<Sound> found = new List<Sound>();

		if(names == null)
			return new Sound[0];

		foreach(string sound in names){
			if(!AudioLoader.IsSound(sound) || AudioLoader.GetSound(sound).GetUsecaseType() != AudioUsecase.SFX_3D){
				Debug.LogError($"{context}: \"{sound}\" isn't an SFX_3D sound of the SOUNDS_LIST. It was ignored");
				continue;
			}

			found.Add(AudioLoader.GetSound(sound));
		}

		return found.ToArray();
	}

	// Picks a sound at random, never the previous one if there are others. Null if there are none
	public static Sound Pick(Sound[] options, Sound previous){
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

	public static float ClampVolume(float volume, string context){
		if(volume < 0f || volume > MAX_VOLUME)
			Debug.LogWarning($"{context}: the volume {volume} is outside of 0 to {MAX_VOLUME}, so it was clamped");

		return Mathf.Clamp(volume, 0f, MAX_VOLUME);
	}
}
