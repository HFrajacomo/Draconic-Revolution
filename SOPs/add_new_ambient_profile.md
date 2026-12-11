# [SOP] Adding New Ambient Profiles

## Overview

An ambient profile defines how the world looks while the player is in a biome: sky, fog, clouds, color grading, exposure, the sun and the moon, and rain. Ambient profiles are commented JSON files in *Resources/World Generation/Ambience*, and they are **only imported if registered** in *Resources/World Generation/Ambience/AMBIENT_LIST.txt*.

Ambient profiles are only loaded by the client (`AmbientLoader`). Several biomes can share one profile: biomes pick theirs by name with their `ambience` field (see [add_new_biome.md](add_new_biome.md)).

Weather, wind and the weather fog are global and are not part of the profiles.

## Step 1: Register the profile

Add the profile's codename to *AMBIENT_LIST.txt*. The order doesn't matter, and lines starting with `#` are comments.

```
BASE_Plains
...
BASE_Mushroom
```

## Step 2: Create the profile

Create *BASE_Mushroom.json* in the same folder. The JSON can have `//` and `/* */` comments. Copy the existing profile that is closest to what you want and change it, since every field is required and every field is commented in the shipped profiles:

| Profile | Good base for |
|--|--|
| *BASE_Plains*, *BASE_Forest*, *BASE_Desert*, *BASE_Snow*, *BASE_Ocean* | Surface biomes under the open sky |
| *BASE_Caverns*, *BASE_Ice_Caverns* | Underground biomes lit by light sources and shafts |
| *BASE_Hell* | Enclosed layers with their own bright sky |
| *BASE_Core* | Deep layers with a fixed sun and a custom moon |

## Values that change along the day

- Fields with `sunrise`, `day`, `sunset` and `night` blend between the phases of the day. Give them all the same value to keep them still.
- Fields with `day` and `night` fade between day and night.
- Colors are `[r, g, b]` from 0 to 1. The Lift Gamma Gain values are `[r, g, b, offset]`.

## Main sections

- **Flags:** `isSurface` (weather fog and rain only affect surface ambiences), `hasFlare`, `hasClouds`, `celestialShadows`, `caveDarkness` (0 keeps enclosed spaces lit, like Hell), `lightVolumetricDimmer`, `voxelLightFloor` and `voxelAmbient`.
- **exposure:** `offset` makes the whole biome brighter or darker. Prefer it over the gain. `gain` multiplies the image colors, and its offset brightens the darkness too, so avoid it for brightness.
- **sky, fog, clouds, colorGrading:** tints, fog distance and attenuation, cloud look, white balance and Lift Gamma Gain.
- **lighting:** indirect diffuse, floor lighting (strength of the sky light on voxels), and `surfaceShafts`, which lights cave shafts with the surface's sun and sky (Caverns and Ice Caverns use it).
- **sun / moon:** `mode` is `CYCLE` (crosses the sky along the day or night) or `FIXED` (stays at `rotation`). The moon can also be `ANCHORED`: it hangs where a block at `anchorHeight` is seen `anchorDistance` blocks away, and needs a `look`. Set `diameter` to 0 to hide a disc. `hasLook` and `look` draw the moon with its own HDRP celestial body settings instead of the scene's. A `CYCLE` sun keeps its `day` intensity while it's up (HDRP's atmosphere dims it near the horizon). When both are `CYCLE`, the twilight (20:00 to 20:45, and 03:15 to 04:00) hands the sky over through a single gliding light, which turns from the sunset point to the moon while fading from the sun's `day` intensity and `color` to the moon's `night` intensity and `color`, so the sky never jumps and the two are never lit at once. The moon shines its `night` intensity from 20:45 to 03:15. Every day/night value of the profile fades along the real-life twilight curve, from 10° above the horizon (19:07) to the end of twilight (20:45), and back from 03:15 to 04:53 (see "Day and Night Cycle" in Voxel_Lighting.md). If a profile lights both the sun and the moon at the same time, only one of them lights the sky (the one with a visible disc, otherwise the brighter one), because two lit sky lights make HDRP's sky flicker. The other one still lights the world.
- **precipitation:** how many rain particles spawn, and whether they are snow.

## Tuning live

Add `AmbientationTestingTool` to a GameObject in the Game scene and set its `ambienceName` to the profile. Its values are applied while playing, and when it's destroyed (like when leaving play mode) it logs the edited values as JSON fields that can be pasted into the profile.

## Checklist

1. The codename is in *AMBIENT_LIST.txt*, and the JSON has the same name.
2. Every field of the copied profile is still there. Missing fields become 0, black or false.
3. At least one biome uses it in its `ambience` field.
