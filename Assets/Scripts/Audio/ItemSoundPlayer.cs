using System.Collections.Generic;
using UnityEngine;

/*
Client only. Plays the sound of dropped items being picked up (Resources/Audio/ITEM_SOUNDS.json, see Game Details/Item_Sounds.md)
	Pickups come from the Server (ITEMPICKUP): for clients, an item that was taken disappears like one that merged or got old
	It has its own SoundPool, so grabbing many items never replaces the sounds of a fight
*/
public class ItemSoundPlayer{
	private ItemSoundSettings settings;
	private SoundPool pool;
	// Time.time of the last pickup heard of each entity
	private Dictionary<EntityKey, float> lastPickups = new Dictionary<EntityKey, float>();
	// The last one heard, so it isn't repeated
	private Sound lastPickup;

	// Priority of AudioSource (0 to 256, 128 for all other sounds): the highest numbers are dropped first when too many sounds play
	private static readonly int PICKUP_PRIORITY = 140;


	public ItemSoundPlayer(ChunkLoader cl){
		this.settings = AudioLoader.GetItemSoundSettings();
		this.pool = new SoundPool(cl, "SFX_Item", this.settings.maxVoices);

		foreach(Sound sound in this.settings.pickups)
			cl.audioManager.PreloadSFX(sound.name);
	}

	/*
	An entity took a dropped item that was in a Unity position. The local player's own pickups have no direction
		Many items taken at once would add up to a burst, so those that come too soon after the last one of the same entity aren't heard
	*/
	public void PlayPickup(EntityType takerType, ulong takerCode, Vector3 position){
		EntityKey taker = new EntityKey(takerType, takerCode);
		bool isLocalPlayer = takerType == EntityType.PLAYER && takerCode == Configurations.accountID;
		float last;
		Sound sound;

		if(this.lastPickups.TryGetValue(taker, out last) && Time.time - last < this.settings.minRepeatSeconds)
			return;

		sound = SoundPicker.Pick(this.settings.pickups, this.lastPickup);

		if(sound == null || !this.pool.Play(sound, position, this.settings.pickupVolume, Random.Range(this.settings.minPitch, this.settings.maxPitch), PICKUP_PRIORITY, !isLocalPlayer))
			return;

		this.lastPickup = sound;
		this.lastPickups[taker] = Time.time;
	}

	public void Dispose(){
		this.pool.Dispose();
	}
}
