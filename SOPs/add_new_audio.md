
# [SOP] Adding New Audio

## Overview

In order to add new audio to Draconic Revolution, follow the steps

1. Create or find .ogg files to be used in-game
2. Figure out their usecase
3. Put the files in the appropriate folder
4. Register the new sound(s) in AudioLibrary

Now, let's cover each step independently.


## Creating files

Getting new files into the project isn't a mindless effort. In order to maintain quality and functionality, a few steps must be followed and a few rules must be kept in mind.

### Rules
1. Files must be .ogg. To convert .flac files, put them in the StreamingAssets folder and run `python DevScripts/Audio/flac_to_ogg.py` (needs ffmpeg)
2. The sound/music must be reviewed and approved by the Audio Director person
3. Music must be unique or properly licensed
4. Sounds must be unique, properly licensed or an altered enough version of another sound
5. Voices must have a transcript file to match its audio content
6. 3D sounds (`SFX_3D`) must be **mono**. Panning mixes the channels of a stereo file into each ear. If one channel is inverted, which many free recordings have, they cancel out in the ear closest to the source and the sound is heard on the opposite side. To convert one, keep a single channel instead of mixing both, which would cancel them too: `ffmpeg -i in.ogg -af "pan=mono|c0=c0" -c:a libvorbis -q:a 10 out.ogg`


## Assign sound usecase

Usecase is defined as the spatial and sound type of an Audio. Every new Sound must fit in one of the Usecases already defined in **AudioUsecase.cs**. The current AudioUsecases are:

|Usecase|Usage|
|--|--|
|MUSIC_CLIP|Also known as 2DMusic. Audios with this usecase are meant to be music that isn't affected by spatialization techniques|
|MUSIC_3D| Also known as 3DMusic. Audios with this usecase are meant to be assigned to AudioSources located around the world and will be affected by spatialization|
|SFX_CLIP| Audios that are not affect by spatialization and are triggered in a one-shot fashion|
|SFX_3D| Audios that are assigned to AudioSources around the world and are triggered in one-shot fashion|
|SFX_3D_LOOP| Audios that are assigned to AudioSources around the world and are looped|
|VOICE_CLIP| Voice lines that are triggered without spatialization. Voice-overs are good example of that|
|VOICE_3D| Voice lines that are assigned to AudioSources in the world. NPC dialog is an example| 
|AMBIENCE_CLIP| Long loops that surround the player without a direction, like rain. Played by the AmbientSoundHandler, never by AudioManager.Play|
|AMBIENCE_3D| Long loops that surround the player but come from a direction, like wind. Played by the AmbientSoundHandler, never by AudioManager.Play|


## Appropriate folder
This one is pretty much a no-brainer, but let's go through it anyways.

The files are organized in the Audio folder contained inside the StreamingAssets folder. Inside, there are folders for each usecase. Simply put the file inside its usecase folder and you are good to go!


## Registering Sounds

If its a Sound, a Voice or DynamicGroups, you need to assign them in the **Resources/Audio/SOUNDS_LIST.json** folder's respective list. Just follow the json file's model and create a new entry for your Audio. 

3D sounds may have an **AudioVolume** property to dictate the distance from the source that the sound would still be heard.

### Register a DynamicMusic
DynamicMusic have a slightly different way of being registered. First, register all 3 sounds of the DynamicMusic group to the **Resources/Audio/DYNAMIC_GROUPS_LIST.json** file. If you need to assign a DynamicMusic Group to a biome, go to **Resources/Audio/BIOME_LIST.json** and assign "Biome": "DynamicGroup".

### Register a Voice
Voices have the same idea to be registered, but should be added to the **Resources/Audio/VOICES_LIST.json** file. 3D Voices have the **AudioVolume** property to be set.

```json
{
	"name": "Guard_Greeting",
	"description": "Guard greeting the player",
	"filename": "guard_greeting.ogg",
	"transcriptFilename": "guard_greeting.tsc",
	"serializedType": "VOICE_3D",
	"serializedVolume": "MID",
	"voiceActor": "Name"
}
```

The files go in `voice_3d` or `voice_clip`. Create the folder if it does not exist yet.


### Register a Voxel Sound Profile
A profile holds the sounds of voxels of a material: walking on them, hitting, breaking and placing them.

1. Put the files in **StreamingAssets/Audio/sfx_3d/Material-Based/<Profile>/**, mono
2. Register each one in **SOUNDS_LIST.json** as `SFX_3D`, with the folder in its filename (`Material-Based/Stone/stone_hit.ogg`). Use the **AudioVolume** of the other profiles: `MIDLOW` for walking and placing, `MIDHIGH` for hitting and breaking
3. Add the profile to **Resources/Audio/VOXEL_SOUND_PROFILES.json**, naming those sounds. Without hit sounds, hits use the break sounds. `wetWalkSounds` and `wetWalkVolume` are optional: steps on voxels wet from the rain, which use the walk sounds without them. Any other empty list is silent
4. Set `"soundProfile"` in the JSON of the voxels that use it
5. Tune the volumes of the profile in-game

See **Game Details/Voxel_Sounds.md** for how they are played.

### Register a Combat Sound
1. Put the files in **StreamingAssets/Audio/sfx_3d/Combat/<Weapon>/**, mono
2. Register each one in **SOUNDS_LIST.json** as `SFX_3D`, with the folder in its filename (`Combat/Sword/sword_hit_1.ogg`). Use the **AudioVolume** of the others: `MIDLOW` for swings, unsheathes and sheathes, and `MID` for hits
3. Name them in the entry of the attack in **Resources/Audio/COMBAT_SOUNDS.json**. An attack without an entry is silent. Unsheathe and sheathe sounds go in its `styles` instead
4. Tune the volumes of the entry in-game

See **Game Details/Combat_Sounds.md** for how they are played.

### Register an Item Pickup Sound
1. Put the file in **StreamingAssets/Audio/sfx_3d/Items/**, mono
2. Register it in **SOUNDS_LIST.json** as `SFX_3D` and `MIDLOW`, with the folder in its filename (`Items/pickup_lips_6.ogg`)
3. Name it in `pickupSounds` of **Resources/Audio/ITEM_SOUNDS.json**

See **Game Details/Item_Sounds.md** for how they are played.

### Register a UI Click Sound
1. Put the file in **StreamingAssets/Audio/sfx_clip/**
2. Register it in **SOUNDS_LIST.json** as `SFX_CLIP`
3. Name it in `confirmSound` or `backSound` of **Resources/Audio/UI_SOUNDS.json**

See **Game Details/UI_Sounds.md** for which buttons use each one.

### Register the Menu Music
1. Put the song in **StreamingAssets/Audio/music_clip/**
2. Register it in **SOUNDS_LIST.json** as `MUSIC_CLIP`
3. Name it in `menuMusic` of **Resources/Audio/UI_SOUNDS.json**

See **Game Details/UI_Sounds.md** for how it's played.

### Register an Ambient Sound
1. Put the loop in **StreamingAssets/Audio/ambience_clip/** (no direction) or **ambience_3d/** (comes from somewhere)
2. Its loudness should be -24 LUFS, like the others
3. Register it in **SOUNDS_LIST.json** as `AMBIENCE_CLIP` or `AMBIENCE_3D`, without an AudioVolume
4. To replace the clip of an existing ambience, name it in the `sound` of its section in **Resources/Audio/AMBIENT_SOUNDS.json**. A new kind of ambience also needs a section in `AmbientSoundSettings` and its condition in `AmbientSoundHandler`

See **Game Details/Ambient_Sounds.md** for how they are played.


# Conclusion
Everything is registered and you should be able to call your sounds in-game by calling: 
> AudioManager.Play(audioName, \*\*kwargs); 