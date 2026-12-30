# [SOP] Adding New Biomes

## Overview

Every biome is a commented JSON profile in *Resources/World Generation/Biomes*. A biome is **only imported if registered** in *Resources/World Generation/Biomes/BIOME_LIST.txt*.

A biome profile defines:
- Where the biome generates (its layer and climate boxes)
- How its terrain is decorated (decoration rules), and how its caves are covered (cave decoration rules)
- Which structures spawn in it
- How much of its stone becomes deposits of other rocks
- Which rock outcrops rise above its ground, and how often
- How often each kind of PerlinWormCave (worm tunnels like cave entrances) starts in it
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
    "startingBiome": true,                  // Whether a new world can start in it (the Starting Biome list of Create New World). Surface only, false if missing
    "ambience": "BASE_Plains",              // Ambient profile, by name (see Ambience/AMBIENT_LIST)
    "naturalDampness": true,                // Whether rain falls in this biome
    "compressionPalette": "BASIC",          // Only used to read chunks saved before 2026-12-29. New biomes use BASIC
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
    ],

    "rocks": [
        {"block": "BASE_Gabbro", "amount": 0.02},
        {"block": "BASE_Limestone", "amount": 0.10}
    ]
}
```

Voxels, structure groups and ambiences are always referenced by **name**. Unknown names are logged with the file name when the game loads, and the game closes.

Structure groups are applied in the listed order, and each entry's random numbers depend on its position in the biome's list. Add new groups at the **end** of an existing biome's list, so the structures it already had keep their placements in new chunks. For structures that should lie on rivers and lakes (like `BASE_Fallen_Pine_Tree_River`), give their entries `"onWater": true` and their structures `"needsSupport": true` (see *Structures on water* in [World_Generation.md](../Game%20Details/World_Generation.md)).

## Climate boxes

Each chunk samples 5 values from -1 to 1 at its center: **baseNoise** (ocean to inland), **erosion** (flat to rugged), **peaksValleys** (valleys to peaks), **temperature** (cold to hot) and **humidity** (dry to humid). In the Underground, erosion and peaksValleys are plain noise values instead of the terrain's own values. baseNoise, temperature and humidity are the values of the Surface above (`biomeValues.followSurface` in *Generation/UNDERGROUND.json*), so Underground boxes are written in Surface terms: temperature below -0.35 is under the snowy biomes, at or above 0.3 under the hot ones, and baseNoise below -0.33 is under the sea. Use erosion and peaksValleys to give a cave biome only a share of the area under a surface biome.

A box is a `[min, max)` range for each value (a range ending at 1 includes 1), and a missing range covers the whole [-1, 1]. A biome can have as many boxes as it needs. For every chunk:

1. Among the boxes of the chunk's layer that contain its values, the one with the highest `priority` wins. On ties, the biome that comes first in *BIOME_LIST* wins.
2. If no box contains them, the biome with the nearest box wins.

So to carve a new biome out of existing ones, give it a box with a higher priority than theirs. The Surface uses priority 0 for the seas, Plains and Snowy Plains, 1 for forests, 2 for Taiga, Desert and Savannah, 3 for the Highlands, and 4 for the Badlands (the hot Highlands) and for the beaches and flooded valleys of the oceans. Use baseNoise, erosion and peaksValleys to match the terrain, and temperature and humidity for the climate: a biome that ignores the first 3 also spawns on seas and mountains. `DevScripts/Analysis/biome_distribution.py` shows the result. Every layer needs at least one biome.

## Decoration rules

The rules run in order, after the terrain is built out of the layer's fill block (stone):

| Type | Fields | What it does |
|--|--|--|
| `LAYERS` | `layers`, `where`, `skipFluid` | Replaces the top voxels of a column with a stack of blocks. Only the first matching `LAYERS` or `LAYERS_RANDOM` rule applies |
| `LAYERS_RANDOM` | `layers` (with `blocks`), `patchStep`, `patchYStep`, `where`, `skipFluid` | Same as `LAYERS`, but every voxel of a layer picks its block from a weighted list (see below) |
| `CEILING_LAYERS` | `layers`, `skipFluid` | Same as `LAYERS`, from the bottom of the ceiling up. Hell only |
| `SEA_SURFACE` | `block` | Places a block at sea level over submerged columns. Surface only |
| `REPLACE` | `replace`, `block`, `exposedOnly`, `maxDepth` | Swaps the listed voxels for `block`. Runs after the other column rules, and the first matching rule wins |
| `FLUID_FILL` | `block`, `level`, `fillMode`, `onlyAtBorders`, `barrier`, `barrierWidth`, `patchStep`, `patchYStep` | Fills the chunk with a fluid up to `level`. `FROM_FLOOR` fills from the ground up, `ALL_AIR` fills every air voxel. A `barrier` seals the neighbouring chunks without the fluid |
| `FLUID_BARRIER` | `block`, `barrierWidth`, `patchStep`, `patchYStep` | Walls the biome's chunks off from the layer's fluid of neighbouring chunks: their air near the border becomes `block`, below the fluid's level. At most one per biome |
| `FLUID_RIM` | `replace`, `block`, `width`, `above`, `below`, `patchStep`, `patchYStep` | Turns the listed voxels near the layer's fluid into `block`, like basalt around lava, even when the fluid is in a neighbouring chunk. Hell only, runs last, at most one per biome |

- Any rule can have `"patch": [min, max]` and `"patchStep"`, so that it only applies where the patch noise (-1 to 1) is within the range. `patchYStep` adds a vertical frequency for `REPLACE` rules. This is how highlands get patches of bare stone. `LAYERS_RANDOM` also uses `patchStep` and `patchYStep` to pick its blocks.
- `where` (Surface only) is `ANY`, `ABOVE_SEA`, `BELOW_SEA` or `ABOVE_HEIGHT`. `ABOVE_HEIGHT` limits the rule to columns whose ground (top voxel) is at or above its `height` field (1 to 255), like mountain tops. It works on `LAYERS`, `LAYERS_RANDOM` and `REPLACE`. Surface ground reaches up to 240, and heights above 210 are compressed, so values like 220 only reach the highest peaks.
- `skipFluid` makes fluid voxels count as part of the layers without being replaced.
- `exposedOnly` limits `REPLACE` to voxels with air right above or below them. It never reaches cave walls, and on the Surface the caves are dug after the decoration. To cover caves, use `caveDecoration` (see *Cave decoration*).
- `maxDepth` limits `REPLACE` to the voxels at most that many blocks below the top voxel of the column (0 is the top voxel only). Missing or -1 has no limit, so the rule reaches the bottom of the chunk. Depth follows each column, so on a cliff where one column drops more than `maxDepth` below its neighbour, the bottom of that face isn't replaced.
- `onlyAtBorders` limits `FLUID_FILL` to chunks touching another biome. Fluid rims ignore fills with it.
- `barrier` keeps an `ALL_AIR` fill (like flooded caves) from ending in a wall of fluid where its tunnels cross into a biome without it: those neighbouring chunks turn their air near the border into the `barrier` block, below the fill's level. `barrierWidth` is `[min, max]` from 1 to 16, how far into the neighbour the barrier reaches. Voxels within `min` are always sealed, and the others pick their width with the noise of `patchStep` and `patchYStep` (needed when min < max), so the barrier is an uneven rock wall. Only the first fill of the layer's fluid can have one, and it must be `ALL_AIR` without `onlyAtBorders`. See *Fluid Barriers* in `Game Details/World_Generation.md`.
- `FLUID_BARRIER` is the same wall decided by the dry biome instead of the fluid's: its chunks seal themselves against every side neighbour that fills the layer's fluid higher, with any fill mode (Deep Cliff builds basalt walls against the lava around it). `barrierWidth` works the same way. It wins over the neighbour fill's `barrier`, so a biome can have walls of its own look.
- `FLUID_RIM` reaches the voxels from `below` blocks under the floor of the fluid up to `above` blocks over its surface, within `width` blocks horizontally. `width` is `[min, max]`, from 1 to 4. Voxels within `min` are always rim, and the others pick their reach in the range with the noise of `patchStep` and `patchYStep` (needed when min < max), which frays the edge. Every Hell biome should have one, so that the rim continues where another biome borders the lava.

### Rule order

Only the first matching `LAYERS` or `LAYERS_RANDOM` rule of a column applies, so put the narrower rules (with `patch` or a `where` like `ABOVE_HEIGHT`) **before** the general one. A rule without any condition matches every column, and the rules after it never run. Snow on mountain tops, stone patches, then grass everywhere else:

```json
"decoration": [
    {
        "type": "LAYERS",
        "where": "ABOVE_HEIGHT",
        "height": 220,
        "skipFluid": true,
        "layers": [{"block": "BASE_Snow", "depth": 3}, {"block": "BASE_Stone", "depth": 2}]
    },
    {
        "type": "LAYERS",
        "patch": [0.35, 1],
        "patchStep": 0.0372,
        "where": "ABOVE_SEA",
        "skipFluid": true,
        "layers": [{"block": "BASE_Stone", "depth": 5}]
    },
    {
        "type": "LAYERS",
        "where": "ABOVE_SEA",
        "skipFluid": true,
        "layers": [{"block": "BASE_Grass", "depth": 1}, {"block": "BASE_Dirt", "depth": 4}]
    }
]
```

### Strata

Horizontal bands that line up across hills and cliffs, like the Badlands, are made with `REPLACE` rules on the fill block (Stone) that share the same tiny `patchStep` and a big `patchYStep`. Their noise then changes mostly with the height, so each `patch` range becomes a band. Stone stays where no range matches. The first matching `REPLACE` wins, so the ranges shouldn't overlap. Since the noise is bell-shaped, the middle of its range gives the thick bands and its ends the thin ones (see `PatchNoiseDistribution` for the share of each range).

```json
{"type": "REPLACE", "patch": [-0.2, 0.25], "patchStep": 0.0021, "patchYStep": 0.137, "replace": ["BASE_Stone"], "block": "BASE_Sandstone", "exposedOnly": false}
```

Give strata a `maxDepth` (the Badlands use 10) so they only show near the surface, and caves and mines deeper down stay plain stone.

Ore veins only overwrite Stone, Gabbro and Limestone, so they don't form in bands of other voxels.

### Random layers

`LAYERS_RANDOM` builds the same stack as `LAYERS`, but each layer lists its voxels in `blocks`, each with a `chance`. Every voxel of the layer picks one of them with the patch noise:

```json
{
    "type": "LAYERS_RANDOM",
    "where": "ABOVE_SEA",
    "skipFluid": true,
    "patchStep": 0.213,
    "patchYStep": 0.371,
    "layers": [
        {"depth": 1, "blocks": [{"block": "BASE_Grass", "chance": 1}]},
        {"depth": 4, "blocks": [{"block": "BASE_Dirt", "chance": 7}, {"block": "BASE_Gravel", "chance": 3}]}
    ]
}
```

- A layer that always places the same block lists only that block, with chance 1.
- Chances are relative weights: 7 and 3 give 70% Dirt and 30% Gravel. They don't need to add up to anything, but they must be above 0.
- The chances are the real shares of the voxels: the patch noise is turned into an even roll first (see `PatchNoiseDistribution`).
- `patchStep` (required) is the horizontal frequency of the patch noise that picks the blocks. Low values make big clusters of the same block, high values make a fine speckle. `patchYStep` does the same along the depth (0 picks the same block at every depth of a column, inside a layer).
- Use uneven steps like the examples. Steps like 1, 0.5 or 0.25 make most voxels sample the same few spots of the noise, so the shares stop matching the chances (the loader warns about it).
- `patch` still works as on any rule: it decides whether the rule applies to a column, using the same `patchStep`. The picks sample the noise at an offset, so they don't line up with the `patch` range.
- Layers of `LAYERS_RANDOM` must use `blocks`, and layers of `LAYERS` and `CEILING_LAYERS` must use `block`. Mixing them up is a load error.

Column rules (`LAYERS`, `LAYERS_RANDOM`, `CEILING_LAYERS`, `SEA_SURFACE` and `REPLACE`) use each column's own blended biome when the layer's generation profile has `blendBiomeBorders` on, so they follow the curved biome borders. `FLUID_FILL` always uses the chunk's biome.

## Foliage

`"foliage"` places grass blades, sticks and other small blocks on top of the ground, after the trees. On the Surface, only the open ground gets it. In the other layers, every floor does. Rules are tried in order, and the first one that places its block wins:

```
"foliage": [
    {
        "block": "BASE_Wood_Stick",
        "on": ["BASE_Grass", "BASE_Dirt"],
        "under": ["BASE_Leaves"],
        "density": 0.04
    },
    {
        "block": "BASE_Stone_Pebble",
        "on": ["BASE_Stone", "BASE_Grass", "BASE_Dirt"],
        "near": ["BASE_Stone"],
        "nearDistance": 3,
        "density": 0.027
    },
    {
        "block": "BASE_Grass_Blade",
        "on": ["BASE_Grass", "BASE_Dirt"],
        "density": 0.4
    }
]
```

- `on`: the ground voxels it goes on. There must be air above them.
- `under` (optional): only counts the ground with one of these voxels somewhere above it.
- `near` and `nearDistance` (optional, Surface only): only counts the ground up to `nearDistance` blocks (1 to 16) from one of these voxels, where it shows on the surface. List the voxel in `on` too to also get the block on top of the rock.
- `density`: the share of that ground that gets the block, above 0 and at most 1.

Add a stick rule for every kind of tree the biome grows, and a pebble rule for every rock that shows on its ground. They go **before** the grass, or they only get the ground the grass left.

## Rock deposits

`rocks` (Surface and Underground only) sets how much of the biome's stone becomes deposits of each rock of *Generation/ROCKS.json*. `amount` is the real share of the stone, averaged over a big area: `0.10` is 10%. A single chunk can have much more or none, since rocks come in big deposits.

- The amounts of a biome can add up to 0.15 at most. Going over it is a load error.
- Rocks that aren't listed don't generate in the biome.
- On the Surface, the Base noise scales the amounts down with the `baseWeight` spline of each rock. That's how beaches get more Limestone and high inland gets more Gabbro, even inside the same biome. In the Underground the amounts are used as they are.
- The size and shape of the deposits are set in *ROCKS.json*, and are the same in every biome.
- Structures that should spawn inside the rocks, like ore veins, need them in their `overwriteBlocks`.

## Rock outcrops

`outcrops` (Surface only) sets which outcrops of *Generation/OUTCROPS.json* rise above the ground of the biome:

```json
"outcrops": [
    {"outcrop": "LIMESTONE_TOWERS", "chance": 0.25},
    {"outcrop": "GABBRO_TOR", "chance": 0.08}
]
```

`OASIS` is an outcrop too: a pond dug into the ground with a shore and a ring of grass, used by the Desert and the Savannah. Biomes that list it should also list the `BASE_Oasis_Trees` structure group, whose palms only grow on the grass of the oasis. Its sites skip uneven ground, so fewer cells get one than its chance says.

`STONE_BOULDER` is a single Stone boulder, mostly small and sometimes big, used by every land biome of the Surface but the Badlands. Its cells are 64 blocks wide, so its chances are per 64x64 cell: 0.35 makes boulders common, and 0.1 rare. Its sites skip ground near the sea, so boulders are never cut by the water.

- `chance` is the chance, from 0 to 1, that a cell of the outcrop's own grid has that outcrop. The cell size is the outcrop's `cellSize` in *OUTCROPS.json*. With 256-block cells, 0.25 is about one every 500 blocks inside the biome, and 0.05 one every 1100.
- Each outcrop rolls on its own grid, so the chances of a biome don't need to add up to 1 or less. To have an outcrop more often than once per cell, lower its `cellSize` (it must still fit the biggest outcrop, which the loader checks). That changes it in every biome, so lower its chances in the biomes that should keep their density.
- Outcrops never overlap: where two would, the one earlier in *OUTCROPS.json* stays.
- Outcrops that aren't listed don't spawn in the biome.

To add a new outcrop, like one made of another voxel:
1. Copy an entry of the `outcrops` list in *OUTCROPS.json* to the **end** of the list. Give it a new `name`, its voxel in `block` and the `style` that fits it best. Every field is commented in the file.
2. List its name in the `outcrops` of the biomes that should have it.
3. The outcrop and its boulders must fit in a cell. The loader checks it.

Structures that overwrite the voxel of an outcrop, like ore veins, can also spawn inside of it. Rock deposits of `ROCKS` don't reach above the ground of the terrain, so an outcrop made of the voxel they replace (Stone) stays pure, while the ground under it can still have deposits.

## PerlinWormCaves

`perlinWormCaves` sets how often each type of *Generation/PERLIN_WORM_CAVES.json* starts in the biome. PerlinWormCaves are tunnels that wander through the ground, with branches and rooms (see the PerlinWormCaves section of [World_Generation.md](../Game%20Details/World_Generation.md)). They are a separate system from the layer's NoiseCaves, which the biome doesn't control.

```json
"perlinWormCaves": [
    {"type": "CAVE_ENTRANCES", "chance": 0.5}
]
```

- `type` must be a type whose `layer` is the biome's layer. The loader checks it. `CAVE_ENTRANCES` starts on the Surface ground and may lead into the Underground, and `WINDING_PASSAGES` is an Underground network.
- `chance` is the chance, from 0 to 1, that a worm of that type exists when it starts in the biome. Each cell of the type's grid (its `cellSize`) rolls its own `count` of worms, and each worm rolls the chance of the biome at its start. Once started, a worm crosses biome borders freely.
- Each type rolls on its own, so the chances don't need to add up to 1 or less. Types that aren't listed never start in the biome, and the section can be left out.
- Cave Entrances never start at or below the sea, so ocean biomes don't need them.

## Cave decoration

`caveDecoration` covers the floors, walls and ceilings of the biome's caves (NoiseCaves and PerlinWormCaves). Its rules run after the caves are dug, in any layer but the Core, so they work on the Surface too, where the normal decoration runs before the caves. The snowy Surface biomes and the Ice Caves use it for their snow and ice:

```json
"caveDecoration": [
    {"faces": ["FLOOR", "WALL", "CEILING"], "replace": ["BASE_Stone", "BASE_Dirt"], "block": "BASE_Ice", "patch": [0.1, 0.18], "patchStep": 0.0799, "patchYStep": 1.279},
    {"faces": ["FLOOR", "WALL", "CEILING"], "replace": ["BASE_Stone", "BASE_Dirt"], "block": "BASE_Snow", "patch": [0, 0.28], "patchStep": 0.0799, "patchYStep": 1.279}
]
```

- `faces` is any of `FLOOR` (cave air above the voxel), `CEILING` (cave air below it) and `WALL` (cave air on one of its sides).
- `depth` (1 to 4, default 1) is how many voxels deep floors and ceilings are covered. Walls are always one voxel deep.
- `replace` lists the voxels that are covered, and `block` is what they become. `patch`, `patchStep` and `patchYStep` work like in the decoration rules. Without a patch, every face is covered.
- The first matching rule wins, so list the rarer voxel first (the ice above sits in the middle of the snow patches).
- **Keep Stone the main voxel of the caves.** Patch values aren't spread evenly: [0, 0.28] covers about 23% of the faces, [0.1, 0.18] about 9%, and [-0.33, 1] about 85% (see `PatchNoiseDistribution`). Aim for about a third in total.
- On the Surface, only air with ground above it counts as cave air, so cave entrances keep their natural ground up to where the cave gets a roof. Fluids never count, so flooded caves stay bare.
- Walls only see the air inside their chunk. Where a wall lies flat against a chunk border, a small spot of it can stay bare.
- Rock deposits run afterwards on the Surface and in the Underground, so they never replace the cover.

## Plateau

A Surface biome can flatten its peaks into a flat bed, like the mesas of the Badlands:

```json
"plateau": {
    "height": 205,
    "ease": 10
}
```

- The ground never rises above `height`. Ground up to `height - ease` is kept, the next `2*ease` blocks are squeezed into the last `ease` blocks, and anything higher becomes flat. `ease` 0 cuts the peaks flat.
- It changes the terrain height itself, so the decoration (covers, strata and their `maxDepth`), outcrops, caves and structures all follow the flat tops. Don't flatten peaks with `REPLACE` rules into Air: those can't lower the height map, so everything placed later floats.
- It ramps into the biomes around it over about a chunk, so borders with taller biomes are slopes, not walls.
- `height` must be above the sea level + 1 and below the `maxHeight` of *SURFACE.json*, and the easing can't start below the sea level. The loader checks it.
- Leave the section out for normal peaks.

## Checklist

1. The codename is at the end of *BIOME_LIST.txt*, and the JSON has the same name.
2. Every voxel is registered in *BLOCK_LIST.txt* or *OBJECT_LIST.txt*.
3. Every structure group exists in *World Generation/Structures/Group/STRUCTUREGROUPS.json*.
4. The ambience is registered in *Ambience/AMBIENT_LIST.txt* (see [add_new_ambient_profile.md](add_new_ambient_profile.md)).
5. If the biome has music, add its `name` to *Audio/BIOME_MUSIC_LIST*.
6. It has a stage for the Main Menu, `BASE_Menu_<Biome>` (see [add_new_menu_stage.md](add_new_menu_stage.md)). Without one, players who leave a world there see the Plains. It needs a new Client build.
7. With `"startingBiome": true`, its name is translated in *Localization/\<code\>/biomes.json* (`biome.<codename>.name`, not in English). Only give it to biomes with plenty of dry, solid ground, and that aren't rare: the Server only looks for them up to about 16 km from the origin.
8. Rebuild the Server: singleplayer runs the prebuilt Server, which keeps the old biomes otherwise. Biomes only appear in newly generated chunks.
