# Ambient Sounds

Loops that surround the player and follow what is around them. All of it runs on the Client.

## Data

- **`Resources/Audio/AMBIENT_SOUNDS.json`**: one section per sound (clip, volume, fades, loop overlap) and the settings of when and how they are heard. Every parameter is explained in the file.
- **`Resources/Audio/SOUNDS_LIST.json`**: each sound is an `AMBIENCE_CLIP` (2D, not affected by reverb) or an `AMBIENCE_3D` (comes from a direction, affected by reverb). They have no `serializedVolume`.
- **Files**: `StreamingAssets/Audio/ambience_clip/` and `ambience_3d/`. `DevScripts/Audio/balance_ambience.py` gives them all the same loudness, so equal volumes in the JSON sound equally loud.
- **`Resources/Particles/Anchors/`**: the Anchors (`BASE_Water`, `BASE_Lava` and the leaf ones) that count the voxels heard by lava, leaves, seawater and water. See [add_new_particle_emitter.md](../SOPs/add_new_particle_emitter.md).

## Code

| Class | Does |
|---|---|
| `AmbientSoundSettings` | The JSON. Unknown sounds log an error and are silent |
| `AmbientSoundHandler` | Measures where the player is and sets the target of each sound. Owned by the `ChunkLoader` |
| `AnchorHandler` | Counts the voxels of each Anchor around the camera, how close they are and where |
| `AmbientSoundChannel` | One sound: its fades, its loop and its two AudioSources |

`SFXLoader` isn't used, because it ties a sound to a voxel or an entity. `AudioManager.Play` ignores these usecases.

## When each sound plays

The place is measured every 0.25 s (`SampleSurroundings`), from the camera:

- **outside** (0 to 1): the share of the rays of the Dynamic Reverb that point up and escape into open air. Leaves let them through, so a forest is outside. A house with a window is a little outside.
- **darkness** (0 to 1): from the natural voxel light.
- **natural walls** (0 to 1): the share of the solid blocks hit by those rays that are in `naturalBlocks`.
- **sky distance**: blocks to the closest open sky, from the height maps of the camera's column and 8 columns around it.

| Sound | Target | Changes at once |
|---|---|---|
| Cave | natural walls × darkness × (1 - outside). In the Underground layer, only natural walls | |
| Rain | rain strength × closeness to the sky. Silent in ambiences without sky and where it snows | Muffled by the sky distance (low-pass) |
| Underwater | 1 while the camera is in `BASE_Water` | |
| Wind | outside, in ambiences with sky | Volume and pitch follow the wind strength, gusts included. Comes from upwind |
| Lava | Amount of lava nearby | |
| Leaves | Amount of leaves nearby, of every type together | Volume follows the wind strength, gusts included |
| Seawater | Amount of water nearby, while the player is in one of the `oceanBiomes` | |
| Water | Amount of water nearby, in any other biome | |

Being underwater also lowers and muffles all the others (`underwaterMuffling`).

The Client doesn't know which caves were generated, so a tunnel dug by a player in natural rock counts as a cave. A new block that caves are made of must be added to `naturalBlocks`.

## Sounds that follow voxels

Lava, leaves, seawater and water read their `anchors` from the `AnchorHandler`, which updates at most every 0.25 s from up to 64 samples per chunk (no chunk is scanned because the camera moved):

- **Amount** (`GetEstimate`): voxels in range. The sound starts at `minAmount` and stops below `minAmount × keepShare`, so a pond or a lone tree is silent.
- **Closeness** (`GetCloseness`): the same voxels, each one counting `(1 - distance / radius)²`. The target is `closeness / fullAmount`, up to 1. Surrounded by water in every direction, a radius of 48 gives about 1200.
- **Direction** (`GetDirection`): the sum of the directions to them, with the same weights. The sound comes from there.
- **Width**: the length of that sum divided by the closeness is how much on one side the voxels are. It moves the source's spread between `wideSpread` (all around) and `narrowSpread` (one side).

Direction and spread are eased by the channel, so the sound turns around the player instead of jumping.

- Water and lava only count with a non-solid block above, so a sea covered by ice is silent.
- Seawater or water is decided by the player's biome, not by the biome of the water. Both fade at the border.
- Walls don't block these sounds: a lava lake behind rock is heard up to the Anchor's `verticalRange` above or below it.
- A new type of leaves needs an Anchor in the `leaves` section to be heard.

The Anchors also run with the Particles option off, because of these sounds.

## Fades and loops

A channel eases its level toward its target with `fadeInSeconds` and `fadeOutSeconds`, and stops its sources at 0. Near the end of the clip its second source starts it again, and both are mixed with an equal power crossfade of `loopOverlapSeconds`, so clips recorded with a fade at their ends loop without a hole.

The final volume is `0.2 × Ambience slider × volume × level × gain`, with the same 0.2 cap as the other SFX. The slider is in Options > Audio (Ambience Volume), saved as `ambience_volume` in `config.cfg`.

Clips are kept compressed in memory (`AudioManager.PreloadSFX` with `compressed`), since decompressed they'd take about 150 MB.

## Checking

- `python DevScripts/Audio/check_ambient_sounds.py` checks the sounds, files, blocks, Anchors and biomes of the JSON.
- `AmbientSoundHandler.showDebug = true` logs what was measured, once per sample, including the amount and closeness of the sounds that follow voxels. Use them to tune `minAmount` and `fullAmount`.
- `AnchorHandler.showDebug = true` draws the sampled voxels in the Scene view.
