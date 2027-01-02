using System;
using UnityEngine;

/*
Client only. Plays the sounds of voxels being walked on, hit, broken and placed, from the sound profile of the voxel (VoxelSoundProfile)
	They play in a pool of AudioSources (SoundPool), so many can play in the same voxel, together with its block SFX (like the fire of a torch)
*/
public class VoxelSoundPlayer{
	private VoxelSoundSettings settings;
	private SoundPool pool;

	// Priorities of AudioSource (0 to 256, 128 for all other sounds): the highest numbers are dropped first when too many sounds play
	private static readonly int STEP_PRIORITY = 200;
	private static readonly int VOXEL_PRIORITY = 140;
	// Voxels that break together (SerialMining) would add up to a very loud sound
	private static readonly int MAX_BREAKS_PER_FRAME = 4;

	private int breakFrame = -1;
	private int breaks = 0;


	public VoxelSoundPlayer(ChunkLoader cl){
		this.settings = AudioLoader.GetVoxelSoundSettings();
		this.pool = new SoundPool(cl, "SFX_Voxel", this.settings.maxVoices);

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
		directional: false for the local player's own steps (see SoundPool)
		Returns the sound that was played, or null if none was
	*/
	public Sound Play(ushort voxel, VoxelSoundAction action, Vector3 position, Sound previous=null, bool directional=true){
		VoxelSoundProfile profile = VoxelLoader.GetSoundProfile(voxel);
		Sound sound;
		float pitch;
		int priority;

		if(profile == null || (action == VoxelSoundAction.BREAK && !CountBreak()))
			return null;

		sound = profile.Pick(action, previous != null ? previous : profile.GetLastPlayed(action));

		if(sound == null)
			return null;

		pitch = UnityEngine.Random.Range(this.settings.minPitch, this.settings.maxPitch);
		priority = action == VoxelSoundAction.WALK || action == VoxelSoundAction.WET_WALK ? STEP_PRIORITY : VOXEL_PRIORITY;

		if(!this.pool.Play(sound, position, profile.GetVolume(action), pitch, priority, directional))
			return null;

		profile.SetLastPlayed(action, sound);

		return sound;
	}

	// Returns false if enough voxels already broke in this frame
	private bool CountBreak(){
		if(this.breakFrame != Time.frameCount){
			this.breakFrame = Time.frameCount;
			this.breaks = 0;
		}

		this.breaks++;
		return this.breaks <= MAX_BREAKS_PER_FRAME;
	}

	public void Dispose(){
		this.pool.Dispose();
	}
}
