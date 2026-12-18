# [SOP] Adding New Entities

## Overview

An entity definition describes a kind of server entity: its hitbox, how it moves (body), what terrain it reads (terrain vision), what entities it notices (perceptions), and how it decides what to do (brain). Definitions are commented JSON files in *Resources/Entities*, and they are **only imported if registered** in *Resources/Entities/ENTITY_LIST.txt*.

Read [Entity_AI.md](../Game%20Details/Entity_AI.md) first: it explains the pipeline, the events and how the brain picks rules.

At the moment only the `DROP` and `PLAYER` entity types are spawned by the Server, through `EntityHandler_Server`. Monsters (`MOB`) and NPCs need Phase 2 (spawning, network and saves) before a definition of theirs can appear in the world.

## Step 1: Register the entity

Add the entity's name to the end of *ENTITY_LIST.txt*. The list is **append only**: an entity's ID is its line, and IDs will be stored in saves and sent to clients. Lines starting with `#` are comments.

```
DroppedItem
Player
Goblin
```

## Step 2: Create the definition

Create *Goblin.json* in the same folder. The file can have `//` and `/* */` comments. Start it with a `/* */` comment that explains what the entity is, and give every field its own comment. *DroppedItem.json* and *Player.json* are complete examples.

```json
{
    "name": "Goblin",                       // Must match the file name and the ENTITY_LIST line
    "entityType": "MOB",                    // PLAYER, NPC, MOB, OBJECT or DROP
    "hitbox": {"x": 0.6, "y": 1.2, "z": 0.6},   // Size in blocks
    "skinWidth": 0.1,                       // Collision tolerance around the hitbox
    "eyeOffset": {"x": 0, "y": 1, "z": 0},  // Where perceptions look from
    "lifespanSeconds": 0,                   // Despawns after this long. 0 = forever

    "body": {"type": "..."},
    "terrainVision": {"type": "..."},
    "perception": [ ... ],
    "brain": { ... }
}
```

Every polymorphic element has a `"type"`. Unknown types stop loading with a `DeserializationErrorException`, and unknown fields are logged as warnings, so check the console after loading.

Use **seconds** for durations and **blocks per second** for speeds. Never use ticks.

### Body

| type | Fields | Use |
|--|--|--|
| `ProjectileBody` | `gravity`, `maxFallSpeed`, `buoyancy`, `maxRiseSpeed`, `liquidSpeedKeptPerSecond`, `launchVectorRate`, `restHeight`, `wallPushback`, `floatHeight` | Thrown objects: fall, bounce off walls, rest, float. Needs a `terrainVision` |
| `ExternalBody` | | Moved from outside (players). The default when `body` is missing |

### Terrain vision

| type | Reads |
|--|--|
| `Point` | The voxel the entity is in, and the ones above and below |

### Perceptions

Each perception has a `name` (states turn it on by name), a `range` in blocks, `fovHorizontal`/`fovVertical` in degrees (0 = all around), `lineOfSight` (`NONE`), `targets` (entity types), `scanIntervalSeconds` (0 = every tick) and `filters`. At most 32 perceptions.

| Filter | Accepts |
|--|--|
| `MergeableStack` | Resting dropped items of the same item with room in their stack (DROP only) |
| `PickupableDrop` | Dropped items nobody is taking, except the ones this entity just dropped |

### Brain

```json
"brain": {
    "type": "StateMachine",
    "selector": {"type": "Triggers"},
    "initialState": "Idle",
    "anyState": [ rules ],
    "states": [
        {
            "name": "Idle",
            "parent": "",                   // Optional: inherits the parent's rules
            "initialChild": "",             // Optional: entering this state enters the child
            "perception": ["Sight"],        // Perceptions that scan in this state
            "disableBody": false,           // Stops physics in this state
            "action": {"type": "Idle"},     // Durative action of the state
            "animation": "",                // Read, used by the client in Phase 3
            "expression": "",               // Read, used by the client in Phase 3
            "rules": [
                {
                    "trigger": {"type": "SeesEntity", "perception": "Sight"},
                    "action": {"type": "..."},  // Optional, instant actions only
                    "goto": "Chase",            // Optional
                    "priority": 0,              // Higher is tested first
                    "cooldownSeconds": 0        // Time before this rule can fire again
                }
            ]
        }
    ]
}
```

| Trigger | Fields | Fires when |
|--|--|--|
| `SeesEntity` | `perception` (empty = any) | A perception found an entity that passed its filters |
| `Age` | `seconds` | The entity reaches that age (again after its age is reset) |
| `BodyLanded` | | The body comes to rest |
| `BodyAirborne` | | The body loses its support |
| `PickedUp` | | A player took this item |
| `ActionFinished` | `result`: `ANY`, `SUCCESS` or `FAIL` | The state's durative action ended |

| Action | Fields | Kind | Does |
|--|--|--|--|
| `Despawn` | | Instant | Removes the entity |
| `Idle` | | Durative | Nothing; the entity can sleep |
| `MergeStack` | | Instant | Merges into the seen stack (DROP only) |
| `PickupItem` | | Instant | Takes the seen item (PLAYER only) |
| `ClearOwner` | | Instant | Lets the dropper pick the item up (DROP only) |
| `PickupFlight` | `seconds` | Durative | Flies to the player that picked it up, then despawns |

A state with no perception, no running action that keeps it awake and a resting body **sleeps** and costs nothing. Prefer states that sleep while nothing happens, and use `scanIntervalSeconds` on perceptions that don't need to scan every tick.

## Step 3: Adding a component in C#

A new trigger, action, filter, body, terrain vision, selector or brain is a `[Serializable]` subclass of its base class (see [Entity_AI.md](../Game%20Details/Entity_AI.md#classes)):

1. Write it in the matching folder of *Assets/Scripts/AI/* with the prefix of its kind (`TR_`, `AA_`, `EF_`). Public fields are read from the JSON; convert seconds to ticks in `PostDeserialize` with `EntityDefinition.SecondsToTicks`.
2. Keep it **stateless**: it's shared by every entity of the definition. Per-entity data goes in `AbstractAI` (`bodyState`, `brainState`, `actionContext`).
3. Add its `"type"` name to the matching `switch` of `AITypeRegistry`.
4. Throw a `DeserializationErrorException` in `PostDeserialize` if it's used by an entity type it doesn't support.
5. A new event needs a value in `EntityEventType` before `COUNT`.

## Step 4: Test

Open the Loader scene and check that nothing is logged by `EntityLoader`, `EntityDefinition`, `PolymorphicJson` or `AITypeRegistry`. Server-side changes need a new Server build (and `fix_server.bat`).
