# Entity Spawning

Natural spawning fills the world with MOBs around players. It runs only on the Server (`SpawnScheduler`, ticked by `EntityHandler_Server` after the entities), and every spawned MOB is an ordinary MOB: it reaches clients with `MOBSPAWN` and follows its definition's `onUnload` when its chunk unloads (see [Entity_AI.md](Entity_AI.md)).

All tuning is in JSON:
- `Assets/Resources/Spawning/SPAWNING.json`: global settings and the categories.
- `Assets/Resources/Spawning/Tables/*.json`: spawn tables, registered in `SPAWN_TABLE_LIST.txt`.
- The `spawnCategory` of each MOB definition.

To add a table, follow [SOPs/add_new_spawn_table.md](../SOPs/add_new_spawn_table.md). Tables and `SPAWNING.json` can be edited in the browser with the AI Editor ([AI_Editor.md](AI_Editor.md)).

## Concepts

- **Category:** `HOSTILE`, `PASSIVE`, `AMBIENT` or `AQUATIC` (`SpawnCategory`). Each category has its own cap, rate and noise, so monsters and animals never crowd each other out. A MOB counts in the category of its `spawnCategory`.
- **Region:** `regionChunks` × `regionChunks` chunks of one layer (32 × 32 = 512 × 512 blocks). Every region takes **one table per category**.
- **Spawn cell:** `cellChunks` × `cellChunks` chunks of one layer (4 × 4 = 64 × 64 blocks). Populations are counted and capped per cell. `regionChunks` must be a multiple of `cellChunks`, so a cell never crosses regions.
- **Active cell:** a cell at most `playerRadiusCells` (2) cells from the cell a player stands in, on the player's layer, with at least one chunk that some client has loaded. It's a square of cells (5×5 with 2, 320×320 blocks), so MOBs spawn at most 2 to 3 cells (128 to 192 blocks) from the player along each axis, however big the render distance is. Only active cells spawn, and players standing together share them, so two players don't double the monsters.

## Picking a region's table

Tables are picked the same way biomes are picked from climate boxes (`SpawnRegions`):

1. Each category has two noises, **danger** and **wildness**, from 0 to 1. They're sampled at the centre of the region. `noiseScale` is the size of the noise in regions: bigger values make larger areas with the same table.
2. Every table of the category and layer declares one or more boxes in those two noises. The box with the highest `priority` that holds the region's values wins. If no box holds them, the nearest box wins.
3. Neighbouring regions have similar noise values (about 0.08 apart on average with `noiseScale` 4), so tables whose boxes touch end up next to each other. That's how proximity is designed: put tables that should border each other next to each other in noise space.

The noise is a seeded value noise of its own (2 octaves, smoothstep), made from the world seed. It's the same on every run of a world and doesn't depend on the order regions are visited in, so nothing is saved. Results are cached for the session.

Values near 0.5 are the most common. With `noiseScale` 4, about 10% of the regions are below 0.27, 25% below 0.37, 50% below 0.5, 75% below 0.63 and 90% below 0.73. Size boxes with that in mind: a box at the extremes is rare.

A layer with no table of a category never spawns that category, and it earns no attempts for it.

The AI Editor's *Noise map* tab draws this: the danger × wildness chart of a layer and category with every table's boxes (editable), and a world preview of the regions for a seed. See [AI_Editor.md](AI_Editor.md).

## Border blending

Near a region border, closer than `blendBlocks` (64), an attempt uses the table of the region across the nearest border with a chance of `0.5 × (1 − distance / blendBlocks)`. At the border both sides mix evenly, and the mix fades out over `blendBlocks`, so there are no hard 512-block edges. Only the nearest border counts (at a corner, the closer of the two).

## Attempts

Every tick, each category earns `active cells × attemptsPerCellPerMinute / (60 × 40)` attempts, counting only the cells of layers that have tables of the category. At most `maxAttemptsPerTick` attempts run in a tick, taken from the categories in turn. Unspent attempts are kept up to that limit, and attempts beyond it are dropped. Failed attempts are lost, so `attemptsPerCellPerMinute` is the most the rate can be, not the rate MOBs appear at.

One attempt:

1. Picks a random active cell, and stops if the cell already holds `capPerCell` MOBs of the category. Every MOB of the category counts, also the ones spawned by commands.
2. Picks a random loaded chunk of the cell and a random column in it.
3. Picks the column's table (blended near borders) and a rule by `weight`. Empty tables end the attempt.
4. Stops if the rule's own `capPerCell` (MOBs of that entity in the cell) is reached.
5. Looks for a spot that fits the rule's `placement` (below), reading only loaded chunks.
6. Rejects spots closer than `minPlayerDistance` to any player.
7. Tests the rule's conditions.
8. Spawns the group: `groupMin` to `groupMax` MOBs, cut down to what the caps allow. The first one stands at the spot, the others within `groupRadius` of it, each on a spot of its own that passes the same tests. Each gets a random facing.

### Placement

The search uses the voxel classes of the pathfinder (`NavTables`): solid voxels are the ones players collide with, and room for the body means no solid and no liquid voxel over the hitbox height.

| Placement | Spot |
|---|---|
| `GROUND` | From a random height up to one above the column's highest voxel, down at most 16 voxels, the first solid voxel with room for the body above it. Can be in caves |
| `SURFACE` | Standing on the column's highest solid and opaque voxel, with room for the body: the top of the terrain, never in caves. Leaves aren't solid and see-through solids (glass, ice) aren't ground, so a MOB can spawn under a tree but not on it. Water over the ground fails. Only in tables of the `SURFACE` layer |
| `AIR` | A random height up to 16 above the column's highest voxel, with room for the body and nothing solid right under it |
| `LIQUID` | From a random height up to the column's highest voxel, down at most 16 voxels, the first spot where the whole body is in liquid |

A `Height` condition at the top level of a rule's conditions also limits the heights the search uses, so cave monsters don't waste attempts on the surface.

Group members look for their spots from 2 above to 4 below the first MOB. A group near a cell edge can put members in the next cell; caps are counted in the cell of the first MOB.

## Conditions

A rule's `conditions` are polymorphic elements with a `"type"` (created by `AITypeRegistry.CreateSpawnCondition`). They are ANDed. At load they're sorted cheapest first, so the light estimate only runs for spots that passed every other condition.

| Type | Fields | Passes when |
|---|---|---|
| `Biome` | `biomes`: codenames of `BIOME_LIST` | The chunk's biome is one of them |
| `Height` | `min`, `max` | The feet are between them (included), counted inside the layer: 0 is the bottom voxel of the layer and 255 its top |
| `TimeOfDay` | `from`, `to`: `"HH:MM"` | The Server's clock is from `from` (included) to `to` (excluded). A range that ends before it starts goes past midnight |
| `GroundBlock` | `blocks`: codenames of blocks or objects | The voxel under the feet is one of them. Only `GROUND` and `SURFACE` placements pass |
| `Light` | `naturalMin`, `naturalMax`, `extraMin`, `extraMax` (0 to 15) | The estimated light is in both ranges. Left out keys keep the whole range |
| `Any` | `conditions` | At least one of its conditions passes |
| `Not` | `condition` | Its condition fails |

Natural light doesn't change with the time of day (it's how much sky a voxel sees). Use `TimeOfDay` for day and night, and `Light` for dark places.

## Light estimate

The Server has no voxel light: only clients run the `LightingSystem`. `SpawnLight` estimates both light levels from the chunks within 15 blocks:

- **Natural:** only on the Surface layer (sky shafts into deeper layers are ignored). 15 above the highest opaque voxel of the column. Below it, the best of every column within 15 blocks (Manhattan) of `15 − (horizontal distance + depth under that column's highest opaque voxel)`: sky light spreading sideways and down.
- **Extra:** the best of every light emitter (`luminosity`) within 15 blocks of `level − Manhattan distance`.

It's an approximation: walls don't stop the spread, so light can reach around corners where clients would see darkness. Transparent voxels such as leaves let sky light through, and emitters whose light depends on their state count as always lit.

Each chunk is read once into `SpawnChunkHints`: the highest opaque voxel of each column, and its emitters sorted by height. The hints are read again when the chunk's change version moves (a voxel was placed or broken) or the chunk was replaced, and dropped when it unloads. Only chunks where a `Light` condition ran have hints.

## Loading

`SpawnLoader` runs after the `EntityLoader`, on both builds, so content errors also stop the client:

- `Load` reads `SPAWNING.json` and every listed table. File names must match the `name` fields.
- `RunPostDeserializationRoutine` checks every rule (the entity exists, is a MOB, has a `spawnCategory` equal to the table's category, ranges are valid), resolves biome and voxel names and builds the luminosity table.

Every mistake stops loading with a `DeserializationErrorException` that names the file and the element. Unknown keys log a warning, since they're usually typos.

The `SpawnScheduler` is made on the first entity tick after the world is initialized, since its regions come from the world seed.

## Classes

| Class | Role |
|---|---|
| `SpawningConfig`, `SpawnCategoryDef` | `SPAWNING.json` |
| `SpawnTable`, `SpawnNoiseBox`, `SpawnRule` | A table, its boxes and its rules |
| `SpawnCondition`, `SC_*` | Conditions |
| `SpawnContext` | The spot being tested. One instance is reused, and its light is estimated only when asked |
| `SpawnRegions` | Noise, table selection, blending, cache |
| `SpawnScheduler`, `SpawnCell` | Active cells, attempts, placement, groups, statistics |
| `SpawnLight`, `SpawnChunkHints`, `SpawnLightEmitter` | The light estimate |
| `SpawnLoader` | Loading and validation |
| `SpawnInfoCommand` | The `SpawnInfo` console command (see [Admin_Console.md](Admin_Console.md)) |

## Performance

- Per tick: at most `maxAttemptsPerTick` (8) attempts; usually 0 or 1. With 30 active cells, HOSTILE makes about 3 attempts a second.
- One attempt: the cell count (16 chunk lookups), a cached table lookup, a column scan (at most 256 voxels of one chunk array), a placement search of at most 16 voxels (none for `SURFACE`, which checks one spot) and the conditions. The light estimate (at most 961 column reads and the emitters within 15 heights) only runs for spots that passed everything else.
- Chunk hints: one pass over a chunk's voxels (about 0.2–0.5 ms) per chunk version where light is tested, about 0.5 KB plus 4 bytes per emitter.
- Active cells: rebuilt once a second from the players' cells: (2 × `playerRadiusCells` + 1)² cells per player, each checking its 16 chunks in `loadedChunks` (400 lookups per player with 2), with pooled cells. The cost doesn't grow with the render distance.
- Region tables: 4 noise lookups and the box selection per new region and category, then cached.
- Nothing allocates per attempt. Spawns use the normal `MOBSPAWN`, and nothing new is saved.

## Later additions

- A `Weather` condition (the Server can evaluate the seeded `WeatherCast`) and moon phases.
- Spawners placed by structures (camps, dungeons).
