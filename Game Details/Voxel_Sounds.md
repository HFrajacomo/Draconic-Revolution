# Voxel Sounds

Voxels make sounds when entities walk on them and when they are hit, broken or placed. All of it runs on the Client: the Server and the network messages know nothing about sounds. The only help they give is telling apart the break that fells a tree (`BUDCode.FELL`).

## Data

- **Voxel JSON**: `"soundProfile": "Stone"` names the profile of a block or object. Empty or left out means silent (`BASE_Air`, `BASE_Lava`).
- **`Resources/Audio/VOXEL_SOUND_PROFILES.json`**: the profiles and the shared settings (stride, pitch, amount of sources). Every parameter is explained in the file.
- **`Resources/Audio/SOUNDS_LIST.json`**: each sound is a normal `SFX_3D`. Its `serializedVolume` is how far it's heard: `MIDLOW` (16 blocks) for steps and placements, `MID` (32) for steps on leaves, `MIDHIGH` (48) for hits and breaks, `HIGH` (64) for felled trees.
- **Files**: `StreamingAssets/Audio/sfx_3d/Material-Based/<Profile>/`. New ones must be mono: a stereo clip with an inverted channel is heard on the opposite side (see `SOPs/add_new_audio.md`).

A profile without `hitSounds` uses its `breakSounds` and `breakVolume` for hits, and one without `fellSounds` does the same for felled trees. One without `wetWalkSounds` uses its `walkSounds` and `walkVolume` on wet voxels. Any other empty list is silent. When a list has several sounds, one is picked at random, never the same twice in a row. For steps, each entity remembers its own last sound, so the steps of others never make it repeat one.

Volumes go from 0 to 5 because 3D SFX play at 0.2 of an AudioSource's volume (`AudioTrackSFX3D`), so 5 is as loud as a source gets with the 3D SFX slider at 100. A clip that is still too quiet at 5 must be exported louder.

## Code

| Class | Does |
|---|---|
| `VoxelSoundProfile` | A profile: its sounds and volumes per `VoxelSoundAction` (WALK, HIT, BREAK, PLACE, FELL, WET_WALK) |
| `AudioLoader` | Reads the profiles. Unknown sounds log an error and are ignored |
| `VoxelLoader.GetSoundProfile(code)` | Profile of a voxel, or null if it's silent |
| `VoxelSoundPlayer` | Plays an action's sound in a position, from a fixed pool of AudioSources. Loads every clip when the world opens |
| `FootstepHandler` | Decides when entities make a step, and on what |

`SFXLoader` isn't used, because it holds a single sound per voxel: hitting a torch would cut its fire loop.

## When each sound plays

- **Break**: a `BLOCKUPDATE` of type BREAK, with the voxel that was there before. At most 4 sound per frame, so the voxels of [Serial Mining](Skills.md#serial-mining) aren't too loud together.
- **Fell**: a `BLOCKUPDATE` of type FELL, which `VX_TreeBehaviour` sends when breaking a log takes at least one more log down with it. It replaces the break sound: the normal BREAK comes right after, finds air and is silent. Trees without an `assignedLeaf` (cacti) don't send it.
- **Place**: a `BLOCKUPDATE` of type PLACE that changes the voxel. Some voxels are sent twice, and only the first one sounds.
- **Hit**: a `BLOCKDAMAGE`. The Server only sends it for hits that deal damage and don't break the voxel.
- **Walk**: see below.

Voxels changed in bulk (`BLOCKBATCH`) are silent: the rest of a felled tree, leaf decay and plants washed away by liquids.

## Footsteps

The local player, remote players and MOBs make a step every time they cover a stride on the ground, and when they land. The stride is `(strideBase + stridePerSpeed * speed) * sqrt(height / 1.71)`, so small entities take shorter steps. It isn't synced with the animations.

The steps of the local player have no direction. A step stays where it was made, so moving sideways would leave it on the opposite side.

An entity is on the ground when the voxel below its feet, or below one of its sides when it's on an edge, has collision. MOBs also need the Server's grounded flag.

If the feet are inside a **block** that can be walked through and has walk sounds (grass blades, leaves, water), only that block is heard. Otherwise the voxel below is. Objects, like torches, are never heard this way.

### Wet steps

Steps on a voxel that is wet from the rain use the `wetWalkSounds` of its profile. `FootstepHandler.IsWet` uses the data the terrain is drawn wet with, and only runs when a step plays:

1. **The world is wet**: `AmbientHandler.GetWetness()` is at least 0.5. It takes about 19 s of rain to go from 0 to 1, and the same to dry.
2. **The biome gets rain**: `naturalDampness` in the JSON of the biome of the voxel's chunk. Snowy biomes have it, so snowfall counts too.
3. **Nothing covers it**: the voxel isn't below the height map of its column, the highest voxel with `affectLight`. Leaves and grass blocks don't have it, so they don't keep the ground below them dry. The highest `affectLight` voxel itself (dirt, stone) counts as wet, although `BuildChunkJob` doesn't draw its top face wet.

There are no steps while dead, in freecam, teleporting, out of render distance or swimming without touching the ground.
