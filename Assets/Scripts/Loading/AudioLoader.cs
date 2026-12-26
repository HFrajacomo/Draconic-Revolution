using System;
using System.Collections.Generic;
using UnityEngine;
using Unity.Collections;

public class AudioLoader : BaseLoader {
	private static readonly string SOUNDS_RESPATH = "Audio/SOUNDS_LIST";
	private static readonly string VOICES_RESPATH = "Audio/VOICES_LIST";
	private static readonly string DYN_GROUP_RESPATH = "Audio/DYNAMIC_GROUPS_LIST";
	private static readonly string BIOME_RESPATH = "Audio/BIOME_MUSIC_LIST";
	private static readonly string REVERB_RESPATH = "Audio/DYNAMIC_REVERB";
	private static readonly string VOXEL_PROFILES_RESPATH = "Audio/VOXEL_SOUND_PROFILES";
	private static readonly string AMBIENT_RESPATH = "Audio/AMBIENT_SOUNDS";
	private static readonly string COMBAT_RESPATH = "Audio/COMBAT_SOUNDS";
	private static readonly string ITEM_RESPATH = "Audio/ITEM_SOUNDS";
	private static readonly string UI_RESPATH = "Audio/UI_SOUNDS";

	private static bool isClient;

	// Sound Information
	private static Dictionary<string, Sound> sounds = new Dictionary<string, Sound>();
	private static Dictionary<string, Voice> voices = new Dictionary<string, Voice>();
	private static Dictionary<string, DynamicMusic> dynamicMusic = new Dictionary<string, DynamicMusic>();
	private static Dictionary<string, string> biomeMusic = new Dictionary<string, string>();
	private static DynamicReverbSettings reverbSettings;
	private static AmbientSoundSettings ambientSoundSettings = new AmbientSoundSettings();
	private static CombatSoundSettings combatSoundSettings = new CombatSoundSettings();
	private static ItemSoundSettings itemSoundSettings = new ItemSoundSettings();
	private static UISoundSettings uiSoundSettings = new UISoundSettings();
	private static VoxelSoundSettings voxelSoundSettings = new VoxelSoundSettings();
	private static Dictionary<string, VoxelSoundProfile> voxelSoundProfiles = new Dictionary<string, VoxelSoundProfile>();


	public AudioLoader(bool client){
		isClient = client;
	}

	public override bool Load(){
		if(!isClient)
			return true;

		ParseSoundList();
		ParseVoiceList();
		ParseDynamicGroupsList();
		ParseBiomeMusic();
		ParseReverbSettings();
		// Profiles name sounds of the SOUNDS_LIST
		ParseVoxelSoundProfiles();
		ParseAmbientSounds();
		ParseCombatSounds();
		ParseItemSounds();
		ParseUISounds();

		return true;
	}

	public static DynamicReverbSettings GetReverbSettings(){return reverbSettings;}

	public static AmbientSoundSettings GetAmbientSoundSettings(){return ambientSoundSettings;}

	public static CombatSoundSettings GetCombatSoundSettings(){return combatSoundSettings;}

	public static ItemSoundSettings GetItemSoundSettings(){return itemSoundSettings;}

	public static UISoundSettings GetUISoundSettings(){return uiSoundSettings;}

	public static VoxelSoundSettings GetVoxelSoundSettings(){return voxelSoundSettings;}
	public static ICollection<VoxelSoundProfile> GetVoxelSoundProfiles(){return voxelSoundProfiles.Values;}

	// Returns null if there's no profile with that name
	public static VoxelSoundProfile GetVoxelSoundProfile(string name){
		VoxelSoundProfile profile;

		voxelSoundProfiles.TryGetValue(name, out profile);
		return profile;
	}

	public static Sound GetSound(string codename){return sounds[codename];}
	public static Voice GetVoice(string codename){return voices[codename];}
	public static DynamicMusic GetMusicGroup(string name){return dynamicMusic[name];}
	public static bool IsSound(string name){return sounds.ContainsKey(name);}
	public static bool IsDynamicMusic(string name){return dynamicMusic.ContainsKey(name);}
	public static bool IsVoice(string name){return voices.ContainsKey(name);}
	public static bool MusicGroupContainsSound(string group, string sound){return GetMusicGroup(group).ContainsSound(sound);}

	public static string GetBiomeMusic(string biome){
		if(!biomeMusic.ContainsKey(biome))
			return "";
		return biomeMusic[biome];
	}

	public static bool IsLoop(string codename){
		if(sounds[codename].GetUsecaseType() == AudioUsecase.SFX_3D_LOOP)
			return true;
		return false;
	}

	private static void ParseSoundList(){
		TextAsset soundJson = Resources.Load<TextAsset>(SOUNDS_RESPATH);

		if(soundJson == null){
			Debug.Log("Couldn't Locate the SOUNDS_LIST while loading the ItemLoader");
			Application.Quit();
		}

		Wrapper<Sound> wrapper = JsonUtility.FromJson<Wrapper<Sound>>(JsonFormatter.RemoveComments(soundJson.text));

		for(int i=0; i < wrapper.data.Length; i++){
			AudioLoader.sounds.Add(wrapper.data[i].name, wrapper.data[i]);
			AudioLoader.sounds[wrapper.data[i].name].PostDeserializationSetup();
		}
	}

	private static void ParseVoiceList(){
		TextAsset voicesJson = Resources.Load<TextAsset>(VOICES_RESPATH);

		if(voicesJson == null){
			Debug.Log("Couldn't Locate the VOICES_LIST while loading the ItemLoader");
			Application.Quit();
		}

		Wrapper<Voice> wrapper = JsonUtility.FromJson<Wrapper<Voice>>(JsonFormatter.RemoveComments(voicesJson.text));

		for(int i=0; i < wrapper.data.Length; i++){
			AudioLoader.voices.Add(wrapper.data[i].name, wrapper.data[i]);
			AudioLoader.voices[wrapper.data[i].name].PostDeserializationSetup();
		}
	}

	private static void ParseDynamicGroupsList(){
		TextAsset dynGroupJson = Resources.Load<TextAsset>(DYN_GROUP_RESPATH);

		if(dynGroupJson == null){
			Debug.Log("Couldn't Locate the DYNAMIC_GROUPS_LIST while loading the ItemLoader");
			Application.Quit();
		}

		Wrapper<DynamicMusic> wrapper = JsonUtility.FromJson<Wrapper<DynamicMusic>>(JsonFormatter.RemoveComments(dynGroupJson.text));

		for(int i=0; i < wrapper.data.Length; i++){
			AudioLoader.dynamicMusic.Add(wrapper.data[i].name, wrapper.data[i]);
			AudioLoader.dynamicMusic[wrapper.data[i].name].PostDeserializationSetup();
		}
	}

	private static void ParseBiomeMusic(){
		TextAsset biomeJson = Resources.Load<TextAsset>(BIOME_RESPATH);

		if(biomeJson == null){
			Debug.Log("Couldn't Locate the BIOME_MUSIC_LIST while loading the ItemLoader");
			Application.Quit();
		}

		Wrapper<ValuePair<string, string>> wrapper = JsonUtility.FromJson<Wrapper<ValuePair<string, string>>>(JsonFormatter.RemoveComments(biomeJson.text));

		for(int i=0; i < wrapper.data.Length; i++){
			AudioLoader.biomeMusic.Add(wrapper.data[i].key, wrapper.data[i].value);
		}
	}

	private static void ParseVoxelSoundProfiles(){
		TextAsset profilesJson = Resources.Load<TextAsset>(VOXEL_PROFILES_RESPATH);

		if(profilesJson == null){
			Debug.LogError("Couldn't Locate the VOXEL_SOUND_PROFILES while loading the AudioLoader");
			Application.Quit();
			return;
		}

		VoxelSoundProfileList list = JsonUtility.FromJson<VoxelSoundProfileList>(JsonFormatter.RemoveComments(profilesJson.text));

		AudioLoader.voxelSoundSettings = list.settings;
		AudioLoader.voxelSoundSettings.Validate();

		foreach(VoxelSoundProfile profile in list.profiles){
			if(string.IsNullOrEmpty(profile.name) || AudioLoader.voxelSoundProfiles.ContainsKey(profile.name)){
				Debug.LogError($"[AudioLoader] VOXEL_SOUND_PROFILES has a profile without a name or with a repeated one: \"{profile.name}\". It was ignored");
				continue;
			}

			profile.PostDeserializationSetup();
			AudioLoader.voxelSoundProfiles.Add(profile.name, profile);
		}
	}

	private static void ParseAmbientSounds(){
		TextAsset ambientJson = Resources.Load<TextAsset>(AMBIENT_RESPATH);

		if(ambientJson == null){
			Debug.LogError("Couldn't Locate the AMBIENT_SOUNDS while loading the AudioLoader");
			Application.Quit();
			return;
		}

		AudioLoader.ambientSoundSettings = JsonUtility.FromJson<AmbientSoundSettings>(JsonFormatter.RemoveComments(ambientJson.text));
		AudioLoader.ambientSoundSettings.Validate();
	}

	// The attacks are loaded later (AttackLoader), so the CombatSoundPlayer finds them by name
	private static void ParseCombatSounds(){
		TextAsset combatJson = Resources.Load<TextAsset>(COMBAT_RESPATH);

		if(combatJson == null){
			Debug.LogError("Couldn't Locate the COMBAT_SOUNDS while loading the AudioLoader");
			Application.Quit();
			return;
		}

		AudioLoader.combatSoundSettings = JsonUtility.FromJson<CombatSoundSettings>(JsonFormatter.RemoveComments(combatJson.text));
		AudioLoader.combatSoundSettings.PostDeserializationSetup();
	}

	private static void ParseItemSounds(){
		TextAsset itemJson = Resources.Load<TextAsset>(ITEM_RESPATH);

		if(itemJson == null){
			Debug.LogError("Couldn't Locate the ITEM_SOUNDS while loading the AudioLoader");
			Application.Quit();
			return;
		}

		AudioLoader.itemSoundSettings = JsonUtility.FromJson<ItemSoundSettings>(JsonFormatter.RemoveComments(itemJson.text));
		AudioLoader.itemSoundSettings.PostDeserializationSetup();
	}

	private static void ParseUISounds(){
		TextAsset uiJson = Resources.Load<TextAsset>(UI_RESPATH);

		if(uiJson == null){
			Debug.LogError("Couldn't Locate the UI_SOUNDS while loading the AudioLoader");
			Application.Quit();
			return;
		}

		AudioLoader.uiSoundSettings = JsonUtility.FromJson<UISoundSettings>(JsonFormatter.RemoveComments(uiJson.text));
		AudioLoader.uiSoundSettings.PostDeserializationSetup();
	}

	private static void ParseReverbSettings(){
		TextAsset reverbJson = Resources.Load<TextAsset>(REVERB_RESPATH);

		if(reverbJson == null){
			Debug.Log("Couldn't Locate the DYNAMIC_REVERB while loading the AudioLoader");
			Application.Quit();
			return;
		}

		AudioLoader.reverbSettings = JsonUtility.FromJson<DynamicReverbSettings>(JsonFormatter.RemoveComments(reverbJson.text));
		AudioLoader.reverbSettings.Validate();
	}
}