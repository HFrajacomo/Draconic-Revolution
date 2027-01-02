# World Saves

Interested in knowing how to the game saves your World and player data? Come with me, I'll show you.

## Regions and RegionFiles

We already defined a chunk as a 16x16 area that encompases all blocks in the Y axis. That's the sort of information we got to store in a file. Usually, if we save every single chunk we generate to the same file, it will get very big very quickly. Iterating over big files is a huge performance no no. In order to interate properly, without losing information or performance, we define a Region. **A Region is a 32x32 Chunk area**. Every Region should be able to take care of it's own chunks, thus, getting itself a brand unique file.

**The Region Data Files (.rdf)** is a file stored in the *World/(world_name)* folder. A world may have infinite .rdf files, each one associated to a quadrant region of the map. The structure of a .rdf file is as follows:

![](../RepoImages/RegionFile.png)

The first 20 bytes of every entry is a Header for a given chunk (`ChunkHeader`): `[Biome 1][Last Saved Time 7][Format 4 bits, StoredSize 20 bits][BlockSize 3][HPSize 3][StateSize 3]`. These are the chunk biome, the last simulation time it was saved (the in-game time minus every `SetTime` jump, see [World Data File](#world-data-file)), how the data is stored (`ChunkFormat`, see [Chunk Compression](#chunk-compression)), its size in the file, and the sizes of the compressed blocks, HP and States before being deflated. The image above still shows an older header.

As you can see, Chunk coordinates is not part of the data saved. So how will someone be able to load a specific chunk whenever the game needs it to? Simple, you don't. Not yet, I mean. Consider that we did add the chunk coordinates to the header of every chunk. To find the chunk you were looking for, you would have to read every header of the file, until you find the coordinates you were looking for. That's simply **way too slow!**

In order to do that correctly, we need a new type of file...

## Index File

An Index File (.ind) is a file that assigns a Chunk Code (8 bytes) to an Offset File Position (8 bytes). In a general case, every chunk in a region file gets an unique hash code (generated using Algebra tricks). The Offset File Position is the position of the .rdf file that the given chunk is stored.

![](../RepoImages/index.png)

In short, if you want to save a Chunk, we first generate its Chunk Code, based on its X and Z coordinates. Then, we save it to an big-enough empty space in the .rdf file and save this position to the Index file. Pretty cool, right?

So, have you found the problem yet? I said that the Chunk will be saved to the first big-enough empty space it finds. So, theoretically, if we add a new block to a chunk and make it grow in size, we would write the whole chunk all over again at the end of the file, right? **Wrong!** That would be stupid and would waste so much disk space...

In order to fix this problem, we need a new type of file...

## Hole Data File

The Hole Data File (.hle) was designed to help solving the fragmentation issue of the Region Files. The problem is described in the following image:

![](../RepoImages/hole.png)

In a way, the Hole Data File stores the position and size of every Memory Hole in the file. There is **a minimum of 1 Data Hole in every hole file**. This one, represents the End of File hole. Whenever a chunk becomes too big and can't be rewritten in place, the game will look for the next hole big enough to store the new Chunk data and it will mark the previous chunk position to be a Memory Hole.

Since an individual chunk isn't that heavy and newly generated chunks are extremely tiny in memory due to our **Compression Algorithm**, things shouldn't get too crazy. When they do, the player can defragment the world.

### Defragmenting

Singleplayer > Defragment ([Journal_Menus.md](Journal_Menus.md#defragment-world)) uses the `RegionDefragmenter` to write every Region that has holes again, with its chunks one right after the other. Only the Region Data Files are defragmented, not the ones of entities and containers. No Server can be running the world.

1. The chunks are copied to a new file (`.rdf.new`) in the order they have in the old one. The new Index has the position where **each chunk starts**.
2. The new Hole Data File only has the End of File hole, at the **end of the last chunk**. If it was at 0, the next chunk saved would be written over the first ones.
3. Only then the three files replace the old ones, which are kept as `.old` until all of them are in place, and come back if one can't be replaced.

A Region whose chunks can't be read, or that overlap each other, is left as it was, with a warning in the log.

## Chunk Compression

You all know what a pallete is, right? Given the color pallete example:

![](../RepoImages/pallete.png) 

Imagine that every chunk has a pallete. But not for colors... for blocks. A chunk has 65536 voxels, but usually less than 30 different blocks, and most voxels are the same as the one next to them. So, instead of storing every block (2 bytes each), `Compression` stores the pallete of the chunk once, and then **runs**: a position of the pallete, and how many voxels in a row have it.

The blocks, HP and States of a chunk are compressed (and decompressed) in parallel, straight from the chunk data, each one into its own stream:

| Part | Content |
|---|---|
| `[Count 2]` | Amount of different values |
| `[Values 2 each]` | The pallete, from the value with the most runs to the one with the least |
| Runs | In Y, X, Z order, `[pallete position 4 bits, length-1 4 bits]` |

- **Position 15** means that the real position is in the next byte. That's why the most common values come first: the first 15 fit in a single byte.
- **Length 15** means that the rest of the length is in the next bytes, 7 bits each. The highest bit of a byte is set when there's another one.
- **Count 1:** every voxel has that value, and there are no runs. An undamaged chunk stores its HP in 4 bytes, and `VoxelMetadata` keeps it uniform without expanding it.
- **Count 0:** there are more than 256 different values, so every voxel is stored with 2 bytes. It only limits the worst case.

For example, 140 voxels of Stone, with Stone in position 0, are `0F 7C`: position 0 and length 15, then the other 124. Two voxels of Coal in position 2 are a single byte, `21`.

**Deflate:** the same runs still repeat a lot (stone, coal, stone, coal...), so `RegionFileHandler` deflates the three streams together with the `ChunkDeflater`. If that doesn't make them smaller, they're stored as they are.

| `ChunkFormat` | Data in the file |
|---|---|
| 0, `FIXED_PALETTES` | Worlds saved before 2026-12-29. Only read, never written |
| 1, `RUNS` | The three streams, one after the other |
| 2, `DEFLATED_RUNS` | The same, deflated together. Almost every chunk |

Measured in 2,766 chunks of two worlds (Surface only), chunks take 21% of what they took with the fixed palletes: 1.5 KB instead of 7.2 KB on average.

**Old worlds** open normally. Each chunk is converted the next time it's saved. Until then, it's also compressed again whenever it's sent, since clients only know the current format. A world saved in the current format can't be opened by older builds.

**Fixed palletes:** before this format, every biome had a pallete written in `Compression.cs` (the `compressionPalette` of its JSON). Every run took 4 bytes, and blocks outside of the pallete (like ores) took 2 bytes per voxel. Those palletes are still needed to read old chunks and the files of structures, so **they must never change**. New blocks don't need to be in any of them.

**Damaged saves:** a chunk whose header isn't valid, or whose data can't be inflated, is generated again, with an error in the log.

**Full HP is always `65535` (`ushort.MaxValue`).** An undamaged chunk must have a single HP value to be stored as a uniform one. Generation starts every chunk at full HP. Structures place full HP too: structure files store it as 0, which `Structure.SetupAfterSerialize` turns into `65535`. Broken and replaced voxels go back to full HP (`VoxelMetadata.Reset`). 0 still reads as full HP, since a voxel at 0 HP breaks, so older saves load normally. `NormalizeHPJob` turns their 0s into `65535` when a chunk is compressed or decompressed, so their chunks shrink the next time they are saved. Before this, every ore vein, patch and tree left 0s among the `65535`s, and HP took about 40% of every chunk. The same compression is used to send chunks to the clients (see [Networking](Networking.md#chunk-synchronization)), so this also applies to the network.

## Write-Behind Saving

Saving a chunk (`RegionFileHandler.SaveChunk`) doesn't write it to disk right away. Every tick, under the `SERVER_CHUNK_SAVE_BUDGET_MS` time budget, saves go through these steps:

1. **Copy (main thread):** a queued chunk is copied into a free `ChunkSaveSlot` (there are `SERVER_SAVE_SLOTS`). A chunk saved many times while queued is only copied once, with its latest data.
2. **Compress (worker threads):** jobs turn the copy into runs and deflate it. They only use the buffers of the slot, never the chunk, so the chunk can change or be unloaded meanwhile.
3. **Write (main thread):** the result is written to the Region File. The main thread is the only one that writes to files and changes the Index and Hole Files.

A chunk is in at most one slot. If it's saved again while it's being compressed, the new save waits in the queue until the first one is written, so an old save never replaces a newer one.

A chunk that is unloaded before being copied stays in the queue. Its HP and State arrays go back to the `MetadataPool` once it's copied, or right away if it wasn't queued (`RegionFileHandler.RetireChunk`).

The game always sees saved data, as if it was written immediately:

- Reading a chunk from disk (`LoadChunk`, `IsIndexed`, `GetsNeedGeneration`) writes the queued save of that chunk first, waiting for it to be compressed.
- Hole and Index files of the regions touched by written chunks are rewritten once at the end of every batch of writes, instead of once per chunk.
- Every queued chunk is written when the RegionFileHandler is closed and when the application quits.

The trade-off is that, if the Server crashes, chunks saved in the last moments may not be on disk.

## Asynchronous Reads

Chunks are read from disk by the `ChunkReader`, a background thread, so loading them doesn't stall the Server:

1. The main thread finds where the chunk and its entities are stored (the Index Files are in memory) and queues a read request. Queued saves of that chunk are written first, so the read gets its latest data.
2. The `ChunkReader` reads the chunk header, its compressed data and its entity data with its own read-only file streams, and inflates the chunk. It also keeps the deflated data, which dedicated Servers send to clients as it is (see [Networking](Networking.md#chunk-synchronization)). Region files are opened with `FileShare.Read` so both can be open at the same time.
3. The main thread decompresses the chunk, recreates its entities and sends it to the clients waiting for it.

While a chunk is being read, its queued saves are held back, since saving it may move it to another position of the file. At most `SERVER_MAX_PENDING_READS` chunks are read at the same time. Reads requested in a tick are usually finished and loaded in that same tick, within the load time budget.

## Entity Files

The entities of a chunk (dropped items and MOBs; players are saved in their own files) are saved by the `EntityFileHandler` with the Region logic: every Region has an **Entity Data File (.edf)** with its index and hole files, named `e{RegionX}x{RegionZ}_{Layer}`. A chunk's entry is `[Size 4]` followed by one record per entity, each starting with its `EntityType`. Entities that were already removed (`markedForDelete`, like an item flying to a player) aren't saved. Neither are entities whose definition has `"onUnload": "DESPAWN"` when their chunk leaves every player's render distance (`SaveChunkEntities(..., releasing:true)` from `UnloadChunk` and `ReleaseChunk`): they're deleted instead. They are saved on shutdown (`ForceUnloadAll`) and while their chunk stays loaded for other players.

| Record | Layout |
|---|---|
| DROP, item | `[DROP][ITEM][State 1][ItemID 2][Amount 1][Age 4][Pos 12]` |
| DROP, weapon | `[DROP][WEAPON][State 1][ItemID 2][Wear 4][RefineLevel 1][Enchantment 1][Age 4][Pos 12]` |
| DROP, sub-weapon | `[DROP][SUBWEAPON][State 1][ItemID 2][Wear 4][Amount 1][Age 4][Pos 12]` |
| MOB | `[MOB][RecordLength 2][DefinitionID 2][Pos 12][Yaw 2][Age 4][Health 2][Mana 2][Power 2][Sanity 2][Protection 2][Poise 2]` |

- **Ages** are in ticks of `TimeOfDay.tickRate`. When a chunk is loaded, the time it spent unloaded is added, and entities past their lifespan aren't recreated.
- **Wear** is the durability a weapon lost: 0 is a new one. Player inventories and containers keep it the same way.
- **State** of a drop is 1 when it was resting.
- **MOB records** start with the number of bytes after the length (32 now), so later fields (inventory) can be appended: readers use the fields they know and skip the rest. The six bars are the current values of the MOB's `MonsterSheet`; their maximums come from the definition, so saved values are clamped to them. Records saved before the bars existed (20 bytes) load with full bars. A record with an unknown `DefinitionID` (its line in `ENTITY_LIST`), or one that isn't a MOB definition, is skipped. A loaded MOB starts in the `initialState` of its brain, with no target or path.

## Container Files

The items inside containers (chests and other voxels with `VX_ContainerBehaviour`) are saved by the `ContainerFileHandler`, using the same Region logic: every Region has its own **Container Data File (.cdf)**, **Container Index File (.cind)** and **Container Hole File (.chle)**, named `c{RegionX}x{RegionZ}_{Layer}`.

Each container has its own entry, so it can be found with the ChunkPos and the position of its voxel inside the chunk:

- The key of a container is `((localChunkZ * 32 + localChunkX) << 16) | voxelIndex`, where the local chunk coordinates are relative to the Region and `voxelIndex = x + z*16 + y*256`.
- An entry is `[Size 4][InventoryType 1]` followed by every slot of the container, written by `InventorySlotCodec` (the `MemoryStorageType` layout of player inventories).
- Entries are rewritten in place when they still fit, and otherwise moved to a hole big enough for them. Containers that become empty have their entry removed, and placing a container deletes any entry left in its position.
- Containers are written as soon as a change is applied, so they don't need to be flushed when the Server closes.

Index files of Regions are read and written in batches, so a Region can have any amount of entries.

## World Data File

Every world has a **World Data File (world.wdat)** with its seed, the in-game time, the **world spawn**, the forced weather and the clock shift:

`[Seed 4][Day 4][Hour 1][Minute 1][Tick 1][HasSpawn 1][SpawnX 4][SpawnZ 4][HasWeather 1][WeatherState 1][WeatherStart 8][WeatherEnd 8][ClockShift 8]`

The file is saved every `SERVER_WORLD_SAVE_INTERVAL_SECONDS` (1 second), when the Server closes, and right after the world spawn is found or a command changes the time or the weather. It always has the same size and is written over the last save. It must never be emptied first: a Server that is killed at that moment would leave a world without its seed.

Worlds created by the menu (`CreateWorldFile`) only have the seed and the time. Older files may end after the time or after the spawn. Missing blocks are read only when present, keep their defaults (no spawn, no forced weather, a clock shift of 0) and are written the next time the file is saved.

- **Forced weather**: the `WeatherOverride` of the `SetWeather` command, with its start and end in absolute world minutes. Expired ones are saved as no forced weather.
- **Clock shift**: the sum of every `SetTime` jump, in ticks (`TimeOfDay.clockShiftTicks`). The clock minus the shift is the simulation time, which never jumps. Block updates and the **Last Saved Time** of chunk headers use it, so a `SetTime` never fast-forwards nor rewinds them. See [Admin Console](Admin_Console.md#settime).

The world spawn is the Surface voxel column where players spawn the first time they join the world. It's found by the `SpawnFinder` when the first new player joins: the closest column to the search origin, within `SPAWN_SEARCH_RADIUS` blocks, whose top is solid ground. Air and voxels that don't add to the collider (grass, flowers, leaves) are skipped, a liquid rejects the column and the first voxel that adds to the collider is its ground. Chunks that weren't generated are only generated for the search if their predicted terrain (`WorldGenerator.PredictSurfaceHeightMap`) has dry land, or if their biomes can freeze the sea (`WorldGenerator.CanCoverSea`), so oceans aren't generated just to be checked.

The world spawn is checked again whenever a new player is created, and searched again if it stopped being solid ground (flooded or dug out). If no column is found, players spawn over the topmost voxel of the search origin and nothing is saved.

**Search origin:** the world origin (0, 0), unless the world has a **starting biome** (the `startingBiome` rule below, picked in Create New World). The terrain and the coordinates of a seed never change with it, only where the search starts:

1. `WorldGenerator.TryFindBiome` tests one of every `STARTING_BIOME_SEARCH_STEP` chunks, in square rings that grow from (0, 0) up to `STARTING_BIOME_SEARCH_RADIUS` chunks. It only samples the biome noise, so no chunk is generated. The first chunk with the same biome `STARTING_BIOME_MARGIN` chunks around it becomes the search origin, or the first one of the biome if none has it.
2. Only chunks of that biome are searched for solid ground. If they have none within the radius, every biome is.
3. If the biome isn't found, a warning is logged and the search starts at (0, 0).

This only runs when a spawn has to be searched, so usually once per world. In a simulation of 11,500 seeds, every land biome of the Surface was found, usually 0.6 to 2.7 km from the origin and at most 13 km.

## World Rules

Every world has a **`rules.cfg`** in its folder with the rules that change gameplay for that world. It's plain text, one `key=value` per line, and `#` starts a comment. `WorldRules` (owned by `ChunkLoader_Server`) reads it when the world opens and writes it with the defaults, each with a comment, when it's missing. It's the same in singleplayer and on dedicated servers. Unknown keys are logged and ignored, and missing ones keep their defaults.

| Rule | Default | Effect |
|---|---|---|
| `mobVoxelDamage` | `true` | Attacks by non-players (monster slashes, goblin rocks) may damage voxels. With `false`, only players' attacks do (see [Combat.md](Combat.md#voxel-damage)) |
| `startingBiome` | `none` | Codename of the biome the world spawn is searched in, like `BASE_Desert`: any with `"startingBiome": true` in its JSON. Written by Create New World. It has no effect once the world spawn was found, unless that one stops being solid ground. On a dedicated server, set it in `rules.cfg` before the first player joins |

The `Rules` and `SetRule` admin commands list and change them; `SetRule` saves the file at once. See [Admin Console](Admin_Console.md#commands).

# Congratulations

Now you know a little bit more about Disk Space management and what was used in order to save everything you see and do!