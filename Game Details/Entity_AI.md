# Entity AI

Every server entity (players, dropped items, monsters and, later, NPCs) runs through one data-driven pipeline. An entity kind is described by a commented JSON **definition** in `Assets/Resources/Entities/`. Its behaviour comes from shared C# components that the definition picks by name. The simulation is server only: clients receive positions and states through the usual entity messages (see [Networking.md](Networking.md)).

To add an entity kind, follow [SOPs/add_new_entity.md](../SOPs/add_new_entity.md). MOBs appear in the world naturally through spawn tables: see [Entity_Spawning.md](Entity_Spawning.md). Definitions and spawn tables can be edited in the browser with the AI Editor: see [AI_Editor.md](AI_Editor.md).

## Overview

```
TimeOfDay.Update ──► EntityHandler_Server.RunEntities()   (exactly TimeOfDay.tickRate = 40 times per second)
                        1. currentTick++, TerrainReader cache cleared
                        2. PathScheduler.Complete(): last tick's path jobs finish ─► PATH_READY / PATH_FAILED
                        3. due timers fire (lifespans, Age triggers)
                        4. every 20 ticks: UpdateDormancy() (MOBs far from every player stop)
                        5. EntityRegistry.TickActive(): every awake entity runs AbstractAI.Tick()
                              PLAYER → NPC → MOB → OBJECT → DROP
                        6. EntityRegistry.Sweep(): slots and codes of dead entities are freed
                        7. PathScheduler.Dispatch(): up to 4 path requests copy their snapshot and start a Burst job

AbstractAI.Tick():
   events posted since last tick ─► brain
   body.Step               (physics + terrain vision ─► BODY_LANDED / BODY_AIRBORNE)
   perceptions of the state (entity radar + line of sight ─► SEES_ENTITY, TARGET_LOST)
   events of this tick ─► brain (rules fire instant actions and change states)
   durative action of the state ticks
   moved? ─► registry chunk update + OnMoved hook (network)
   OnTickEnd hook
   anything left to do? if not, the entity sleeps
```

## Classes

| Class | Role |
|---|---|
| [EntityHandler_Server](../Assets/Scripts/AI/EntityHandler_Server.cs) | Facade used by the rest of the Server: spawns players and items, chunk queries, `SetRefreshVision`, `RunEntities`. Also keeps the players' CharacterSheets and animator parameters |
| [EntityRegistry](../Assets/Scripts/AI/Core/EntityRegistry.cs) | Storage: slot array, `EntityKey` lookup, per-chunk lists, active lists, code allocation |
| [EntityTimerQueue](../Assets/Scripts/AI/Core/EntityTimerQueue.cs) | Min-heap of `EntityTimer`s (lifespans and age timers) |
| [EntityEventQueue](../Assets/Scripts/AI/Core/EntityEventQueue.cs) / [EntityEvent](../Assets/Scripts/AI/EntityEvent.cs) | Per-entity ring buffer of struct events |
| [TerrainReader](../Assets/Scripts/AI/Core/TerrainReader.cs) | Reads voxels in world coordinates from live chunk data, caching the last chunk |
| [AbstractAI](../Assets/Scripts/AI/AbstractAI.cs) | An entity: identity, transform, registry bookkeeping, age, and the runtime state of its components (`BodyState`, `BrainState`, `ActionContext`) |
| [DroppedItemAI](../Assets/Scripts/AI/Definitions/Entities/DroppedItemAI.cs), [PlayerAI](../Assets/Scripts/AI/Definitions/Entities/PlayerAI.cs), [MobAI](../Assets/Scripts/AI/Definitions/Entities/MobAI.cs) | Kind-specific data and hooks only (item stack, inventory batching, path, network flags, spawn messages). `MobAI` is generic: every monster is a `MobAI` with its own definition |
| [PathScheduler](../Assets/Scripts/AI/Pathing/PathScheduler.cs) | Path request queue, voxel snapshots and Burst jobs (see [Pathfinding](#pathfinding)) |
| [NavTables](../Assets/Scripts/AI/Pathing/NavTables.cs) | Per-voxel flags (solid, liquid, opaque, visible) read by bodies, the pathfinder and line of sight. Built when loading |
| [VoxelMoveEffects](../Assets/Scripts/AI/Pathing/VoxelMoveEffects.cs) | Per-voxel movement effects (ice, leaves, liquids) read from the player's movement behaviours, used by `WalkerBody` and as path costs. Built when loading |
| [EntityDefinition](../Assets/Scripts/AI/Data/EntityDefinition.cs) | A loaded JSON definition, shared by every entity of the kind and never changed after loading |
| [EntityLoader](../Assets/Scripts/Loading/EntityLoader.cs) | Loads `ENTITY_LIST` and every definition. Runs last in `GameLoader` |
| [PolymorphicJson](../Assets/Scripts/Loading/Helper/PolymorphicJson.cs) | Finds top-level values and array elements in JSON text, and warns about unknown keys |
| [AITypeRegistry](../Assets/Scripts/Loading/Helper/AITypeRegistry.cs) | Creates every polymorphic component from its `"type"`, through one [AITypeTable](../Assets/Scripts/Loading/Helper/AITypeTable.cs) per kind (`Add<T>("Name")`, no reflection at runtime, IL2CPP safe). `KINDS` lists the tables for the AI Editor's schema |

Components (all stateless and shared: per-entity data lives in the `AbstractAI`):

| Kind | Base | Implementations |
|---|---|---|
| Body | [EntityBody](../Assets/Scripts/AI/Bodies/EntityBody.cs) | `ProjectileBody` (dropped items), `ExternalBody` (players: the client moves them), `WalkerBody` (monsters) |
| Terrain vision | [TerrainVision](../Assets/Scripts/AI/TerrainVision.cs) | `Point` (the voxel the entity is in, plus the ones above and below), `Box` (a box of voxels around it) |
| Movement | [MovementCapability](../Assets/Scripts/AI/Movement/MovementCapability.cs) | `Walk`, `Jump`, `Fall` |
| Perception | [PerceptionProfile](../Assets/Scripts/AI/Data/PerceptionProfile.cs) + [EntityRadar](../Assets/Scripts/AI/EntityRadar.cs) | Range, field of view, line of sight ([LineOfSight](../Assets/Scripts/AI/Perception/LineOfSight.cs)), target types, filters, target memory |
| Filter | [EntityFilter](../Assets/Scripts/AI/Perception/EntityFilter.cs) | `MergeableStack`, `PickupableDrop`, `Relation` (only entities of some relations of the faction table, see [Combat.md](Combat.md#who-can-be-hit)) |
| Brain | [AIBrain](../Assets/Scripts/AI/Brain/AIBrain.cs) | `StateMachine` ([HierarchicalStateMachineBrain](../Assets/Scripts/AI/Brain/HierarchicalStateMachineBrain.cs)) |
| Selector | [StateSelector](../Assets/Scripts/AI/Brain/StateSelector.cs) | `Triggers` |
| Trigger | [AITrigger](../Assets/Scripts/AI/Triggers/AITrigger.cs) | `SeesEntity`, `Age`, `BodyLanded`, `BodyAirborne`, `PickedUp`, `ActionFinished`, `TargetLost`, `TargetInRange`, `Hurt`, `Staggered` |
| Action | [AIAction](../Assets/Scripts/AI/Actions/AIAction.cs) | `Despawn`, `Idle`, `MergeStack`, `PickupItem`, `ClearOwner`, `PickupFlight`, `SetTarget`, `ClearTarget`, `Wander`, `GoToEntity`, `Attack` |

A definition also holds a [PathingProfile](../Assets/Scripts/AI/Data/PathingProfile.cs) (`pathing`, used by the pathfinder) and a [ModelDescriptor](../Assets/Scripts/AI/Data/ModelDescriptor.cs) (`model`, used by clients to build the monster's GameObject).

## Tick rate and units

`TimeOfDay` runs `RunEntities` from an accumulator, so entities tick exactly `TimeOfDay.tickRate` (40) times per real second whatever the frame rate. A frame runs at most `MAX_ENTITY_CATCHUP_TICKS` (4) ticks; a longer stall drops the rest of the backlog instead of making the next frames slower. Nothing runs while no player is connected, as before.

`EntityHandler_Server.currentTick` counts the ticks simulated since the Server started. Ages, timers and cooldowns use it.

Definitions never use ticks. Durations are in **seconds** and speeds in **blocks per second** (accelerations in blocks/s²). They are converted with `EntityDefinition.SecondsToTicks` and by each component's `PostDeserialize`, so a change of `tickRate` doesn't change behaviour.

## Entity registry

- **Slots.** Entities live in a flat `AbstractAI[]`. A freed slot is reused, and each reuse raises the slot's `incarnation`, so an old reference (a timer or an event's `other`) can tell its entity is gone.
- **Lookup.** `Dictionary<EntityKey, int>`: `EntityKey` is `(EntityType, code)`. Players use their account ID as code. Other types get codes from an `AvailabilityQueue` per type.
- **Chunks.** Each chunk with entities has a `ChunkEntities`, which keeps a list of slots per type. Every entity knows its index in that list, so leaving a chunk is a swap-remove.
- **Chunk changes are immediate.** When an entity moves into another voxel chunk, it's moved to that chunk's list in the same tick. This is safe because ticking walks the active lists, never the chunk lists, and scans don't move entities.
- **Removal.** `Despawn()` tells clients (`ENTITYDELETE`) and `Kill`s the entity: it leaves the lookup and its chunk at once and is marked `markedForDelete`. Its slot and code are only freed by `Sweep` at the end of the tick, after it left its active list, so references stay valid until then. `Discard()` kills without telling clients (players leaving, chunks unloading).
- **Players** exist while they are connected: `SetPlayerPosition` creates them with their first position, and `RemovePlayer` removes them on disconnect. `UnloadChunk` never removes players.

## Sleeping entities

An entity is in its type's **active list** only while it has something to do. After each tick, `ShouldStayAwake` keeps it awake if:

- it has queued events, or
- its state enables a perception, or its state's durative action is running and `KeepsAwake()`, or
- its body is enabled and active (`ProjectileBody`: not resting, or asked to re-check the terrain).

Otherwise it leaves the active list and costs nothing. It's woken by:

- `PostEvent` (another entity, an action, a timer);
- `SetRefreshVision(ChunkPos)`: the Server calls it when voxels of a chunk change (placing, breaking, trees falling, ground support, aura crystals). Every non-player entity of the chunk re-checks the terrain around it;
- its timers.

A resting dropped item is asleep: it uses no CPU until something wakes it or its lifespan timer fires.

**Dormancy** (simulation level of detail): every 20 ticks (0.5 s), `EntityHandler_Server.UpdateDormancy` checks every MOB whose definition has an `activationRadius`. A MOB with no player that close becomes `dormant`: it falls asleep at the end of its tick and nothing wakes it (`EntityRegistry.Wake` skips dormant entities), except its timers, so lifespans still run out. When a player comes back within the radius it's woken and resumes the state it was in. The cost is MOBs × players distance checks twice per second.

## Timers and age

`spawnTick` is when the entity was born; its age is `currentTick − spawnTick`. When an entity spawns (or its age is set with `SetAge`), `ScheduleTimers` pushes into the `EntityTimerQueue`:

- its **lifespan** (`lifespanSeconds` of the definition, 0 = forever). It calls `Despawn()`;
- one timer per **`Age` trigger** in its brain. It posts a `TIMER` event whose `meta` is the timer index, which only that trigger accepts.

Timers are never searched for or removed. `SetAge` raises the entity's `timerVersion`, and timers popped with an old version, or for a dead or reused slot, are ignored.

Ages are saved: a dropped item is saved with its age and loaded with `age + time its chunk was unloaded`, so lifespans keep counting while chunks are unloaded.

## Events

`EntityEvent` is a struct: `type`, `meta` (an integer argument), `sub` (the perception index of `SEES_ENTITY`), `vector`, and `other` with the incarnation it had when the event was made (`IsOtherValid()`).

| Event | Posted by | Data |
|---|---|---|
| `BODY_LANDED` | Body, when it comes to rest | |
| `BODY_AIRBORNE` | Body, when its support disappears | |
| `SEES_ENTITY` | Perception scans | `other`, `vector` = other − eyes, `meta` from the filters, `sub` = perception index |
| `PICKED_UP` | `PickupItem` (on the item) | `vector` = from the item to the player's eyes |
| `TIMER` | Age timers | `meta` = timer index |
| `ACTION_FINISHED` | The brain, when the state's action ends | `meta` = 1 on success, 0 on failure |
| `TARGET_LOST` | A perception with `tracksTarget`, once per target | |
| `PATH_READY` | `PathScheduler`, when the entity's path was found | `meta` = 1 when it reaches the goal, 0 when it only gets closer |
| `PATH_FAILED` | `PathScheduler`, when no path was found | |
| `HURT` | `CombatSystem`, once per tick the entity took damage | `other` = the attacker (if any), `meta` = health taken, `vector` = knockback |
| `STAGGER` | `CombatSystem`, when its poise broke | |

## Brain: hierarchical state machine

The brain (`"type": "StateMachine"`) is a set of **states**. A state has:

- `perception`: the perceptions that scan while in it;
- `action`: an optional **durative** action that runs while in it (an instant one runs once on entering);
- `rules`: `trigger` → optional instant `action` and/or `goto` a state, with `priority` and `cooldownSeconds`;
- `parent` and `initialChild`: a parent's rules apply to all its children, and entering a parent enters its `initialChild` (down to a leaf);
- `disableBody`: stops the body while in it;
- `animation` and `expression`: the **stance** and the face **expression** clients show while in it (names from the definition's `model`). Empty inherits them from the parent state, then the model's `defaultStance` and `defaultExpression`. See [Monster visuals](#monster-visuals).

`anyState` rules apply in every state.

Death isn't a brain state: at 0 health the entity dies by itself (`AbstractAI.Die`). The brain only stops its running action (`AIBrain.OnDeath`) and never runs again; a MOB then falls, lies and sinks into the ground (`AbstractAI.TickDeath`, tuned by the definition's optional `death` block and `COMBAT.json`). See [Combat.md](Combat.md#monster-death). While **staggered** (`AIBrain.Stagger`), the state's durative action is stopped, and it starts again when the stagger ends. See [Combat.md](Combat.md#monster-death).

When an event arrives, the **selector** is asked first and may change the state (`Triggers` never does: states only change through `goto`). Then the rules listening to that event type are tested from the highest priority; the first whose trigger passes fires. Ties keep the most specific rule first (the state, then its parents, then `anyState`). The tables per state and event type are built when loading, so an event costs one array lookup and the rules that listen to it.

Rules can only fire **instant** actions. Anything that takes time is the action of a state, so each entity runs at most one durative action, whose data fits in its `ActionContext`.

A brain handles at most 64 events per pass (`MAX_EVENTS_PER_PASS`), so rules that bounce between states can't freeze the Server.

This brain is meant to also drive NPCs: a `Schedule` selector will pick the top-level state from the time of day, while rules handle interruptions.

## Bodies and terrain vision

`TerrainVision` limits what a body may read to a box around the entity: `Point` sees the voxels below, at and above it, and `Box` sees `radiusHorizontal` and `radiusVertical` blocks around its voxel. It reads live chunk data through the `TerrainReader`, which caches the last chunk it read from and is cleared every tick (chunks can be unloaded between ticks). `Point` reads unloaded or out-of-world voxels as air (dropped items keep their old behaviour). `TerrainVision.TryGetBlockAt` instead says when a voxel is unknown, and walking bodies treat unknown voxels as walls.

`ProjectileBody` (dropped items) ports the old dropped item physics:

- it moves every tick while not resting, adding gravity (or buoyancy in a liquid column, with drag);
- it only reads the terrain when it enters another voxel, or when asked to (`SetRefreshVision`);
- entering a solid voxel pushes it back out on the side it came from; a voxel appearing where it rests pushes it one voxel up;
- inside a liquid with more liquid above, it rises; at a liquid surface, it floats at `floatHeight`;
- with solid ground below, it rests at `restHeight` above the voxel center.

Launch vectors (from `Item.GenerateForceVector` and items thrown by players) are in blocks per tick of `launchVectorRate`. The shipped values keep the speed items had before the tick fix (the old loop effectively ran at about 30 Hz).

`WalkerBody` (monsters) walks on the ground. Its position is the middle of the feet, and its hitbox (`hitbox` of the definition) is a box from the feet up.

- **Intent.** Actions don't move it: they set an intent in `BodyState` (`SetIntent(point, run)`, `SetFacing(point)`, `ClearIntent()`). The body turns towards it at the `Walk` `turnSpeedDegrees`. Its top speed is the speed of the entity's sheet (`2 + Speed/5` blocks/s, the player formula), times the `Walk` `runMultiplier` when running. It's read every step, so Speed effects apply right away.
- **Momentum.** It moves like the player (`BaseMovePreset`): `walkMomentum` (0 to 1, the share of the top speed) grows by `acceleration` per second while it walks where it's already going, and drops by `drag` per second when it has no intent or turns back. With no intent it stops dead at or below `stopMomentum`. The direction is steered between the old movement and the wanted one, as players are. A step is never longer than the way to the intent point, so waypoints aren't overshot, and the momentum carries into the next waypoint. With no intent left (arrived, stopped) it slides to a stop: about 0.3 blocks on grass and a few blocks on ice. The goblin uses the player's values (2.4, 3.5 and 0.3), so it reaches full speed in about 0.4 s.
- **Voxel effects.** [VoxelMoveEffects](../Assets/Scripts/AI/Pathing/VoxelMoveEffects.cs) reads the movement behaviours of every voxel when loading, the same ones that change the player's movement: the ground it stands on (`VX_PlayerMovementStepMultiplyBehaviour`, ice), the lowest and highest voxels its body is in (`VX_PlayerMovementEnterMultiplyBehaviour`, leaves, counted once with `onlyApplyOnce`) and the liquid its middle is in (`VX_LiquidBehaviour`). They multiply the top speed, `acceleration`, `drag`, `stopMomentum` and gravity. The ground is read while resting and kept while airborne, so ice inertia lasts until landing; liquids clear it. Gravity changes also change the jump speed, so a jump always clears the `Jump` `height` the pathfinder planned with. See `SOPs/add_new_block.md` for the fields.
- **Collision.** The hitbox moves one axis at a time (Y, then X, then Z) against every voxel that adds to the chunk collider (`VoxelLoader.CheckAddsToCollider`), which is what players collide with. Voxels of unloaded chunks and below the world are walls, so a MOB never walks into an unloaded chunk. Players can't place collider voxels inside a MOB's hitbox (see [Networking](Networking.md)).
- **Leaving the world.** A MOB whose feet go below `MobAI.MIN_WORLD_Y` (world Y 0) is despawned on the tick it gets there, whatever its `onUnload`, and saved MOBs below it are skipped when their chunk loads.
- **Jumps.** Grounded, it jumps when the intent point is higher and closer than 1.5 blocks, or when a wall no taller than the `Jump` `height` is right ahead with room on top of it.
- **Edges.** On the ground it never takes a step after which it would fall deeper than the `Fall` `maxHeight` (0 without `Fall`), or into a liquid. This holds without a path too, so no action can push it into a deep hole. Unknown voxels are never jumped onto or dropped into. A step cut by an edge or a wall also loses the momentum along that axis, so sliding never carries it over an edge.
- **Liquids.** A MOB in one floats up (`buoyancy`, `maxRiseSpeed`) and moves at the liquid's speed (water ×0.6, lava ×0.4, from `VX_LiquidBehaviour`), and climbs out with a jump (buoyancy never slows a faster rise, so the jump keeps its speed). Paths only go through liquids when the pathing has `enterLiquids`; only then does the body walk or drop into them (a liquid within the `Fall` `maxHeight` counts as ground).
- **Separation.** MOBs closer than `separationRadius` push each other apart sideways, so groups don't stack.
- **Feedback.** `BodyState.moving` and `jumping` are sent to clients as flags. `blocked` is raised when it had an intent but moved less than 0.3 blocks in 1 s; actions use it to give up on a stride or a straight walk. `BODY_LANDED` and `BODY_AIRBORNE` are posted as with dropped items.
- **Sleep.** Grounded with no intent (or already facing its facing point), it does nothing until a voxel of its chunk changes.

## Movement capabilities

The `movement` array of a definition lists how the body can move. Each capability teaches the same rule to the pathfinder (the moves it may plan) and to the body (how to make them), so an entity never plans a move it can't make.

| Capability | Fields | Pathfinder | Body |
|---|---|---|---|
| `Walk` | `runMultiplier` (running = walking speed × it), `turnSpeedDegrees` (°/s). The walking speed comes from the sheet's Speed | The 8 neighbours on the same level. Diagonals need both cells beside them free, so corners are never cut | Steers towards the intent |
| `Jump` | `height` (whole blocks), `jumpSpeed` (blocks/s, 0 = enough to clear `height` with the body's gravity) | Up to `height` levels onto the 4 straight neighbours, with headroom above the start | Jumps ledges and low walls |
| `Fall` | `maxHeight` (whole blocks) | Down to `maxHeight` levels onto the 4 straight neighbours, never into liquids (unless the pathing has `enterLiquids`) | Walks off edges no deeper than `maxHeight` |

Without `Jump` an entity can't climb at all, and without `Fall` it never walks off an edge. `WalkerBody` needs `Walk`. A `Box` terrain vision must reach past the hitbox by the `Jump` height (up) and the `Fall` height (down), which is checked when loading.

## Pathfinding

Walking entities find paths with A\* on a copy of the voxels around them, in a Burst job, so the main thread only pays for the copy.

**PathingProfile** (`pathing` of the definition):

| Field | Meaning |
|---|---|
| `agentWidth`, `agentHeight` | Cells the body needs: a footprint of width² and a height of free voxels (0 = from the hitbox) |
| `avoidBlocks` | Block names it never walks into, and pays extra to walk next to (lava) |
| `enterLiquids` | Paths may go into liquids that aren't avoided: wading on the bottom where there's no liquid right above the body's lowest voxel, and swimming at the surface where it's deeper (the body floats there). Liquids are entered by a `Fall` drop or a level step and left with a `Jump`. Without it, liquids block paths and the body never walks into one |
| `liquidCost` | Extra cost of each step with the body in a liquid, on top of the liquid's slowdown (water: 1/0.6 − 1 ≈ 0.67). The goblin uses 1, so a water step costs about 2.7 and it only swims when going around is much longer |
| `searchRadiusHorizontal`, `searchRadiusVertical` | Size of the snapshot around the entity, in blocks. Goals outside it are clamped to its border, and the path ends there (a partial path) |
| `maxSearchNodes` | Most cells the search may expand |
| `repathSeconds` | Least time between two paths of a following entity |

**PathScheduler** (owned by `EntityHandler_Server`):

1. Actions call `Request(mob, goal)`. Requests wait in a FIFO queue, one per entity: a newer request of the same entity replaces the older one (`EntityPath.serial`).
2. At the end of the tick, up to `MAX_PATHS_PER_TICK` (4) requests copy a snapshot of `(2·H+1)² × (2·V+1)` voxels around their entity into a pooled `PathWorker`, and start a `FindPathJob`. The copy takes whole z rows of each chunk the window touches. Unloaded chunks and the space below the world are copied as walls (`NavTables.WALL_CODE`).
3. At the start of the next tick the jobs are completed. Their waypoints (feet positions, collinear ones removed, at most 128) are copied into the entity's `EntityPath`, and it gets `PATH_READY` or `PATH_FAILED`. Results of entities that died, cancelled or asked again in the meantime are thrown away.

**FindPathJob** (Burst): a standable cell has `agentHeight` free voxels (not solid, liquid nor avoided) over solid ground, for the whole footprint. With `enterLiquids`, liquids count as free and a liquid cell over more liquid is standable too (swimming), but never a cell with liquid right above it. The start and the goal snap to the nearest standable cell. Costs are 1 straight, √2 diagonal, extra for jumps and falls, and extra next to avoided blocks. Slow voxels multiply a step by 1 + their penalty (`VoxelMoveEffects` path costs): the ground under the cell adds `max(0, 1/speed − 1) + max(0, 1 − acceleration)` (ice about +0.9 for its poor control) and each different voxel of the body adds `max(0, 1/speed − 1)` (leaves about +0.43), so MOBs go around them when the detour is short. Costs never drop below the base, so the heuristic stays admissible; the heuristic is octile plus height. `g`, `parent` and `stamp` arrays are never cleared: each search raises a generation number instead. The open set is a binary heap with lazy deletion. Out of nodes, or with a clamped goal, it returns the path to the reached cell closest to the goal.

`PathFollower` steers the body along an `EntityPath`: a waypoint is reached when the feet are on it sideways and at its height (after a fall, once the body landed), and the body jumps or walks off edges by itself.

## Perception

A `PerceptionProfile` is named and only scans while the current state lists it. Every `scanIntervalSeconds` (0 = every tick; staggered by entity code), the `EntityRadar`:

1. walks the registry lists of the `targets` types in every chunk the range touches;
2. skips entities out of range (box test, then squared distance) or out of the field of view (`fovHorizontal`/`fovVertical`, 0 = all around; yaw is `rotation.y`);
3. runs the `filters` in order. A filter can reject the entity or pass a value in `meta`;
4. posts a `SEES_ENTITY` for every entity that passed.

Scans never change other entities; side effects belong to actions.

**Line of sight.** `lineOfSight` is `NONE` (sees through every block) or `RAY`. A `RAY` is a voxel walk (Amanatides & Woo) from the eyes to the middle of the other entity, then to its eyes if the middle is hidden (behind a low wall). It's only cast after the range, field of view and filters passed. The voxels of both ends are skipped, and voxels of unloaded chunks always block. What blocks is compiled into a table per profile the first time it's used:

- `blockedBy`: `COLLIDERS` (voxels that add to the collider, like players collide with), `OPAQUE` (voxels that hide what's behind them) or `ANY` (every visible voxel);
- `seeThrough` and `alsoBlockedBy`: block names removed from or added to that set;
- `liquidsBlock`: liquids block too.

**Nearest only.** With `nearestOnly`, a scan posts a single `SEES_ENTITY`, for the nearest entity that passed. Farther candidates skip their rays.

**Target memory.** `SetTarget` remembers the entity of the `SEES_ENTITY` that fired it in `BrainState` (`target`, its incarnation, where and when it was last seen), and `ClearTarget` forgets it. While a perception with `tracksTarget` scans, seeing the target refreshes the memory. When it wasn't seen for `memorySeconds`, or it died or left, `TARGET_LOST` is posted once.

## Dropped items and players

`DroppedItem.json`:

- `Falling` (MergeRadar on): `SeesEntity` → `MergeStack` into resting stacks of the same item; `BodyLanded` → `Resting`.
- `Resting` (asleep): `BodyAirborne` → `Falling`.
- `PickedUp` (body off): `PickupFlight` flies to the player and despawns.
- Any state: `Age 1.667 s` → `ClearOwner` (the player who dropped it can take it back), `PickedUp` → `PickedUp`.

`Player.json`: a single state with the PickupRadar on, whose `SeesEntity` fires `PickupItem`.

- `PickupItem` claims an item that fits completely in the same tick, so two players can't take it. A partial take leaves the rest on the ground. Both send `ITEMPICKUP` (`DroppedItemAI.SendPickup`), so clients play its sound: [Item_Sounds.md](Item_Sounds.md).
- The inventory is sent once at the end of the player's tick (`PlayerAI.OnTickEnd`), with the item-in-hand update when a held slot was filled.
- Players tick before dropped items, so a picked item starts its flight in the same tick.
- At 0 health a player dies (`PlayerAI.Die`): its items drop, it lies dead until it respawns at the world spawn (`PlayerAI.Respawn`). See [Combat.md](Combat.md#player-death).

`DroppedItemAI.OnMoved` calls `Server.MoveEntityBetweenChunks` and `MarkEntityMoved`, shared with MOBs. The save stores the state byte (1 = resting) and the age.

## Monsters

A monster is a `MOB` definition, run by a generic `MobAI` (see `Goblin.json`). Besides the usual fields, a MOB definition has `stats` (required, see [Monster sheet](#monster-sheet)), `movement`, `pathing`, `model`, `activationRadius` (blocks, 0 = always simulated) and `separationRadius` (blocks, 0 = off).

Every definition can also have `faction` (a faction of `Resources/Combat/FACTIONS.json`; without one it's NEUTRAL to everything) `invulnerable` (never takes damage) and, for MOBs, `attackOverrides` (the damage type and element of attacks it uses, see [Combat.md](Combat.md#per-monster-overrides)). Entities also have a runtime `invulnerable` flag (the `God` and `Invulnerable` commands). See [Combat.md](Combat.md).

**Movement actions** (durative, need a `WalkerBody`, `Walk` and `pathing`):

| Action | Fields | Behaviour |
|---|---|---|
| `Wander` | `strideDistance`, `speed` (`WALK`/`RUN`), `pauseSeconds`, `pauseSecondsMax` | Picks a random point at most `strideDistance` blocks (sideways) from where the stride starts, paths to it and walks it. Waypoints farther than `strideDistance` from the start are cut off, so a stride never goes farther, even around obstacles. Then it pauses for a random time between the two pauses. Unreachable points are replaced. Never ends |
| `Attack` | `attack`, `animation`, `windupSeconds`, `recoverySeconds`, `faceTarget` | Faces the target and waits for the attack's cooldown, sends `MOBANIM`, resolves the attack after the windup, then recovers. Fails when the target leaves its reach. See [Combat.md](Combat.md#attacking) |
| `GoToEntity` | `speed`, `stopDistance`, `giveUpSeconds` | Follows the brain's target and holds at `stopDistance`, facing it. With the target on the same level, in sight and flat open ground between them, it walks straight at it; otherwise it follows a path, asking again every `repathSeconds` while the target moved more than 2 blocks from the path's end. Fails when the target is gone, or when it didn't get closer for `giveUpSeconds` |

**The goblin** (`Goblin.json`): 40 health, Speed 0 with `runMultiplier` 2.25 (walk 2 / run 4.5 blocks/s), Jump 1, Fall 2, a sight of 16 blocks (140° × 120°, `RAY` blocked by colliders, nearest player, 4 s of memory).

The goblin is in the GOBLINS faction, its Sight only reports HOSTILE players (`Relation` filter), it has 15 poise, and when it dies it plays Goblin Death (`death.fallSeconds` 2), lies in Goblin Fallen for 30 s and sinks.

- `Wander` (`Wander` with strides of 20 blocks): `SeesEntity` → `SetTarget`, goto `Chase`. `Hurt` → `SetTarget` (the attacker), goto `Chase`.
- `Chase` (`GoToEntity`, running, holds at 1.5 blocks, gives up after 8 s): `TargetInRange` 1.6 → goto `Attack`. `TargetLost` or `ActionFinished` failed → `ClearTarget`, goto `Wander`.
- `Attack` (`Attack` with `BASE_GoblinSlash`, animation `Attack 1`, 0.4 s windup, 0.5 s recovery): `ActionFinished` or `Staggered` → goto `Chase`. `TargetLost` → `ClearTarget`, goto `Wander`.
- `Death` (Pain face, `Despawn`): forced at 0 health.

**Knockback.** `WalkerBody` takes knockback as an impulse (`BodyState.knockback`, slowed by `knockbackDrag`, 10 by default). While knocked back the 2-block ledge guard is off, and a monster pushed more than 1.5 blocks off its path drops it and plans again.

**Network.** `MOBSPAWN` when a client starts seeing it (with its brain state and health), a MOB section in `ENTITYUPDATES` (position, yaw and the flags grounded, moving and jumping, for animation), `MOBSTATE` when its brain state changes, `MOBHEALTH` when its health changes, `MOBANIM` when it starts an attack swing, and the MOB section of `ENTITYDELETEBATCH`. See [Networking.md](Networking.md).

**Saves.** MOBs are saved with the chunk they're in: definition, position, yaw, age and the current bars of their sheet. Dead MOBs are never saved. A loaded MOB starts in its `initialState`. See [World_Save.md](World_Save.md#entity-files).

**Unloading.** Every definition (but players, saved in their own files) has `onUnload`:
- `SAVE` (the default): saved with its chunk when the chunk leaves every player's render distance, and back when it's loaded again.
- `DESPAWN`: deleted instead of saved when its chunk is released (`UnloadChunk` with no clients left, or `ReleaseChunk`), so it never takes disk space after that. It's still saved when the world closes (`ForceUnloadAll`), when a player leaves the world (`Server.Disconnect` releases its chunks with `UnloadChunk(..., playerLeft: true)`) and when a chunk is saved while other players still have it, so the monsters around a player survive leaving and coming back. Only walking away deletes them. The goblin is `DESPAWN`; dropped items are `SAVE`.

`EntityFileHandler.SaveChunkEntities(pos, entities, releasing)` skips `DESPAWN` entities when `releasing` is true; `EntityHandler_Server.UnloadChunk` then removes them with the chunk's other entities.

## Monster sheet

Every MOB has a `MonsterSheet` (Server), built from its definition's `stats` when it spawns. It extends **`CreatureSheet`**, the stats players and monsters share, so combat can treat both alike (`AbstractAI.GetSheet()` returns a player's `CharacterSheet` or a MOB's `MonsterSheet`, null for dropped items). `CharacterSheet` adds what only players have: identity, appearance, equipment weight, weapon drawn, equipment, skills and the hotbar.

| `stats` field | Meaning |
|---|---|
| `strength`, `precision`, `vitality`, `evasion`, `magic`, `charisma` | Base attributes |
| `fireResistance`, `coldResistance`, `lightningResistance`, `poisonResistance`, `curseResistance` | Base resistances |
| `speed` | The Speed attribute: walking speed = `2 + speed/5` blocks/s (`SecondaryAttributeCalculator.CalculateMoveSpeed`, the formula players move with) |
| `health`, `poise` | Optional. Absent: derived from `vitality` with the player formulas (health = 20 × vitality + 20, poise = vitality, at least 1) |
| `mana`, `power`, `sanity`, `protection` | Maximums, 0 when absent (monsters have no skills to derive them from) |
| `physicalDefense`, `magicalDefense`, `damageReductionMultiplier` | Defenses. The multiplier is 1 when absent |
| `hasBlood`, `isImmortal` | Flags. `hasBlood` is true when absent |

"Absent" means the key isn't in the JSON, so 0 can be given on purpose (`MonsterStats.ReadPresentKeys`). A MOB without `stats`, or another type with them, stops loading.

- **Bars** start full. Their current values are saved with the MOB, and the maximums always come from the definition: a rebalanced monster keeps its saved bars, clamped to the new maximums.
- **Health on clients.** `MOBSPAWN` carries the current and maximum health, and `MobAI.OnTickEnd` sends `MOBHEALTH` when either changes. Clients keep them in the MOB's `MobVisual` (`GetHealth`, `GetMaxHealth`) for health bars. Nothing changes a monster's health until attacks exist.
- `DepletableAttribute.Subtract` stops at 0 instead of wrapping around, and `GetFloat()` is 0 for bars with a maximum of 0.


**Clients.** `EntityHandler` builds MOBs with `MobModelCache` and animates them with `MobVisual` (see [Monster visuals](#monster-visuals)). `SmoothMovement` interpolates their position and yaw.

**Console.** `Spawn`, `Despawn` and `Entities` (see [Admin Console](Admin_Console.md#spawn-despawn-and-entities)).

## Monster visuals

Client only. Everything comes from the definition's `model` ([ModelDescriptor](../Assets/Scripts/AI/Data/ModelDescriptor.cs)), so a new monster needs no code.

| Field | Meaning |
|---|---|
| `modelPath`, `scale` | The FBX in Resources, and Blender units → blocks |
| `material` | Template material in Resources, normally `MonsterModels/MonsterMask` |
| `isTransparent` | Optional. Draws it see-through with the template's transparent variant (`material` + `Transparent`, so `MonsterModels/MonsterMaskTransparent`), each texel as solid as the mask's alpha. Painted face texels stay solid. A missing variant logs an error and draws it opaque |
| `maskTexture` | 128² RGBA mask (R skin, G primary, B secondary), as for Character 2.0 models. A is the cut-out (clipped below 0.5), or the opacity of each texel when `isTransparent` |
| `skinColor`, `primaryColor`, `secondaryColor`, `eyeColor`, `hairColor` | `#RRGGBB`. Eyes and hair only colour the face |
| `faceTexture` | Strip of square frames, side by side. Uses the player Face colour code (transparent skin, grey as is, R skin × R, B eyes, G secondary, R = B hair) |
| `faceRect` | `{x, y, size}`: the mask square (pixels, from the top left) where the face is drawn |
| `expressions` | `{name, frame, blinkFrame}`. `blinkFrame` -1 never blinks; a blink frame outside the strip is ignored |
| `defaultExpression` | For states without an `expression` |
| `blinkSeconds`, `blinkRandomSeconds`, `blinkDurationSeconds` | A blink every `blinkSeconds` plus up to `blinkRandomSeconds`, lasting `blinkDurationSeconds` |
| `animatorController` | Animation set in `Resources/Animations/` (built by *Editor Tools/Animations/Build Controllers*) |
| `stances` | `{name, idle, move, air, moveAnimationSpeed}`: animator state names. `air` is optional. `moveAnimationSpeed` is the blocks/s the move clip shows at 1× |
| `defaultStance`, `fadeSeconds` | For states without an `animation`; crossfade seconds |
| `trails` | Optional. Slash trails drawn while an action plays an animator state: `state`, `start`/`end` (fractions of its clip), `anchor`, `baseOffset`/`tipOffset` (blocks along the bone) and `profile`. See [Slash_Trails.md](Slash_Trails.md#monster-swings) |
| `swingSounds` | Optional. Swing sounds heard while an action plays an animator state: `state`, `time` (fraction of its clip) and `attack`, whose sounds are played. See [Combat_Sounds.md](Combat_Sounds.md) |
| `idleSounds` | Optional. Sounds it makes at random while alive: `sounds` (SFX_3D of `SOUNDS_LIST.json`), `volume`, `minSeconds` and `maxSeconds`. See [Combat_Sounds.md](Combat_Sounds.md) |
| `hurtSounds`, `hurtVolume` | Optional. Sounds heard when its health goes down, one picked at random, and their loudness (1). See [Combat_Sounds.md](Combat_Sounds.md) |
| `deathSounds`, `deathVolume` | Optional. Sounds heard when it dies instead of `hurtSounds`, one picked at random, and their loudness (1). Left out: the killing blow plays `hurtSounds` |
| `deathAnimation`, `fallenAnimation`, `deathExpression` | Optional. Animator state played once when it dies, the one held while it lies dead, and its face from then on (left out: `hurtExpression`). Without the animations its dead keep their last pose. See [Combat.md](Combat.md#monster-death) |

Names are checked when loading, on the client and the Server: a missing stance or expression stops loading with the file name. The stance and expression of every brain state are resolved then (`stateStance`, `stateExpression`), and a brain with a model has at most 256 states, sent in one byte.

**MonsterMask shader** (`Shader/Clothing Shaders/MonsterMask.shadergraph`, function `MonsterMask` in [CharacterMask.hlsl](../Assets/Scripts/Rendering/ShaderFunctions/CharacterMask.hlsl)). The CharacterMask graph, with the same voxel lighting, plus a face: inside `_FaceRect` it samples frame `_ExpressionIndex` of `_FaceTexture` (`_FaceFrames` frames) with point filtering and colours it with the Face code. The face texture must be imported with point filter, no mipmaps, clamp, no compression and Non-Power-of-2 *None*. The template material is in Resources so the shader ships in builds.

**Transparent monsters.** One graph serves both surfaces: HDRP lets each material of a Shader Graph pick its Surface Type, so `MonsterMaskTransparent.mat` is the same shader set to Transparent (Alpha blending, no alpha clipping, double sided, back faces first, fog on, no depth prepass, no motion vectors). Being in Resources also keeps its transparent shader variants in builds, which a material switched to transparent only at runtime would lose. Its surface options are tuned in its Inspector, not in code. Alpha is the mask's A: the opaque template clips it at 0.5, the transparent one blends with it, so how see-through each part is gets painted in the mask (the slime's body is about 60–75%). Inside `_FaceRect` the painted face texels are solid, so eyes stay solid on a jelly body.
- **Back faces.** The slime is open at the bottom, so its inside must be drawn to see it from below. *Double-Sided* draws back faces and *Back Then Front Rendering* draws them in a pass of their own, before the front ones, so they always blend behind them, at the price of one more draw per MOB. `MobModelCache` copies the *Double-Sided* setting of the template, so opaque monsters stay single sided. That pass needs *Back Then Front Rendering* on in the graph too, and *Transparent Backface* on in `Assets/HDRPAsset.asset` (Rendering). Without either, the inside isn't drawn at all.
- **Trade-offs.** Without a depth prepass a MOB's own overlapping front faces blend in triangle order, which is fine for convex bodies (slimes). Turn on *Transparent Depth Prepass* in the material for a transparent monster with limbs in front of its body, at the price of hiding other transparent surfaces (water, particles) seen through it. It still casts a full shadow, and with TAA a fast one can ghost a little: *Transparent Writes Motion Vectors* fixes that, but drags the background seen through it along with it.

**MobModelCache** builds once per definition: the model, one material (the template with the mask, face, colours, `_FaceRect` and `_FaceFrames`) and the controller. Every MOB of a definition shares them, so each is one draw call.

**MobVisual** is a plain class per MOB, ticked by `EntityHandler.UpdateMobVisuals` after `SmoothMovement` (no MonoBehaviour or coroutine).

- **Animation.** The animator plays, by name, the stance's `air` state (when not grounded and the stance has one), else `move` (moving flag), else `idle`, crossfading on a change. Controllers have no parameters or transitions. While moving, `animator.speed` is the shown speed over `moveAnimationSpeed` (0.5× to 2.5×). The shown speed is the root's movement, filtered over 0.15 s. Animators use `CullUpdateTransforms`.
- **Face.** The expression's frame (or its blink frame while blinking) goes to `_ExpressionIndex` through the renderers' MaterialPropertyBlocks, merged with `EntityVoxelLight`'s, and only when the frame changes.

**Animation sets for monsters.** Each state names its take with `clip` (see [add_new_animation_set.md](../SOPs/add_new_animation_set.md)), so the controller plays the FBX clips directly; player sets keep placeholders filled by override controllers.

**The goblin.** Colours from `Goblin.blend`; face at `{96, 0, 32}` of the mask; expressions Normal (frame 0, blinks with 3), Evil (1, blinks with 4) and Pain (2, no blink); stances Calm (`Idle`/`Walk`, 0.66 blocks/s) for `Wander` and Combat (`Combat Idle`/`Combat Walk`, 0.65 blocks/s over its 30-frame cycle) for `Chase`, with the Evil face. The clips cover far less ground than the goblin's 2 and 4.5 blocks/s, so they play at up to 2.5×.

## AI Editor and the schema

The AI Editor ([AI_Editor.md](AI_Editor.md)) builds its forms from a schema that Unity exports by reflection whenever AI code changed. Every new AI type must therefore:
1. be `Add<T>`ed to its table in `AITypeRegistry`;
2. have an `[AIDoc]` on its class and on each JSON field;
3. mark hand-read children with `[AIChild]` (`[AIChild("kind")]` for an element of a kind), names with `[AIRef]`, enum strings with `[AIEnum]` and keys that may be left out with `[AIOptional]`;
4. have its loader errors repeated in `DevScripts/AIEditor/web/validate.js`.

The attributes are metadata only (no runtime cost). The exporter warns in Unity's console about missing `[AIDoc]`s.

## Performance

- No per-tick cost for sleeping entities; resting dropped items are asleep.
- No allocations while ticking: events are structs in ring buffers, timers are structs in a heap, rule tables are prebuilt.
- Moving between chunks, despawning and lookups are O(1).
- Perception cost is proportional to the entities of the target types in the chunks the range touches. Rays are only cast for candidates that passed every other test.
- Dormant MOBs cost nothing. An awake MOB costs its body (a few voxel reads per axis through the cached `TerrainReader`, plus 3 for the voxel effects: ground, lowest and highest body voxels) and its staggered scans. A sliding MOB stays awake until its momentum runs out.
- `VoxelMoveEffects` takes 3 × 64 KB of index tables, plus a 512 KB Burst cost table made by the first path search. Path costs add 1 + `agentHeight` table reads per expanded neighbour.
- Paths cost the main thread only the snapshot copy (about 82 KB for the goblin's 49×17×49 window), at most 4 per tick. The A\* runs in Burst on a worker thread, with pooled persistent buffers.
- Tune with `PathScheduler.MAX_PATHS_PER_TICK`, `searchRadius*`, `maxSearchNodes`, `scanIntervalSeconds` and `activationRadius`.
- Sheets: about 18 small objects per MOB, allocated once when it spawns. Per tick, the step reads the Speed attribute and `OnTickEnd` compares 2 health values; `MOBHEALTH` (9 bytes) is only sent when health changes.
- Saves: a MOB record is 35 bytes. `DESPAWN` MOBs take none once their chunk is released.
- Visuals: one draw call per MOB (shared material per definition), one animator layer without transitions, `MobVisual.Tick` is a few comparisons, and property blocks are written only on face changes and blinks. `MOBSTATE` (6 bytes) is sent only when a brain state changes.

## Roadmap

- **Phase 2 (done):** `WalkerBody`, movement capabilities, `Box` vision, Burst A\* pathfinding, ray line of sight, target memory, the goblin, MOB network and saves, console commands, dormancy.
- **Phase 3 (done):** monster visuals: the MonsterMask shader with faces, expressions and blinking, monster animation sets, stances driven by the movement flags and the brain states, `MOBSTATE`.
- **Phase 4 (done):** monster stats: `CreatureSheet`, `MonsterSheet` and the `stats` block, Speed driving movement, bars saved with MOBs, `MOBHEALTH`, the `onUnload` flag.
- **Phase 5 (done):** natural spawning: spawn tables per region and category, picked by noise boxes and blended at borders, conditions (biome, height, light, time, ground block, `Any`, `Not`), caps per spawn cell and per rule, `spawnCategory`, `SpawnInfo`. See [Entity_Spawning.md](Entity_Spawning.md).
- **Phase 6 (done):** voxel movement effects on monsters: `WalkerBody` momentum like the player's, ice, leaves and liquids read from the player's movement behaviours (`VoxelMoveEffects`), and slow voxels costing more in paths.
- **Combat (done):** attacks, the damage pipeline, factions, melee, projectiles and voxel damage, the HUD and enemy health bars, monster death and player death and respawn. See [Combat.md](Combat.md). Area and Direct deliveries wait for content that uses them.
- **Phase 7 (on hold):** NPCs: the `Schedule` selector, placement when chunks load, long-distance travel.
