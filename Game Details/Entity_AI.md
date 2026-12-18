# Entity AI

Every server entity (players, dropped items and, later, monsters and NPCs) runs through one data-driven pipeline. An entity kind is described by a commented JSON **definition** in `Assets/Resources/Entities/`. Its behaviour comes from shared C# components that the definition picks by name. The simulation is server only: clients receive positions and states through the usual entity messages (see [Networking.md](Networking.md)).

To add an entity kind, follow [SOPs/add_new_entity.md](../SOPs/add_new_entity.md).

## Overview

```
TimeOfDay.Update ──► EntityHandler_Server.RunEntities()   (exactly TimeOfDay.tickRate = 40 times per second)
                        1. currentTick++, TerrainReader cache cleared
                        2. due timers fire (lifespans, Age triggers)
                        3. EntityRegistry.TickActive(): every awake entity runs AbstractAI.Tick()
                              PLAYER → NPC → MOB → OBJECT → DROP
                        4. EntityRegistry.Sweep(): slots and codes of dead entities are freed

AbstractAI.Tick():
   events posted since last tick ─► brain
   body.Step               (physics + terrain vision ─► BODY_LANDED / BODY_AIRBORNE)
   perceptions of the state (entity radar ─► SEES_ENTITY)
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
| [DroppedItemAI](../Assets/Scripts/AI/Definitions/Entities/DroppedItemAI.cs), [PlayerAI](../Assets/Scripts/AI/Definitions/Entities/PlayerAI.cs) | Kind-specific data and hooks only (item stack, inventory batching, network and persistence accessors) |
| [EntityDefinition](../Assets/Scripts/AI/Data/EntityDefinition.cs) | A loaded JSON definition, shared by every entity of the kind and never changed after loading |
| [EntityLoader](../Assets/Scripts/Loading/EntityLoader.cs) | Loads `ENTITY_LIST` and every definition. Runs last in `GameLoader` |
| [PolymorphicJson](../Assets/Scripts/Loading/Helper/PolymorphicJson.cs) | Finds top-level values and array elements in JSON text, and warns about unknown keys |
| [AITypeRegistry](../Assets/Scripts/Loading/Helper/AITypeRegistry.cs) | Creates every polymorphic component from its `"type"` with an explicit `switch` (no reflection, IL2CPP safe) |

Components (all stateless and shared: per-entity data lives in the `AbstractAI`):

| Kind | Base | Implementations |
|---|---|---|
| Body | [EntityBody](../Assets/Scripts/AI/Bodies/EntityBody.cs) | `ProjectileBody` (dropped items), `ExternalBody` (players: the client moves them) |
| Terrain vision | [TerrainVision](../Assets/Scripts/AI/TerrainVision.cs) | `Point` (the voxel the entity is in, plus the ones above and below) |
| Perception | [PerceptionProfile](../Assets/Scripts/AI/Data/PerceptionProfile.cs) + [EntityRadar](../Assets/Scripts/AI/EntityRadar.cs) | Range, field of view, line of sight, target types, filters |
| Filter | [EntityFilter](../Assets/Scripts/AI/Perception/EntityFilter.cs) | `MergeableStack`, `PickupableDrop` |
| Brain | [AIBrain](../Assets/Scripts/AI/Brain/AIBrain.cs) | `StateMachine` ([HierarchicalStateMachineBrain](../Assets/Scripts/AI/Brain/HierarchicalStateMachineBrain.cs)) |
| Selector | [StateSelector](../Assets/Scripts/AI/Brain/StateSelector.cs) | `Triggers` |
| Trigger | [AITrigger](../Assets/Scripts/AI/Triggers/AITrigger.cs) | `SeesEntity`, `Age`, `BodyLanded`, `BodyAirborne`, `PickedUp`, `ActionFinished` |
| Action | [AIAction](../Assets/Scripts/AI/Actions/AIAction.cs) | `Despawn`, `Idle`, `MergeStack`, `PickupItem`, `ClearOwner`, `PickupFlight` |

`PathingProfile` and `ModelDescriptor` are already read from definitions but are not used yet (see [Roadmap](#roadmap)).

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

## Brain: hierarchical state machine

The brain (`"type": "StateMachine"`) is a set of **states**. A state has:

- `perception`: the perceptions that scan while in it;
- `action`: an optional **durative** action that runs while in it (an instant one runs once on entering);
- `rules`: `trigger` → optional instant `action` and/or `goto` a state, with `priority` and `cooldownSeconds`;
- `parent` and `initialChild`: a parent's rules apply to all its children, and entering a parent enters its `initialChild` (down to a leaf);
- `disableBody`: stops the body while in it;
- `animation` and `expression`: read now, used by the client phase.

`anyState` rules apply in every state.

When an event arrives, the **selector** is asked first and may change the state (`Triggers` never does: states only change through `goto`). Then the rules listening to that event type are tested from the highest priority; the first whose trigger passes fires. Ties keep the most specific rule first (the state, then its parents, then `anyState`). The tables per state and event type are built when loading, so an event costs one array lookup and the rules that listen to it.

Rules can only fire **instant** actions. Anything that takes time is the action of a state, so each entity runs at most one durative action, whose data fits in its `ActionContext`.

A brain handles at most 64 events per pass (`MAX_EVENTS_PER_PASS`), so rules that bounce between states can't freeze the Server.

This brain is meant to also drive NPCs: a `Schedule` selector will pick the top-level state from the time of day, while rules handle interruptions.

## Bodies and terrain vision

`TerrainVision` limits what a body may read to a box around the entity (`Point`: the voxels below, at and above it). It reads live chunk data through the `TerrainReader`, which caches the last chunk it read from and is cleared every tick (chunks can be unloaded between ticks). Unloaded or out-of-world voxels read as air.

`ProjectileBody` (dropped items) ports the old dropped item physics:

- it moves every tick while not resting, adding gravity (or buoyancy in a liquid column, with drag);
- it only reads the terrain when it enters another voxel, or when asked to (`SetRefreshVision`);
- entering a solid voxel pushes it back out on the side it came from; a voxel appearing where it rests pushes it one voxel up;
- inside a liquid with more liquid above, it rises; at a liquid surface, it floats at `floatHeight`;
- with solid ground below, it rests at `restHeight` above the voxel center.

Launch vectors (from `Item.GenerateForceVector` and items thrown by players) are in blocks per tick of `launchVectorRate`. The shipped values keep the speed items had before the tick fix (the old loop effectively ran at about 30 Hz).

## Perception

A `PerceptionProfile` is named and only scans while the current state lists it. Every `scanIntervalSeconds` (0 = every tick; staggered by entity code), the `EntityRadar`:

1. walks the registry lists of the `targets` types in every chunk the range touches;
2. skips entities out of range (box test, then squared distance) or out of the field of view (`fovHorizontal`/`fovVertical`, 0 = all around; yaw is `rotation.y`);
3. runs the `filters` in order. A filter can reject the entity or pass a value in `meta`;
4. posts a `SEES_ENTITY` for every entity that passed.

`lineOfSight` is only `NONE` for now (sees through every block). Scans never change other entities; side effects belong to actions.

## Dropped items and players

`DroppedItem.json`:

- `Falling` (MergeRadar on): `SeesEntity` → `MergeStack` into resting stacks of the same item; `BodyLanded` → `Resting`.
- `Resting` (asleep): `BodyAirborne` → `Falling`.
- `PickedUp` (body off): `PickupFlight` flies to the player and despawns.
- Any state: `Age 1.667 s` → `ClearOwner` (the player who dropped it can take it back), `PickedUp` → `PickedUp`.

`Player.json`: a single state with the PickupRadar on, whose `SeesEntity` fires `PickupItem`.

- `PickupItem` claims an item that fits completely in the same tick, so two players can't take it. A partial take leaves the rest on the ground.
- The inventory is sent once at the end of the player's tick (`PlayerAI.OnTickEnd`), with the item-in-hand update when a held slot was filled.
- Players tick before dropped items, so a picked item starts its flight in the same tick.

Network and persistence are unchanged: `DroppedItemAI.OnMoved` calls `Server.MoveDropBetweenChunks` and `MarkDropMoved`, and the save stores the state byte (1 = resting) and the age.

## Performance

- No per-tick cost for sleeping entities; resting dropped items are asleep.
- No allocations while ticking: events are structs in ring buffers, timers are structs in a heap, rule tables are prebuilt.
- Moving between chunks, despawning and lookups are O(1).
- Perception cost is proportional to the entities of the target types in the chunks the range touches.

## Roadmap

- **Phase 2:** `WalkerBody`, a terrain-window vision and Burst A* pathfinding on a voxel snapshot (using `PathingProfile`) with a per-tick budget, DDA line of sight, MOB definitions with their network messages and saves, a `Spawn` console command, simulation level of detail far from players.
- **Phase 3:** the client side of `ModelDescriptor`: model, materials and textures, faces and expressions, animator control.
- **Phase 4:** NPCs: the `Schedule` selector, placement when chunks load, long-distance travel.
