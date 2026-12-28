# [SOP] Adding New Entities

## Overview

An entity definition describes a kind of server entity: its hitbox, how it moves (body and movement capabilities), how it finds paths (pathing), what terrain it reads (terrain vision), what entities it notices (perceptions), how it decides what to do (brain) and, for monsters, how clients draw it (model). Definitions are commented JSON files in *Resources/Entities*, and they are **only imported if registered** in *Resources/Entities/ENTITY_LIST.txt*.

Read [Entity_AI.md](../Game%20Details/Entity_AI.md) first: it explains the pipeline, the events and how the brain picks rules.

Definitions can be written by hand or with the **AI Editor** (`DevScripts/AIEditor/run_ai_editor.bat`, see [AI_Editor.md](../Game%20Details/AI_Editor.md)): it offers every field with its description, keeps the comments, checks the file as you edit and registers new entities in *ENTITY_LIST.txt*.

The Server spawns `DROP`, `PLAYER` and `MOB` entities through `EntityHandler_Server`. A `MOB` definition is complete on its own: it's synced to clients, saved with its chunk (or deleted, see `onUnload`) and spawned with the Admin Console (`Spawn <name>`). MOBs with a `spawnCategory` also spawn naturally from the spawn tables (see [add_new_spawn_table.md](add_new_spawn_table.md)), and NPCs aren't spawned yet.

## Step 1: Register the entity

Add the entity's name to the end of *ENTITY_LIST.txt*. The list is **append only**: an entity's ID is its line, and IDs will be stored in saves and sent to clients. Lines starting with `#` are comments.

```
DroppedItem
Player
Goblin
```

## Step 2: Create the definition

Create *Goblin.json* in the same folder. The file can have `//` and `/* */` comments. Start it with a `/* */` comment that explains what the entity is, and give every field its own comment. *DroppedItem.json*, *Player.json* and *Goblin.json* (a monster) are complete examples.

```json
{
    "name": "Goblin",                       // Must match the file name and the ENTITY_LIST line
    "entityType": "MOB",                    // PLAYER, NPC, MOB, OBJECT or DROP
    "hitbox": {"x": 0.6, "y": 1.3, "z": 0.6},   // Size in blocks. MOBs: a box from the middle of the feet up
    "skinWidth": 0.1,                       // Collision tolerance around the hitbox
    "eyeOffset": {"x": 0, "y": 1.1, "z": 0},    // Where perceptions look from
    "lifespanSeconds": 0,                   // Despawns after this long. 0 = forever
    "activationRadius": 64,                 // MOBs: stops while no player is this close. 0 = always simulated
    "separationRadius": 0.5,                // MOBs: pushes other MOBs closer than this apart. 0 = off
    "onUnload": "DESPAWN",                  // SAVE (default) or DESPAWN when its chunk leaves every player's render distance. Not for players
    "spawnCategory": "HOSTILE",             // MOBs only (optional): HOSTILE, PASSIVE, AMBIENT or AQUATIC. Needed to appear in spawn tables
    "faction": "GOBLINS",                   // Optional: a faction of Resources/Combat/FACTIONS.json. Left out: NEUTRAL to everything
    "invulnerable": false,                  // Optional: never takes damage

    "stats": { ... },                       // MOBs only (required): its stats
    "death": { ... },                       // MOBs only (optional): how it dies, see Death
    "attackOverrides": [ ... ],             // MOBs only (optional): {attack, attackType, element} per attack whose damage type or element it changes, see Combat.md
    "body": {"type": "..."},
    "terrainVision": {"type": "..."},
    "movement": [ ... ],                    // Walking bodies only
    "pathing": { ... },                     // Entities that find paths only
    "perception": [ ... ],
    "brain": { ... },
    "model": { ... }                        // MOBs only: how clients draw it
}
```

Every polymorphic element has a `"type"`. Unknown types stop loading with a `DeserializationErrorException`, and unknown fields are logged as warnings, so check the console after loading.

Use **seconds** for durations and **blocks per second** for speeds. Never use ticks.

### Body

| type | Fields | Use |
|--|--|--|
| `ProjectileBody` | `gravity`, `maxFallSpeed`, `buoyancy`, `maxRiseSpeed`, `liquidSpeedKeptPerSecond`, `launchVectorRate`, `restHeight`, `wallPushback`, `floatHeight` | Thrown objects: fall, bounce off walls, rest, float. Needs a `terrainVision` |
| `ExternalBody` | | Moved from outside (players). The default when `body` is missing |
| `WalkerBody` | `gravity`, `maxFallSpeed`, `buoyancy`, `maxRiseSpeed`, `acceleration`, `drag`, `stopMomentum`, `knockbackDrag` (optional, 10) | Walks on the ground, steered by movement actions, with momentum like the player's (players use `acceleration` 2.4, `drag` 3.5 and `stopMomentum` 0.3). Ice, leaves and liquids change its movement with the numbers of their voxel JSON (see `SOPs/add_new_block.md`). Needs a `Walk` movement and a `terrainVision` (MOB only) |

### Terrain vision

| type | Reads |
|--|--|
| `Point` | The voxel the entity is in, and the ones above and below |
| `Box` | `radiusHorizontal` and `radiusVertical` blocks around the voxel it's in. A `WalkerBody` needs it to reach past the hitbox by the `Jump` height up and the `Fall` height down (loading says the minimum) |

### Movement and pathing

`movement` lists how a walking body can move. The pathfinder and the body both use it, so an entity never plans a move it can't make.

| type | Fields | Allows |
|--|--|--|
| `Walk` | `runMultiplier`, `turnSpeedDegrees` | Walking on flat ground (required by `WalkerBody`). The walking speed is the `stats` `speed` (2 + speed/5 blocks/s); running is that × `runMultiplier` |
| `Jump` | `height` (whole blocks), `jumpSpeed` (0 = calculated from `height` and the body's gravity) | Climbing ledges and walls up to `height`. Without it, the entity can't climb |
| `Fall` | `maxHeight` (whole blocks) | Dropping into holes up to `maxHeight` deep. Without it, the entity never walks off an edge |

`pathing` has `agentWidth`/`agentHeight` (voxels the body takes, 0 = from the hitbox), `avoidBlocks` (block names never walked into), `enterLiquids` (paths may wade and swim through liquids that aren't avoided, entering by a `Fall` drop or a level step and leaving with a `Jump`), `liquidCost` (extra path cost of each step in a liquid, on top of its slowdown), `searchRadiusHorizontal`/`searchRadiusVertical` (blocks searched around the entity), `maxSearchNodes` and `repathSeconds`. A bigger search finds longer paths but copies more voxels on the main thread: keep it just past the longest distance the entity walks at once (24 blocks for 20-block strides).

### Perceptions

Each perception has a `name` (states turn it on by name), a `range` in blocks, `fovHorizontal`/`fovVertical` in degrees (0 = all around), `lineOfSight`, `targets` (entity types), `scanIntervalSeconds` (0 = every tick) and `filters`. At most 32 perceptions.

- `lineOfSight`: `NONE` sees through everything. `RAY` needs a clear line to the entity, where `blockedBy` (`COLLIDERS`, `OPAQUE` or `ANY`) chooses what blocks it, `seeThrough` and `alsoBlockedBy` take block names out of that set or add them, and `liquidsBlock` makes liquids block too.
- `nearestOnly`: only the nearest entity found is reported, once per scan.
- `tracksTarget` and `memorySeconds`: while it scans, seeing the brain's target (`SetTarget`) keeps it remembered; after `memorySeconds` without seeing it, `TargetLost` fires.

| Filter | Accepts |
|--|--|
| `MergeableStack` | Resting dropped items of the same item with room in their stack (DROP only) |
| `PickupableDrop` | Dropped items nobody is taking, except the ones this entity just dropped |
| `Relation` | `relations` (default `["HOSTILE"]`): only living entities this entity's faction has one of those relations to. Give it to the perception a monster chases with |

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
            "animation": "",                // Stance clients show (model.stances). Empty = parent's, then defaultStance
            "expression": "",               // Face expression clients show (model.expressions). Empty = parent's, then defaultExpression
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
| `TargetLost` | | The target wasn't seen for `memorySeconds`, or it's gone |
| `TargetInRange` | `distance`, `minDistance` (0), `height` (1.5), `perception`, `attackReady` | A perception sees the target, and the closest point of its hitbox is between `minDistance` and `distance` (and within `height` above or below) of the entity's middle. With `attackReady`, only once that attack's cooldown is over |
| `Hurt` | `minDamage` (0) | The entity took at least `minDamage` health this tick. `SetTarget` then targets the attacker |
| `Staggered` | | The entity's poise broke (its action was stopped) |

| Action | Fields | Kind | Does |
|--|--|--|--|
| `Despawn` | | Instant | Removes the entity |
| `Idle` | | Durative | Nothing; the entity can sleep |
| `MergeStack` | | Instant | Merges into the seen stack (DROP only) |
| `PickupItem` | | Instant | Takes the seen item (PLAYER only) |
| `ClearOwner` | | Instant | Lets the dropper pick the item up (DROP only) |
| `PickupFlight` | `seconds` | Durative | Flies to the player that picked it up, then despawns |
| `SetTarget` | | Instant | Remembers the seen entity as the target (use with `SeesEntity`) |
| `ClearTarget` | | Instant | Forgets the target |
| `Wander` | `strideDistance`, `speed` (`WALK`/`RUN`), `pauseSeconds`, `pauseSecondsMax` | Durative | Walks to random points at most `strideDistance` away, pausing between strides. Never ends |
| `GoToEntity` | `speed`, `stopDistance`, `giveUpSeconds` | Durative | Follows the target and holds at `stopDistance`. Fails when the target is gone or unreachable for `giveUpSeconds` |
| `Attack` | `attack`, `animation`, `windupSeconds`, `recoverySeconds`, `faceTarget` (true) | Durative | Faces the target, waits for the cooldown, plays `animation`, hits after the windup, recovers. Fails when the target leaves reach. MOB only. See [add_new_attack.md](add_new_attack.md) |

`Wander` and `GoToEntity` need a `WalkerBody`, a `Walk` movement and `pathing`.

### Unloading

`onUnload` chooses what happens when the entity's chunk leaves every player's render distance:

- `SAVE` (the default): it's saved with the chunk and comes back with it.
- `DESPAWN`: it's deleted instead, so it takes no disk space afterwards. It's still saved when the world closes or a player leaves it, so the ones around players survive a reload. Only walking away deletes them. Use it for monsters that natural spawning will replace.

### Natural spawning (MOB only)

A MOB spawns naturally only if it has a `spawnCategory` and some spawn table of that category lists it (see [add_new_spawn_table.md](add_new_spawn_table.md)). The category also decides which per-cell cap it counts against, also when it was spawned by a command. Tables refuse entities of another category, so a goblin can't end up in a `PASSIVE` table. Natural MOBs usually use `"onUnload": "DESPAWN"`, since spawning refills the world.

### Stats (MOB only)

Every MOB needs `stats`. They build its `MonsterSheet`, which has the same stats as a player's `CharacterSheet` without equipment or skills:

```json
"stats": {
    "strength": 2, "precision": 3, "vitality": 1,       // Base attributes
    "evasion": 3, "magic": 0, "charisma": 0,
    "fireResistance": 0, "coldResistance": 0,           // Base resistances
    "lightningResistance": 0, "poisonResistance": 2, "curseResistance": 0,
    "speed": 0,                                         // Walks at 2 + speed/5 blocks/s (the player formula)
    "mana": 0, "power": 0, "sanity": 0, "protection": 0,// Maximums: 0 when absent
    "physicalDefense": 0, "magicalDefense": 0,
    "damageReductionMultiplier": 1,                     // 1 when absent
    "hasBlood": true,                                   // true when absent
    "isImmortal": false
}
```

- **Health and poise** come from `vitality` like a player's (health = 20 × vitality + 20, poise = vitality) unless you give `health` or `poise`.
- Leaving a key out isn't the same as giving 0: absent `health`, `poise`, `damageReductionMultiplier` and `hasBlood` take the defaults above.
- Running speed is the `Walk` `runMultiplier` times the walking speed. To make a monster faster, raise `speed`. Speed effects will change it in game.
- Bars start full and their current values are saved with the MOB.

### Death (MOB only)

Every MOB dies the same way, without a brain state: it plays its model's `deathAnimation`, lies in its `fallenAnimation`, sinks into the ground and is removed. It can't be hit or targeted meanwhile, and it's never saved. Every value is optional; left out, it uses `Resources/Combat/COMBAT.json`:

```json
"death": {
    "fallSeconds": 2,                       // Length of the death animation, before it lies (deathFallSeconds: 2)
    "corpseSeconds": 30,                    // How long it lies before sinking (corpseSeconds: 30)
    "sinkSeconds": 1.5,                     // How long it takes to sink (sinkSeconds: 1.5)
    "sinkDepth": 1.5                        // Blocks it sinks (hitbox height + sinkExtraDepth 0.2)
}
```

Set `fallSeconds` to the length of the death clip (frames / fps), so it lies right when the clip ends. Brains with an old `deathState` still load, with a warning.

### Model (MOB only)

```json
"model": {
    "modelPath": "MonsterModels/Goblin",                // FBX under Resources, without extension
    "scale": 0.315,                                     // Blender units -> blocks
    "material": "MonsterModels/MonsterMask",            // Template material (MonsterMask shader)
    "isTransparent": false,                             // Optional: see-through, with MonsterModels/MonsterMaskTransparent (material + Transparent)
    "maskTexture": "MonsterModels/Textures/Goblin",     // RGBA mask: R skin, G primary, B secondary, A cut-out (opacity when transparent)
    "skinColor": "#7C8A54",                             // Hex colours of the mask channels
    "primaryColor": "#6E543C",
    "secondaryColor": "#AC9C74",
    "eyeColor": "#ECC840",                              // Face only: eyes (only blue) and hair (red = blue)
    "hairColor": "#2E2820",
    "faceTexture": "MonsterModels/Textures/Goblin_Face",// Strip of square frames, Face colour code
    "faceRect": {"x": 96, "y": 0, "size": 32},          // Mask pixels (from the top left) where the face is drawn
    "expressions": [
        {"name": "Normal", "frame": 0, "blinkFrame": 3},// blinkFrame -1 never blinks
        {"name": "Pain", "frame": 2, "blinkFrame": -1}
    ],
    "defaultExpression": "Normal",
    "hurtExpression": "Pain",                   // Optional: face shown when its health goes down
    "hurtSeconds": 0.4,                         // Optional: how long the hurt face stays (0.4)
    "healthBarHeight": 1.65,                    // Optional: blocks above the feet where its health bar is drawn (hitbox height + 0.35)
    "blinkSeconds": 3, "blinkRandomSeconds": 3, "blinkDurationSeconds": 0.15,
    "animatorController": "Goblin",                     // Animation set in Resources/Animations
    "stances": [
        {"name": "Calm", "idle": "Idle", "move": "Walk", "air": "", "moveAnimationSpeed": 0.66}
    ],
    "defaultStance": "Calm",
    "deathAnimation": "Death",                          // Optional: animator state played once when it dies
    "fallenAnimation": "Fallen",                        // Optional: animator state held while it lies dead
    "swingSounds": [{"state": "Attack 1", "time": 0.25, "attack": "BASE_GoblinSlash"}],  // Optional: swing sounds of its attacks, see Combat_Sounds.md
    "idleSounds": {"sounds": ["Slime_Idle_1", "Slime_Idle_2"], "volume": 1, "minSeconds": 6, "maxSeconds": 15},  // Optional: sounds it makes at random while alive
    "hurtSounds": ["Goblin_Hurt_1", "Goblin_Hurt_2"], "hurtVolume": 1,  // Optional: heard when its health goes down
    "deathSounds": ["Goblin_Death"], "deathVolume": 1,  // Optional: heard when it dies, instead of hurtSounds
    "deathExpression": "Pain",                          // Optional: its face from its death on (hurtExpression)
    "fadeSeconds": 0.2                                  // Crossfade between animator states
}
```

- **Mask texture:** import it like the character masks (no mipmaps, not sRGB, point filter, clamp, no compression).
- **Exporting the FBX:** export only the monster's mesh and its `CharacterArmature`, with the settings of [add_new_character_model.md](add_new_character_model.md) and **Bake Animation → Simplify at 0**. Blender's default of 1 drops small movements, so the feet slide while the monster stands still. In the FBX's import settings in Unity, keep Anim. Compression at Keyframe Reduction with a Rotation Error of **0.05**: a higher one brings the sliding back. Then run **Editor Tools > Animations > Build Controllers**.
- **Transparency:** `isTransparent` draws the monster see-through (slimes, ghosts), each texel as solid as the mask's alpha: paint it in the mask (0 = invisible, 255 = solid), keeping alpha 0 where nothing is UV'd. Painted face texels stay solid. Its look (blending, depth prepass, motion vectors) is set in the Inspector of `MonsterMaskTransparent.mat`, shared by every transparent monster; see [Entity_AI.md](../Game%20Details/Entity_AI.md#monster-visuals).
- **Face texture:** frames of `faceRect.size` side by side, drawn with the player Face colour code (transparent skin, grey as is, only red skin × R, only blue eyes, only green secondary, red = blue hair). Import it with point filter, no mipmaps, clamp, no compression, Non-Power-of-2 *None*, sRGB on. Reserve the `faceRect` square of the mask for it.
- **Expressions:** a `blinkFrame` outside the strip is ignored, so blink frames can be painted later.
- **Stances:** `idle`, `move` and `air` (optional) are states of the animation set, played by name. `moveAnimationSpeed` is the blocks/s the move clip covers at 1×: clients play it faster or slower (0.5× to 2.5×) to match the shown speed. Measure it as the planted foot's ground speed in Blender (BU/s × `scale`).
- **Animation set:** make one in *Resources/Animations/<Name>/* whose states name their takes with `clip` (see [add_new_animation_set.md](add_new_animation_set.md#monster-animation-sets)), then run *Editor Tools > Animations > Build Controllers*.
- Brain states pick a stance with `animation` and an expression with `expression`. Names are checked when loading, and a brain with a model has at most 256 states.

See [Entity_AI.md](../Game%20Details/Entity_AI.md#monster-visuals).

A state with no perception, no running action that keeps it awake and a resting body **sleeps** and costs nothing. Prefer states that sleep while nothing happens, and use `scanIntervalSeconds` on perceptions that don't need to scan every tick.

## Step 3: Adding a component in C#

A new trigger, action, filter, body, terrain vision, selector or brain is a `[Serializable]` subclass of its base class (see [Entity_AI.md](../Game%20Details/Entity_AI.md#classes)):

1. Write it in the matching folder of *Assets/Scripts/AI/* with the prefix of its kind (`TR_`, `AA_`, `EF_`, `MV_`). Public fields are read from the JSON; convert seconds to ticks in `PostDeserialize` with `EntityDefinition.SecondsToTicks`.
2. Keep it **stateless**: it's shared by every entity of the definition. Per-entity data goes in `AbstractAI` (`bodyState`, `brainState`, `actionContext`).
3. `Add<T>("Name")` it to the matching table of `AITypeRegistry` (with the keys it reads by hand, if any).
4. Give the class and each JSON field an `[AIDoc("…")]`, and mark hand-read children `[AIChild]`, names `[AIRef]`, enum strings `[AIEnum]` and keys that may be left out `[AIOptional]` (see [AI_Editor.md](../Game%20Details/AI_Editor.md#attributes)). After the next compile, the AI Editor offers it. Unity's console warns about missing `[AIDoc]`s.
5. Throw a `DeserializationErrorException` in `PostDeserialize` if it's used by an entity type it doesn't support, and repeat the check in `DevScripts/AIEditor/web/validate.js` so the editor shows it.
6. A new event needs a value in `EntityEventType` before `COUNT`.

## Step 4: Test

Open the Loader scene and check that nothing is logged by `EntityLoader`, `EntityDefinition`, `PolymorphicJson` or `AITypeRegistry`. For a MOB, open a world in Debug Mode and run `Spawn <name>` in the Admin Console, then `Entities` to see it counted. Server-side changes need a new Server build; definitions are also loaded by clients, so changing them needs a Client build too.
