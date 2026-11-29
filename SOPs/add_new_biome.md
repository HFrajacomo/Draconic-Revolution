# [SOP] Adding New Biomes

## Overview

Every biome is a commented JSON profile in *Resources/World Generation/Biomes*. A biome is **only imported if registered** in *Resources/World Generation/Biomes/BIOME_LIST.txt*.

A biome profile defines:
- Where the biome generates (its layer and climate boxes)
- How its terrain is decorated (decoration rules)
- Which structures spawn in it
- How it looks and sounds (its ambience and its name, which is used for the biome music)

The shape of the terrain itself (heights, mountains, caves) is not part of the biome. It comes from the layer's generation profile in *Resources/World Generation/Generation* (see [World_Generation.md](../Game%20Details/World_Generation.md)).

## Step 1: Register the biome

Add the biome's codename at the **end** of *BIOME_LIST.txt*:

```
BASE_Plains
...
BASE_Core
BASE_Mushroom_Fields
```

A biome's code is its position in this list (the first one is 0). Chunks save and send that code, so **never reorder or remove entries**: that would change the biome of every chunk already saved. The first biome of the list is the default biome of chunks that weren't generated yet. Lines starting with `#` are comments.

## Step 2: Create the profile

Create *BASE_Mushroom_Fields.json* in the same folder. The JSON can have `//` and `/* */` comments. Copy an existing profile of the same layer and change it. Every field is commented in the shipped profiles.

```json
{
    "name": "Mushroom Fields",              // Name shown to the player. Also the key of the biome music in Audio/BIOME_MUSIC_LIST
    "layer": "SURFACE",                     // SURFACE, UNDERGROUND, HELL or CORE
    "ambience": "BASE_Plains",              // Ambient profile, by name (see Ambience/AMBIENT_LIST)
    "naturalDampness": true,                // Whether rain falls in this biome
    "compressionPalette": "GRASSLANDS",     // BASIC, GRASSLANDS, OCEAN, FOREST, ICELANDS, SANDLANDS, HELL or CORE
    "structureGroups": ["BASE_Dirt_Patches", "BASE_Surface_Ores"],

    "climate": [
        {
            "baseNoise": [0.2, 1],
            "erosion": [-1, -0.4],
            "humidity": [0.6, 1],
            "priority": 3
        }
    ],

    "decoration": [
        {
            "type": "LAYERS",
            "where": "ABOVE_SEA",
            "skipFluid": true,
            "layers": [
                {"block": "BASE_Grass", "depth": 1},
                {"block": "BASE_Dirt", "depth": 4}
            ]
        }
    ]
}
```

Voxels, structure groups and ambiences are always referenced by **name**. Unknown names are logged with the file name when the game loads, and the game closes.

## Climate boxes

Each chunk samples 5 values from -1 to 1 at its center: **baseNoise** (ocean to inland), **erosion** (flat to rugged), **peaksValleys** (valleys to peaks), **temperature** (cold to hot) and **humidity** (dry to humid). In the Underground, the first 3 are plain noise values instead of the terrain's own values.

A box is a `[min, max)` range for each value (a range ending at 1 includes 1), and a missing range covers the whole [-1, 1]. A biome can have as many boxes as it needs. For every chunk:

1. Among the boxes of the chunk's layer that contain its values, the one with the highest `priority` wins. On ties, the biome that comes first in *BIOME_LIST* wins.
2. If no box contains them, the biome with the nearest box wins.

So to carve a new biome out of existing ones, give it a box with a higher priority than theirs. The Surface uses priority 0 for the default land (Plains, Snowy Plains, Desert), 1 for forests, 2 for highlands, and the oceans don't overlap the land. Every layer needs at least one biome.

## Decoration rules

The rules run in order, after the terrain is built out of the layer's fill block (stone):

| Type | Fields | What it does |
|--|--|--|
| `LAYERS` | `layers`, `where`, `skipFluid` | Replaces the top voxels of a column with a stack of blocks. Only the first matching `LAYERS` rule applies |
| `CEILING_LAYERS` | `layers`, `skipFluid` | Same as `LAYERS`, from the bottom of the ceiling up. Hell only |
| `SEA_SURFACE` | `block` | Places a block at sea level over submerged columns. Surface only |
| `REPLACE` | `replace`, `block`, `exposedOnly` | Swaps the listed voxels for `block`. Runs after the other column rules, and the first matching rule wins |
| `FLUID_FILL` | `block`, `level`, `fillMode`, `onlyAtBorders` | Fills the chunk with a fluid up to `level`. `FROM_FLOOR` fills from the ground up, `ALL_AIR` fills every air voxel |

- Any rule can have `"patch": [min, max]` and `"patchStep"`, so that it only applies where the patch noise (-1 to 1) is within the range. `patchYStep` adds a vertical frequency for `REPLACE` rules. This is how highlands get patches of bare stone.
- `where` (Surface only) is `ANY`, `ABOVE_SEA` or `BELOW_SEA`.
- `skipFluid` makes fluid voxels count as part of the layers without being replaced.
- `exposedOnly` limits `REPLACE` to voxels with air right above or below them.
- `onlyAtBorders` limits `FLUID_FILL` to chunks touching another biome.

Column rules (`LAYERS`, `CEILING_LAYERS`, `SEA_SURFACE` and `REPLACE`) use each column's own blended biome when the layer's generation profile has `blendBiomeBorders` on, so they follow the curved biome borders. `FLUID_FILL` always uses the chunk's biome.

## Checklist

1. The codename is at the end of *BIOME_LIST.txt*, and the JSON has the same name.
2. Every voxel is registered in *BLOCK_LIST.txt* or *OBJECT_LIST.txt*.
3. Every structure group exists in *Structures/Group/STRUCTUREGROUPS.json*.
4. The ambience is registered in *Ambience/AMBIENT_LIST.txt* (see [add_new_ambient_profile.md](add_new_ambient_profile.md)).
5. If the biome has music, add its `name` to *Audio/BIOME_MUSIC_LIST*.
6. Rebuild the Server: singleplayer runs the prebuilt Server, which keeps the old biomes otherwise. Biomes only appear in newly generated chunks.
