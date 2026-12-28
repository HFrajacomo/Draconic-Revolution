# [SOP] Adding New Anchors and Particle Emitters

## Overview

Ambient particles, such as leaves falling from trees, come from two kinds of commented JSON files:

- An **Anchor** says what to detect: which blocks are watched, which of their faces must be open, how far around the camera to look, and at which counts the Anchor reaches each **level**. Anchors are in *Resources/Particles/Anchors* and are **only imported if registered** in *ANCHOR_LIST.txt*.
- A **particle emitter** says what to show: which Anchor it listens to, in which biomes and levels it triggers, and every particle parameter. Emitters are in *Resources/Particles/Emitters* and are **only imported if registered** in *EMITTER_LIST.txt*.

Both are loaded only by the client (`AnchorLoader` and `ParticleEmissionLoader`). Several emitters can listen to the same Anchor. Ambient sounds, like water and leaves, listen to Anchors too (see [Ambient_Sounds.md](../Game%20Details/Ambient_Sounds.md)).

## How it works

- **Scanning chunks.** When a chunk is received, and again when one of its voxels changes, `FindAnchorsJob` finds its Anchor voxels: the watched blocks whose `exposedFace` neighbour is open. A neighbour is open when it's a non-solid block that isn't watched by the same Anchor. For example, a leaf under a leaf never counts, and neither does water under water.
- **What each chunk keeps.** For each Anchor, the chunk keeps the exact count of its voxels and up to 64 random samples.
- **Estimating levels.** Every 0.25 s, if the camera moved or a nearby chunk changed, the handler estimates how many Anchor voxels are inside the Anchor's range around the camera, using the samples, and turns that into a level. No chunk is scanned again just because the camera moved.
- **Spawn points.** The same pass gathers the samples that particles may spawn from. They come from a circle of the same `radius` that moves ahead of the camera with the player's speed (3 s of travel, at most 32 blocks), so a moving player finds new leaves ahead. Standing still, it's the same circle as the estimate's. Speed never changes the level.
- **Emitting particles.** An emitter is active while its Anchor's level is between its `minLevel` and `maxLevel` and the player is in one of its biomes.
  - For each particle, 8 random spawn points are compared and the best one is used: the one the player will see best when the particle reaches about eye level, taking into account where the camera will be by then (inside the horizontal view first, then at a distance of 4 to 14 blocks).
  - Particles fall, so each one starts just under the bottom of the column of Anchor voxels its spawn point is part of. A leaf sampled in the middle of a canopy falls from the canopy's underside, never from inside the leaves. `exposedFace` only decides which voxels *count*.
  - Particles only spawn from voxels in chunks of the emitter's biomes.
- **Particles option.** The Graphics option **Particles** (`Configurations.particlesOn`, on by default) is read when a game session starts, and again when Options is saved inside a world (`ChunkLoader.RefreshParticles`). When it's off, the `ChunkLoader` doesn't create the `ParticleEmissionHandler`, so nothing is emitted. The `AnchorHandler` always exists, since the ambient sounds use it. It's null before the session starts and after it ends.
- **Cost.** Each level has its own rate and particle cap, so a huge forest costs no more than the top level allows. While an emitter has 60% or more of its cap alive, particles behind the camera and further than `radius` are faded out early, so the cap goes to particles in view.

## Step 1: Register and create the Anchor

Add the Anchor's codename to *ANCHOR_LIST.txt*; there can be at most 32 Anchors. Then create its JSON in the same folder. This example is a shorter-range *BASE_Water.json* (the real one has radius 48, used by the water sounds):

```jsonc
{
    "blocks": ["BASE_Water"],     // Block codenames. Objects can't be Anchors
    "exposedFace": "UP",          // DOWN, UP, SIDES, ANY or NONE
    "naturalOnly": false,         // Ignores voxels with state bit 0 (bush and player-placed leaves). Only meaningful for leaves
    "radius": 16,                 // Horizontal range around the camera, in blocks (at most 64)
    "verticalRange": 16,          // Vertical half-height of the range, in blocks (at most 128)
    "levels": [40, 200],          // Strictly ascending thresholds: >= 40 voxels is level 1, >= 200 is level 2
    "hysteresis": 0.8             // A level is only lost below threshold * hysteresis, so edges don't flicker
}
```

Tips:
- `DOWN` counts undersides, like leaves. `UP` counts surfaces, like water. `NONE` counts every voxel, so thresholds must be much higher. Particles start under the voxel column either way.
- Thresholds count voxels, not blocks of terrain. A medium oak has about 90 exposed undersides and about 250 leaves in total.
- Anchors only look inside each chunk. Faces on a chunk's border that face the next chunk never count.

## Step 2: Register and create the emitter

Add the emitter's codename to *EMITTER_LIST.txt* and create its JSON in the same folder. Copy *BASE_Falling_Leaves.json*, which documents every field. The main sections:

- **`anchor`, `biomes`, `minLevel`, `maxLevel`:** when the emitter triggers.
  - `biomes` lists *BIOME_LIST* codenames; an empty list means every biome.
  - `maxLevel` can't exceed the Anchor's number of levels.
- **`transitionSeconds`:** how long parameters ease when the level changes or the emitter stops.
- **`particle`:** the parameters at `minLevel`:
  - texture
  - texture sheet columns and rows
  - `maxParticles`, `rate`, `size`, `fallSpeed`
  - `lifetimeMode` (`FIXED` or `UNTIL_GROUND`) and `lifetime`
  - `rotationSpeed`, noise, and fades
- **`blockVariants`:** the texture-sheet row and tint for each Anchor block. Each row is a variant (for example oak leaves and pine needles), and each column of that row is a random look.
- **`wind`:** whether wind pushes particles (`movementInfluence`, in blocks per second at full wind), spawns more of them (`rateAtMaxWind`), and makes them flutter more (`noiseAtMaxWind`).
- **`rainRateMultiplier`:** the rate multiplier at full rain. Rain only counts in surface ambiences with precipitation.
- **`levelModifiers`:** changes to one level on top of `particle`. Modifiers don't carry over between levels.
  - `parameter` is one of: `RATE`, `MAX_PARTICLES`, `SIZE`, `FALL_SPEED`, `LIFETIME`, `ROTATION_SPEED`, `NOISE_STRENGTH`, `NOISE_FREQUENCY`, `WIND_INFLUENCE`, `WIND_RATE`, `WIND_NOISE`, `RAIN_RATE`.
  - `operation` is one of: `SET`, `ADD`, `MULTIPLY`. On ranges, the operation applies to both ends.

To show **different particles at higher levels**, create another emitter for the same Anchor with a higher `minLevel`, for example gusts of leaves only in dense forest. An emitter never swaps its texture.

## Step 3: Texture

Put the texture in *Resources/Particles/Textures* and use its name, without the extension, in `particle.texture`. Set `sheetColumns` and `sheetRows` to match the sheet. Import it like the rain and snow textures: Point filter, with alpha as transparency.

Emitters don't need their own material. Each emitter draws its texture with its own copy of the shared *Resources/Particles/Materials/ParticleBase.mat*, which uses the lit *Shader/Game Shaders/ParticleLit.shadergraph* (texture property `_ParticleTexture`). Change that material or graph only to change how every particle emitter is drawn.

Particles are lit like the terrain:
- **HDRP lighting:** the sun and moon (so particles are dark at night), the sky ambient and realtime lights, all live.
- **Voxel light:** the natural and extra light of the spawn point, read when the particle spawns, goes through the same `VoxelLightShade` as the terrain and dropped items. Particles from shaded or covered spots are darker, and particles spawned near light blocks keep their brightness. Held and moving lights are added live.
- **Facing:** every particle faces up, like the top of a block, so it looks the same from every side.
- **Deep layers:** Hell and Core have almost no natural light, so particles there are lit by their ambience's own light (sun, ambient), like the terrain around them.

## Validation

- **Bad data stops the game.** An unknown block, Anchor or biome, unordered thresholds, an unknown enum value, a missing texture or an invalid range is logged with the file's name, and the game quits at load, like other loaders.
- **Debug view.** Set `AnchorHandler.showDebug = true` to see it working:
  - the sampled voxels in range are drawn in the Scene view
  - level changes are logged with their estimate
