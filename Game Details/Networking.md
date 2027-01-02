# Networking

Draconic Revolution uses its own TCP protocol (`System.Net.Sockets`). Even singleplayer runs a local Server process that the Client connects to.
Client and Server are always built together from the same project, so message layouts and `NetCode` values can change freely between versions.

The local Server is started by `Redirector` through `LocalServerLauncher`, in the Editor and in builds alike. It calls kernel32's `CreateProcessW` with `CREATE_NO_WINDOW`, so `Server.exe` (a console-subsystem Dedicated Server build) gets a console with no window, and the game never loses focus. `System.Diagnostics.Process` is not used because IL2CPP did not support it, but a `DllImport` is compiled into a direct native call. In builds only, if that call fails, `Redirector` logs a warning and falls back to the old launcher: `invisLaunchHelper.bat`, written by `EnvironmentVariablesCentral`, which opens cmd and PowerShell windows. The world name is passed quoted, so names with spaces work. The Server is started headless with `-batchmode -nographics -Local -World <name>`, so it never creates a graphics device of its own that competes with the Client for the GPU. Server code must not need a GPU: rendering, textures and graphics buffers stay behind `isClient`. Headless, `FPSLimiter` turns vSync off so its `targetFrameRate` caps the Server's ticks. Once the player is in the world, a local Server keeps only `SERVER_LOCAL_WORKER_SHARE` of its job workers (`Server.LimitWorkers`), so generating land doesn't take the cores that build the Client's chunks.

## Classes

| Class | Role |
|---|---|
| [NetConnection](../Assets/Scripts/Networking/NetConnection.cs) | A single TCP connection. Streams frames in and out of a socket. Used by Client, Server (one per peer) and InfoClient |
| [NetMessage](../Assets/Scripts/Networking/NetMessage.cs) | Builds outgoing messages and wraps received ones. Holds the `NetCode` enum |
| [NetDecoder](../Assets/Scripts/Networking/NetDecoder.cs) | Binary encoding. Also used by save files |
| [NetBufferPool](../Assets/Scripts/Networking/NetBufferPool.cs) | Pool of the arrays that hold received frames |
| [Client](../Assets/Scripts/Networking/Client.cs) | Game client. Owned by the `ChunkLoader` |
| [Server](../Assets/Scripts/Networking/Server.cs) | Authoritative state. Owned by the `ChunkLoader_Server` |
| [InfoClient](../Assets/Scripts/Networking/InfoClient.cs) | Short connection made in the Menu to check the player's character before loading a world |
| [ChunkStreamer](../Assets/Scripts/Networking/ChunkStreamer.cs) | Pushes the chunks of every client's StreamWindow |
| [ChunkChangeSet](../Assets/Scripts/Networking/ChunkChangeSet.cs) | Voxels of a loaded Server chunk that changed since they were sent |
| [ChunkPayloadCache](../Assets/Scripts/Networking/ChunkPayloadCache.cs) | Compressed `SENDCHUNK` messages, reused while their chunk doesn't change |
| [ChunkDeflater](../Assets/Scripts/Networking/ChunkDeflater.cs) | Deflates and inflates chunk messages of dedicated Servers |
| [EntityUpdateBatcher](../Assets/Scripts/Networking/EntityUpdateBatcher.cs) | Groups the movement of entities into one `ENTITYUPDATES` message per client per frame |
| [ServerLogForwarder](../Assets/Scripts/Networking/ServerLogForwarder.cs) | Sends the logs of a local Server to the [Admin Console](Admin_Console.md) of its player |

## Frames

Every message is sent as a frame: a 4-byte big-endian length, followed by the message. The first byte of a message is its `NetCode`.
Frames bigger than `Constants.NET_MAX_FRAME_SIZE` (or with a length of zero or less) are a protocol violation and close the connection.

## Threading

- **Receiving** runs in IO threads (`SocketAsyncEventArgs`). Every complete frame in the receive buffer is copied into an array rented from `NetBufferPool` and queued in the owner's `ConcurrentQueue<NetMessage>`.
- **Handling** runs in the main thread. The Client handles its queue in `ChunkLoader.HandleClientCommunication`, the Server in `Server.ProcessIncoming` (called by `ChunkLoader_Server.Update`), and InfoClient in `InfoClient.Update` (called by `Redirector`).
- **Sending** is main-thread only. `Send` copies the message into the connection's back buffer, without any socket call. `Flush` writes everything queued in a single async send, and is called once per frame in `LateUpdate` (`ChunkLoader.LateUpdate` → `Client.Flush`, `ChunkLoader_Server.LateUpdate` → `Server.LateTick`). Messages sent after that are written in the next frame.
- Messages are built in the static `NetMessage` buffer, so a message must be sent right after being built. Sending to many clients is one copy per client.
- When a connection is closed by the peer or by an error, a single **close event** (a `NetMessage` without data, `IsCloseEvent()`) is queued after its last messages, so it's handled in order.
- Server connection state (`connections`, `temporaryConnections`) is only touched by the main thread. Accepted sockets are queued by the IO thread and started in `ProcessIncoming`.

### Received buffers

Received arrays come from a pool and are usually **bigger than the message**. Handlers must use `NetMessage.GetSize()` and never `data.Length`.
Arrays are given back to the pool once the message is handled. The only exception is chunk data (`SENDCHUNK`/`STREAMCHUNK`), which the `ChunkLoader` keeps in `toLoad` and gives back after decompressing or discarding it.
Code that keeps a received array after its handler returns must take it out of that flow the same way.

## Connections

1. The Server accepts a socket and gives it a **temporary ID**. It sends `ACCEPTEDCONNECT`.
2. Temporary connections can only send `SENDCLIENTINFO`, `REQUESTCHARACTEREXISTENCE`, `SENDCHARSHEET`, `DISCONNECTINFO` and `HEARTBEAT`. `SENDCHARSHEET` is only accepted here (character creation): the Server refuses it from connected players, since it owns their health and stats.
3. `SENDCLIENTINFO` assigns the AccountID to the connection. The same connection keeps receiving, so messages after it are handled with the AccountID.
4. InfoClient connections end with `DISCONNECTINFO`.

**Heartbeats and timeouts:** any received frame counts as activity. A `HEARTBEAT` is only sent when nothing else was sent for `NET_HEARTBEAT_INTERVAL_SECONDS`.
Clients disconnect after `NET_CLIENT_TIMEOUT_SECONDS` without receiving anything. The Server drops clients after `NET_SERVER_TIMEOUT_SECONDS`, and temporary connections after `NET_TEMPORARY_TIMEOUT_SECONDS`.

**Backpressure:** a connection with more than `NET_MAX_PENDING_BYTES` unsent is closed. The `ChunkStreamer` stops streaming to a client while it has more than `NET_STREAM_MAX_PENDING_BYTES` unsent, but in dedicated Servers the limit of bytes in flight (see [Chunk synchronization](#chunk-synchronization)) stops it much sooner.

## Entity IDs

Players are identified in the network by a **NetID**, a `uint` given by the Server for the session (`Server.GetPlayerNetID`). It's informed to its owner in `SENDSERVERINFO`.

**Spawn position:** players joining the world for the first time spawn over the world spawn (`SpawnFinder`, see [World Saves](World_Save.md#world-data-file)). Before sending `SENDSERVERINFO`, the Server runs `Server.ResolveSpawn`. If the player's `PlayerHitbox` at their saved position overlaps a voxel that adds to the terrain collider (`VoxelLoader.CheckAddsToCollider`), they're moved up their voxel column to the lowest spot with 2 free voxels, centered on it. Chunks needed for the check are loaded on the spot (`ChunkLoader_Server.IsCollidableAt`).
Clients map NetIDs to AccountIDs when they receive `PLAYERSPAWN`, and forget them on `ENTITYDELETE`/`ENTITYDELETEBATCH`.
Dropped items and MOBs use their entity code (`uint`).

Messages about an entity a client doesn't know are ignored, so an entity must be spawned before its other messages are sent:
- `PLAYERSPAWN` is sent whenever a client starts seeing a player (`Server.ShowPlayerTo`), followed by snapshots of its item in hand, BattleStyle, attachment anchors, animations, animator parameters, looping SFX, VFX and moving voxel light.

Only the latest animation state of each layer is kept, so effects created by Animation Events (SFX, VFX and moving voxel lights, like a lit torch) can't be rebuilt by replaying animations. They are **owner-authoritative**: only the owner runs those events and sends `ENTITYSFX`/`ENTITYVFX`/`ENTITYVOXELLIGHT`. The Server tracks the active ones and other clients rebuild them in the player model (`EntityHandler.PlayerSFX`/`PlayerVFX`/`PlayerVoxelLight`). VFX and anchored SFX are children of attachments, so both the Server and clients forget them, together with the moving voxel light, whenever attachments are reset by a BattleStyle or carry style change (style changes always sheathe the weapon).

Since attachment switches and weapon effects come from the events of the owner's Third Person `Weapon Sheathe`/`Weapon Unsheathe` clips, those states are played explicitly from code (`PlayerActionController.ForceSheathe`) instead of being reached through Animator transitions, so they always run no matter what the Base layer was doing. Skipped events would leave effects behind forever, so the owner also protects them:
- Style changes and Unsheathes requested while a Sheathe is still playing (`IsSheathePending`) are queued and run by `TrackSheathe` once both animators finished it, since swapping controllers or cutting the state would drop its pending events.
- The owner keeps every effect its Animation Events created (`OwnedAnimationEffects`, filled by the `AN_*` behaviours). They are removed, sending `DESTROY` for the ones the Server knows of, whenever a style is applied (`ForceUseStyle`) and when a Sheathe ends with the weapon sheathed.
- `DROPSPAWN` and `MOBSPAWN` are built by the entity itself (`AbstractAI.TryBuildSpawnMessage`). They're sent when the entity is created (`EntityHandler_Server.AddItem`/`SpawnMob`, through `Server.BroadcastEntitySpawn`), when a chunk is sent to a client (`EntityHandler_Server.GetNetworkedEntitiesInChunk`), and to the clients that only see the new chunk of an entity that moved between chunks (`Server.MoveEntityBetweenChunks`, which deletes it for the clients that only see the old one). MOBs loaded from a save aren't broadcast: the chunk they're in isn't sent yet.

**Movement** is not sent right away. Moved players (`CLIENTPLAYERPOSITION`), drops and MOBs (`Server.MarkEntityMoved`) are collected during the frame and sent in `LateTick` as a single `ENTITYUPDATES` message per client. Every entry keeps the timestamp of its movement, used by `SmoothMovement` for snapshot interpolation. Players use the clock of their own client. Drops and MOBs use the time simulated by the entity tick (`TimeOfDay.GetEntityTimestamp`), and not the time of the frame, since a frame runs 0, 1 or more ticks and entities would look faster and slower than they are. `DROPSPAWN` and `MOBSPAWN` must use the same clock, since clients compare them with the movement that follows. A MOB is also sent when only its flags change (it stopped or landed in place, `MobAI.OnTickEnd`).

**MOB brain states.** Clients show a MOB's stance and face from its brain state (see [Entity_AI.md](Entity_AI.md#monster-visuals)). `MOBSPAWN` carries the current state, and `MobAI.OnTickEnd` sends `MOBSTATE` to the clients that see the MOB's chunk (`Server.SendToClients`) only when the state changed since the last one sent. A state index is one byte, so a brain with a model has at most 256 states.

**MOB health.** `MOBSPAWN` also carries the current and maximum health and poise of the MOB's `MonsterSheet`. `MobAI.SendBars` sends `MOBHEALTH` to the clients that see its chunk when any of them changed since the last one sent; `CombatSystem` calls it for every entity whose bars changed, even asleep. A poise-only change is sent at most every 4 ticks. Clients keep the values in the MOB's `MobVisual` for its health bar, and show its hurt face when health goes down.

**MOB targets.** `MOBSPAWN` carries the AccountID of the player the MOB targets (0 for none), and `MobAI.OnTickEnd` sends `MOBTARGET` when it changes. A client shows the health bar of a MOB that targets it.

**Player bars.** `PlayerAI.SendBars` sends `PLAYERBARS` (health and poise) to the player's own client when they change, the same way. The client updates its `CharacterSheet` and the HUD. See [Combat.md](Combat.md#health-bars).

**Player death.** `PLAYERDEATH` starts the death screen on the dead player's client, `RESPAWNREQUEST` asks to respawn sooner, and `PLAYERRESPAWN` teleports the client to the spawn. While a player is dead, the Server ignores its world and inventory actions, and after a respawn it ignores its positions until one comes from near the spawn. See [Combat.md](Combat.md#player-death).

**Combat** (see [Combat.md](Combat.md)). The Server resolves every hit:
- **`PLAYERATTACK`:** the client sends it when a swing of its battle style lands (the `AN_AttackHitBehaviour` event). It carries the attack code (the line in `ATTACK_LIST.txt`, the same on both builds), the aim and the voxel under the crosshair. `Server.PlayerAttack` checks the attack against the player's battle style and its cooldown, then resolves it from the player's Server position. The voxel is only a claim: it's damaged only when the swing hit no entity, after the Server checked its reach and sight. This is also how players mine: clients never send block damage.
- **`PROJSPAWN` / `PROJEND`:** sent to the clients that have the chunk a projectile was launched from. Clients fly it themselves from its launch point and velocity, so there are no per-tick updates.
- **`THROWITEM` / `THROWDENIED`:** a player throws an item of its inventory. The client uses it up at once, and the Server gives it back with `THROWDENIED` if it refuses the throw. See [Combat.md](Combat.md#throwing-items).
- **`BLOCKDAMAGE`:** Server → client only: a voxel's new HP after an attack damaged it (`VoxelDamageApplier`).
- **`ATTACKHIT`:** Server → client only: an attack damaged a creature or a voxel (`CombatSystem.Hit`/`HitVoxel`), one per target. Clients that have the chunk play the attack's hit sound (`CombatSoundPlayer`). Heals send nothing. See [Combat_Sounds.md](Combat_Sounds.md).
- **`PLAYERHURT`:** Server → client only: a player lost health to a hit (`CombatSystem.Finish`) or died (`CombatSystem.Kill`), at most one per player per tick. Clients that have the chunk play its hurt or death sound.
- **`WEAPONBREAK`:** Server → client only: the weapon of a player lost the last of its durability (`Server.WearWeapon`), once per weapon. Clients that have the player's chunk play its sound. The owner also gets the `WEAPONWEAR` of that hit.
- **`ITEMPICKUP`:** Server → client only: an entity took a dropped item, all of it or a part (`DroppedItemAI.SendPickup`). Clients that have the chunk play its sound (`ItemSoundPlayer`). See [Item_Sounds.md](Item_Sounds.md).
- **`MOBANIM`:** sent to the clients that see the MOB's chunk when a monster's `Attack` action starts a swing. Clients play that animator state once, then go back to the stance.
- **`PLAYERKNOCKBACK`:** sent only to the player that was hit. Its client calls `PlayerMovement.AddKnockback`.

**Crafting.** Before an order starts, the client sends `CRAFTREQUEST` with the whole recipe as a text, and the Server answers `CRAFTANSWER`: allowed only if it has exactly the same one. The request ID lets the client ignore answers to orders it gave up on. See [Crafting.md](Crafting.md#the-server).

**Skills.** Two messages go only to the player who mines a voxel that is in a node of a skill tree (`Resources/Skills/`). `SKILLEXP` has the new level and EXP of the skill, sent when the voxel breaks and gives EXP (`Server.TryExtract`). `EXTRACTDENIED` is sent on every hit when the player's level is too low for the voxel to drop anything (`Server.WarnExtract`). The client has the same trees, so the voxel is enough for it to write which skill and level are missing. `TAKEPRODIGY` asks for a Prodigy of a tree, and `PRODIGIES` answers with all the ones the player has, also when it was refused. See [Skills.md](Skills.md).

**Weapon durability.** `WEAPONWEAR` tells a player that one of its weapons lost durability. The weapon isn't known by its slot, because the client may have moved it meanwhile: it's the one with that item and that wear before the hit. The client sends its whole inventory when it moves something, so one sent before a `WEAPONWEAR` arrived would bring the older wear back. To avoid that, the client's `SENDINVENTORY` starts with the counter of the last `WEAPONWEAR` it received, and the Server makes the newer changes again on top of it (`WeaponWearLog`, which keeps the last 64). A weapon put in a container or dropped in the moment between the hit and the message keeps the older wear. See [Combat.md](Combat.md#weapon-durability).

**Positions** in every message and save file are absolute world coordinates. The client uses a Floating Origin (see Chunk_Renderer.md, Far from the World Origin), so it converts at the boundary: received positions go through `WorldOrigin.ToUnity` in `Client.cs` before reaching `EntityHandler` and `SmoothMovement`, and sent positions (`CLIENTPLAYERPOSITION`, `DROPITEM`) go through `WorldOrigin.ToAbsolute`. Chunk and block coordinates are always absolute.

## Chunk synchronization

**Streaming:** see `ChunkStreamer`. Chunks are sent as `STREAMCHUNK` and acknowledged with `CHUNKACK`.

**Bytes in flight (dedicated Servers):** every message shares one ordered connection, so chunks queued in it delay the gameplay messages behind them. `ClientStreamState` keeps the size and send time of every chunk a client didn't acknowledge yet, and measures the delivery rate and round trip of its connection with `CHUNKACK`. The `ChunkStreamer` only sends more chunks while the bytes in flight are below `rate × (round trip + NET_STREAM_TARGET_DELAY_MS)`, or while less than `CHUNK_STREAM_WINDOW_MIN` chunks are in flight. The rest wait in the `ChunkStreamer`, so chunks and their block updates never change order. The extra time is also what makes the limit grow on faster connections, so lowering it makes chunks load slower.

**Deflated chunks (dedicated Servers):** the runs written by `Compression` still repeat a lot, so chunk messages are also deflated (`ChunkDeflater`), which makes them about 30% smaller. Chunks read from disk are already deflated in the Region Files, and the others are deflated by `Server.GetChunkPayload`. The client inflates them in `ChunkLoader.LoadChunkData`. `DeflatedSize` is 0 when a chunk isn't deflated: always in a local Server, which has no bandwidth to save, or when it wouldn't be smaller.

**Compressed chunks** are kept in the `ChunkPayloadCache`, so a chunk is compressed once no matter how many times or to how many clients it's sent.
Chunks read from disk are already compressed the way clients receive them, so their message is built from the disk data (`Server.SeedChunkPayload`), without running `Compression` again: the deflated data in a dedicated Server, and the one the `ChunkReader` inflated in a local one. Chunks saved in the old format (`ChunkFormat.FIXED_PALETTES`, see [World_Save.md](World_Save.md#chunk-compression)) are the exception, since clients don't know it.
An entry is valid while its chunk keeps the `ChunkChangeSet` version it was built with.

**Changes:** every loaded Server chunk has a `ChunkChangeSet` (`Chunk.EnableChangeTracking`, called by `ChunkLoader_Server.AddChunk`). It's fed by `VoxelData.SetCell` and the `VoxelMetadata` setters.
Every change increases the chunk version. Changes that replace whole arrays mark the chunk as entirely changed, and `RegionFileHandler.SaveChunk` also increases the version, so changes written straight into the chunk arrays are never served from an old copy.

| Server call | What clients receive |
|---|---|
| `Server.SendBlockUpdate` | A single voxel with its complete data (`BLOCKUPDATE`). The voxel is removed from the change set |
| `Server.SendChunkChanges` | Every changed voxel of the chunk (`BLOCKBATCH`), or the whole chunk if the changes are unknown or more than `BLOCKBATCH_MAX_CHANGES` |
| `Server.QueueChunkChanges` | Same as `SendChunkChanges`, once at the end of the frame, merging every change made until then. Used by liquids |
| `Server.SendWholeChunk` | The whole chunk (`SENDCHUNK`). Used after changes that can't be tracked per voxel |

`BUDScheduler` propagation, trees and `RegisterChunkToSend` use `SendChunkChanges`.

**Animated Objects:** behaviours that play an animation (like `VX_AnimationQueueBehaviour`) change the voxel state, send `VOXELANIMATION` with the new state and the animation to play, and only save the chunk, so clients don't rebuild it. The voxel is removed from the change set, since clients already have its state. Clients that load the chunk later see the pose of the saved state.

**Placement prediction:** a placed block only gets collision after the Server's `BLOCKUPDATE` arrives and its chunk is rebuilt and its collider cooked. Until then, `PlacementPredictor` (client) puts a box collider in the voxel when `PLACEBLOCK` is sent, so a player that places a block beneath themselves while jumping lands on it. The box is removed when a chunk collider built after the voxel was received is swapped in, when `PLACEMENTDENIED` echoes the voxel back, when the chunk unloads, or after a timeout. Non-collidable blocks (torches, etc.) get a prediction with no box, which is removed once the voxel is received. Since `Has()` is checked before sending, it stops fast clicks from sending repeated `PLACEBLOCK`s for the same voxel.

**Occupied voxels:** the Server answers `PLACEMENTDENIED` to a `PLACEBLOCK` whose voxel is not air, so a repeated or concurrent placement never overwrites a voxel or runs its `OnPlace` again. A second `OnPlace` would duplicate SFX/VFX and consume another item. Client block SFX (`SFXLoader.LoadBlockSFX`) also replace any previous SFX of the same voxel instead of leaking it.

**Placing inside players:** voxels that add geometry to the terrain collider (`VoxelLoader.CheckAddsToCollider`: OPAQUE/ICE blocks, ASSETS_SOLID objects and solid ANIMATED_OBJECTS) can't be placed inside any player, the placer included. `PlayerHitbox` tests the bounding box of the player's CharacterController in Game.unity (keep them in sync), scaled by race like `PlayerModelHandler.Rescale`, so a capsule sliding off a ledge still occupies the voxel its bottom dips into. The only exception is a placer in a jump (`PlayerMovement.IsInJump`, sent as `InJump` in `PLACEBLOCK`), who may place in the voxel at their feet once the feet are at least `PlayerHitbox.MIN_FEET_CLEARANCE` (0.8) above its bottom, so a placement right at take-off doesn't lift them; `PlacementPredictor` then lifts them on top of it. The Server checks every player in the target chunk and its 8 horizontal neighbors and answers `PLACEMENTDENIED`. The placing client runs the same test against itself (`PlayerMovement.OccupiesVoxel`) and the remote players it sees (`EntityHandler.IsVoxelOccupiedByPlayer`) before sending, so it doesn't predict a block that will be denied.

**Placing inside MOBs:** the same voxels can't be placed inside a MOB either. `EntityHitbox.OverlapsVoxel` tests the MOB's `hitbox` (its definition's box, from the feet up). The Server checks every MOB, dormant ones included, in the target chunk, its 8 horizontal neighbors and the layers right above and below (`Server.IsInsideMob`), and answers `PLACEMENTDENIED`. The placing client runs the same test against the MOBs it sees (`EntityHandler.IsVoxelOccupiedByMob`) before sending. Non-solid voxels (torches, leaves) can still be placed in a MOB, and dropped items never block a placement.
The box only becomes active once the player's hitbox has left the voxel. If the player's feet are still inside the placed voxel when its chunk collider is swapped in, `PlayerMovement.PlaceFeetOn` nudges them on top of that block (even if their head clips into terrain above), since a `CharacterController` inside a mesh collider falls through the terrain. No other voxel ever moves the player.

## Message layouts

Positions inside a chunk use 2 bytes (`NetDecoder.WriteLocalPos`: `x<<4 | z`, then `y`), so they must be local coordinates.
Angles use 2 bytes (`NetDecoder.WriteAngle`). Strings are UTF-8 prefixed by their size (`String8`/`String16`).
Animation states and animator parameters are identified by `Animator.StringToHash`.

| NetCode | Direction | Layout after the code |
|---|---|---|
| ACCEPTEDCONNECT | S→C | — |
| HEARTBEAT | Both | — |
| DISCONNECT / DISCONNECTINFO | C→S | — |
| SENDCLIENTINFO | C→S | AccountID 8, RenderDistance 4, Seed 4, WorldName String16 |
| SENDSERVERINFO | S→C | Pos 12, Dir 12, Day 4, Hour 1, Minute 1, NetID 4 |
| REQUESTCHUNKLOAD | C→S | ChunkPos 9 |
| SENDCHUNK / STREAMCHUNK | S→C | ChunkPos 9, Biome 1, BlockSize 4, HPSize 4, StateSize 4, DeflatedSize 4 (0: not deflated), compressed data |
| STREAMCENTER | C→S | ChunkPos 9, VerticalLayer 1, RenderDistance 1 (it can change while playing) |
| CHUNKACK | C→S | Consumed 2, Backlog 2 |
| BLOCKUPDATE | S→C | ChunkPos 9, Local 2, BUDCode 1, Block 2, State 2, HP 2 |
| BLOCKBATCH | S→C | ChunkPos 9, Count 2, Count × (Local 2, Block 2, State 2, HP 2) |
| PLACEBLOCK | C→S | ChunkPos 9, Local 2, Facing 1, Block 2, Slot 1, NewQuantity 1, InventoryCode 1, ItemID 2, ActionSlot 1, ActionID 2, InJump 1 |
| PLACEMENTDENIED | S→C | ItemID 2, InventoryCode 1, Slot 1, ActionSlot 1, ActionID 2, ChunkPos 9, Local 2 |
| BATCHLOADBUD | C→S | ChunkPos 9, Count 2, Count × Local 2 |
| INTERACT | C→S | ChunkPos 9, Local 2, Facing 1 |
| BLOCKDAMAGE | S→C | ChunkPos 9, Local 2, HP 2, ShouldRedraw 1 |
| VFXDATA / VFXCHANGE | S→C | ChunkPos 9, Local 2, Facing 1, Block 2, State 2 |
| VFXBREAK / SFXPLAY | S→C | ChunkPos 9, Local 2, Block 2, State 2 |
| VOXELANIMATION | S→C | ChunkPos 9, Local 2, Block 2, State 2, Animation 1, ContinueNormalized 1 |
| SENDGAMETIME | S→C | Day 4, Hour 1, Minute 1 |
| SENDNOISE | S→C | Seed 4, Noise |
| CLIENTPLAYERPOSITION | C→S | Pos 12, Pitch 2, Yaw 2, Timestamp 4 |
| CLIENTCHUNK | C→S | ChunkPos 9. Sent when the player gets its position in the world and when it changes chunk |
| PLAYERSPAWN | S→C | NetID 4, AccountID 8, Pos 12, Pitch 2, Yaw 2, Timestamp 4, network CharacterSheet with compact appearance |
| DROPSPAWN | S→C | ID 4, Pos 12, Standing 1, RotY 2, RotZ 2, ItemID 2, Amount 1, Timestamp 4 |
| MOBSPAWN | S→C | ID 4, DefinitionID 2 (line in `ENTITY_LIST`), Pos 12 (middle of the feet), Yaw 2, Flags 1 (`MobAI.FLAG_*`: 1 grounded, 2 moving, 4 jumping, 8 dead: clients play its death animation, or show it lying when it arrives dead), State 1 (brain state index), Health 2, MaxHealth 2, Poise 2, MaxPoise 2, Target 8 (AccountID of the targeted player, 0 for none), Timestamp 4 |
| MOBSTATE | S→C | ID 4, State 1 (brain state index) |
| MOBHEALTH | S→C | ID 4, Health 2, MaxHealth 2, Poise 2, MaxPoise 2 |
| MOBTARGET | S→C | ID 4, Target 8 (AccountID of the targeted player, 0 for none) |
| PLAYERBARS | S→owner | Health 2, MaxHealth 2, Poise 2, MaxPoise 2 |
| MOBANIM | S→C | ID 4, StateHash 4 (`Animator.StringToHash` of the state), Timestamp 4 |
| PLAYERATTACK | C→S | Attack 2 (line in `ATTACK_LIST`), ComboHit 1, Pitch 2, Yaw 2, Timestamp 4, Flags 1 (1: has a voxel, 2: the Serial Mining key is held), ChunkPos 9, Local 2 (crosshair voxel) |
| PROJSPAWN | S→C | ID 4, Attack 2 (line in `ATTACK_LIST`), Pos 12, Velocity 12 (blocks/s), Timestamp 4, ThrownItem 2 (the item it's drawn as, 0 for none) |
| PROJEND | S→C | ID 4, Pos 12, Hit 1 |
| PLAYERKNOCKBACK | S→owner | Velocity 12 (blocks/s) |
| PLAYERDEATH | S→owner | Seconds 4 (float: until the automatic respawn) |
| RESPAWNREQUEST | C→S | (empty: Quick Respawn) |
| PLAYERRESPAWN | S→owner | Pos 12 (absolute spawn), Yaw 4 (float, degrees) |
| HITAREA | S→admin | Attack 2, Origin 12 (absolute), Yaw 2, Pitch 2, Count 1, Count × Point 12 (absolute hitbox points hit, at most 32). Only sent to admins with `SeeHitArea` on, within 128 blocks |
| ATTACKHIT | S→C | Attack 2, IsVoxel 1, Pos 12 (absolute point that was hit) |
| PLAYERHURT | S→C | AccountID 8, Died 1 |
| ITEMPICKUP | S→C | TakerType 1, TakerCode 8, Pos 12 (absolute, of the item) |
| SKILLEXP | S→owner | Skill 1, Level 1, Exp 4 |
| EXTRACTDENIED | S→owner | Voxel 2 |
| TAKEPRODIGY | C→S | Skill 1, Number 1 |
| PRODIGIES | S→owner | 3 × (Skill 1, Number 1), one per slot. A number of 0 is a free slot |
| THROWITEM | C→S | Pitch 2, Yaw 2, ItemID 2, InventoryCode 1, Slot 1, ActionSlot 1, ActionID 2 |
| THROWDENIED | S→owner | ItemID 2, InventoryCode 1, Slot 1, ActionSlot 1, ActionID 2 |
| WEAPONWEAR | S→owner | Counter 4, ItemID 2, WearBefore 4, WearAfter 4 |
| WEAPONBREAK | S→C | AccountID 8 |
| HITBOXVIEW | S→admin | Mode 1 (`HitboxViewMode`: 0 off, 1 client, 2 both). Answer to `SeeHitboxes` |
| HITBOXES | S→admin | Count 2, Count × (DefinitionID 2 (line in `ENTITY_LIST`, gives the hitbox size), Pos 12 (absolute, middle of the feet)), at most 1024. Every 2 ticks to admins with `SeeHitboxes both`: the MOBs, other players and dropped items within 48 blocks. Sent even when empty |
| ENTITYUPDATES | S→C | PlayerCount 2, PlayerCount × (NetID 4, Pos 12, Pitch 2, Yaw 2, Timestamp 4), DropCount 2, DropCount × (ID 4, Pos 12, Standing 1, Timestamp 4), MobCount 2, MobCount × (ID 4, Pos 12, Yaw 2, Flags 1, Timestamp 4) |
| ENTITYDELETE | S→C | EntityType 1, ID 4 |
| ENTITYDELETEBATCH | S→C | PlayerCount 2, NetIDs, DropCount 2, IDs, MobCount 2, IDs |
| DROPITEM | C→S | Pos 12, Move 12, Slot 1, Item 4 to 9 (`InventorySlotCodec`, so it keeps its wear, refine and enchantment) |
| SENDINVENTORY | Both | Inventory bytes (save layout). C→S has WearCounter 4 before them |
| REQUESTCHARACTEREXISTENCE / REQUESTCHARACTERSHEET | C→S | AccountID 8 |
| SENDCHARACTERPRELOAD | S→C | Exists 1, then if it exists: CharacterAppearance 247, IsMale 1 |
| SENDCHARSHEET | Both | AccountID 8, network CharacterSheet with full appearance. C→S only over a temporary connection (character creation) |
| SENDHOTBARPOSITION | C→S | HotbarSlot 1, AttackSlot 1, IsNormalHotbar 1 |
| SENDITEMINHAND | S→C | NetID 4, IsItem 1, ItemID 2, ConnectedItem 2, Amount 1 |
| SENDANIMATIONLAYER | C→S / S→C | (NetID 4), Layer 1, StateHash 4 |
| SENDBATTLESTYLE | S→C | NetID 4, Style 4, RightHand 2, LeftHand 2 |
| SENDANIMATORPARAMETER | C→S / S→C | (NetID 4), ParameterHash 4, Value 4. At most one per parameter every `TimeOfDay.timeRate` |
| EQUIPITEM | C→S / S→C | (NetID 4), previous Item (deep), new Item (deep) |
| ENTITYSFX | C→S / S→C | (NetID 4), Operation 1, IsLoop 1, HasAnchor 1, Anchor 1, Offset 12, Name String8 |
| SENDATTACHMENTANCHOR | C→S / S→C | (NetID 4), Origin 1, Target 1, Flip 1, HeightOffset 4 |
| ENTITYVFX | C→S / S→C | (NetID 4), Operation 1, Anchor 1, Offset 12, Rotation 12, Name String8, PrefabPath String8 |
| ENTITYVOXELLIGHT | C→S / S→C | (NetID 4), Operation 1, Radius 4 |
| CONTAINEROPEN | S→C | ContainerKey 11, Block 2, InvType 1, Count 2, Count × Slot |
| CONTAINERSLOTS | S→C | ContainerKey 11, Count 2, Count × (SlotIndex 2, Slot) |
| CONTAINEROP | C→S | ContainerKey 11, OpID 2, Count 2, Count × (SlotIndex 2, Before Slot, After Slot) |
| CONTAINERRESULT | S→C | ContainerKey 11, OpID 2, Count 2, Count × (SlotIndex 2, Slot) |
| CONTAINERCLOSE | C→S / S→C | ContainerKey 11 |
| REQUESTSERVERLOGS | C→S | — (singleplayer Client in Debug Mode, see [Admin Console](Admin_Console.md)) |
| SERVERLOG | S→C | Count 2, Count × (Type 1, Repeat 2, MsOfDay 4, Message String16, StackTrace String16) |
| CONSOLECOMMAND | C→S | Line String16 (Server command of the [Admin Console](Admin_Console.md#running-a-line)) |
| CONSOLERESULT | S→C | Success 1, Message String16 |
| WEATHEROVERRIDE | S→C | Active 1, State 1, StartMinute 8, EndMinute 8 (forced weather, see [SetWeather](Admin_Console.md#setweather)) |

Clients only send animation, equipment, SFX, VFX and voxel light messages about their own player. The Server uses the AccountID of the connection and relays them with the player's NetID.

The **network CharacterSheet** (`NetDecoder.WriteCharacterSheetNet`) has a String8 name, the effect count and only the active effects. The compact appearance (76 bytes instead of 247) stores colors with 8 bits per channel and is only used for other players.

## Containers

Containers are voxels with `VX_ContainerBehaviour` (like chests). A `ContainerKey` is the ChunkPos and the local position of the voxel (ChunkPos 9, Local 2). A **Slot** is written by `InventorySlotCodec` with the inventory save layout (`MemoryStorageType` followed by its data, 1 to 9 bytes).

1. Interacting with a container sends the usual `INTERACT`. Its `onPlayerInteract` (`VX_ContainerBehaviour`) opens it in `ContainerHandler_Server`, which loads it from disk and answers `CONTAINEROPEN` to that player. The first viewer runs the voxel's `onContainerToggle` (the lid of a chest opens), and the last one to leave runs it again (the lid closes).
2. Many players can look at the same container. Each player looks at one container at most.
3. Clients change containers **optimistically**: `ContainerInventoryManager` applies the change right away and sends `CONTAINEROP` with every changed slot before and after the change. The Server applies an entry only if the slot is still `Before` (and `After` is a valid item allowed by the inventory's whitelists), writes the container to disk, and sends the applied slots to the other viewers in `CONTAINERSLOTS`.
4. Every `CONTAINEROP` is answered with `CONTAINERRESULT`, listing the real contents of the slots whose change was rejected. The client undoes the player side of those changes (items it took are taken back, items it gave are given back or dropped if they don't fit) and sets the slots to their real contents. Results arrive in the order of the changes, so clients keep the unanswered changes in a queue and ignore `CONTAINERSLOTS` for slots that still have one: the answer will carry their right contents.
5. `CONTAINERCLOSE` is sent by clients that close the container, and by the Server when the container is broken (its items are dropped) or the player is too far from it (`Constants.CONTAINER_MAX_DISTANCE`).

The player inventory is still client-authoritative (`SENDINVENTORY`), so the Server only guarantees that containers are consistent between viewers.

## Save files

`NetDecoder` is also the encoder of save files (characters, entities, players, inventories, containers and region headers). Methods used by `Persist/` must keep producing the same bytes.
Compact encodings that only travel through the network have their own methods (`*Net`, `*Compact`, `LocalPos`, `Angle`, `String8/16`).

CharacterSheets of online players are kept in memory by `EntityHandler_Server`. Changes mark them dirty (`MarkSheetDirty`), and they're written to disk every `SERVER_SHEET_FLUSH_SECONDS`, when the player disconnects and when the Server closes.

## Adding a message

1. Add the `NetCode` and its builder method in `NetMessage`, writing its layout in this document.
2. Handle it in `Client.HandleReceivedMessage` and/or `Server.HandleReceivedMessage`. Every case calls a private method of that class named after the NetCode (`CONTAINEROPEN` → `ContainerOpen`), which parses the message and passes typed values to the system that uses them. Use `GetSize()` instead of `data.Length`.
3. Messages about an entity must use its network ID and must only be sent to clients that already received its spawn.
4. Messages that change voxels should go through the change tracking methods above instead of building chunk messages by hand.
