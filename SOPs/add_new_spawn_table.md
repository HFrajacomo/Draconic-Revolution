# [SOP] Adding New Spawn Tables

## Overview

A spawn table says which MOBs appear naturally in a region, for one category on one layer. Every region of a layer takes one table per category, picked by noise boxes (see [Entity_Spawning.md](../Game%20Details/Entity_Spawning.md)). Tables are loaded by the `SpawnLoader` on both builds, but only the Server spawns.

Before starting, the MOB must exist (see [add_new_entity.md](add_new_entity.md)) and have a `spawnCategory`.

Tables can also be made with the **AI Editor** (`DevScripts/AIEditor/run_ai_editor.bat`, see [AI_Editor.md](../Game%20Details/AI_Editor.md)): **+ New** under *Spawn tables* creates the file and registers it, and its checks catch wrong entities, categories and conditions before the game loads them.

## Step 1: Register the table

Add the file name (without `.json`) to `Assets/Resources/Spawning/Tables/SPAWN_TABLE_LIST.txt`. Order doesn't matter. Lines starting with `#` or a space are ignored.

## Step 2: Create the table

Create `Assets/Resources/Spawning/Tables/<Name>.json`. Write a header comment that says what the table is for and which tables it borders, and comment every field:

```
/*
GoblinLands: Surface regions of medium danger, where small goblin groups roam the grasslands and forests.
*/
{
    "name": "GoblinLands",                  // Must match the file name and its line in SPAWN_TABLE_LIST.txt
    "category": "HOSTILE",                  // HOSTILE, PASSIVE, AMBIENT or AQUATIC
    "layer": "SURFACE",                     // SURFACE, UNDERGROUND, HELL or CORE
    "noise": [                              // One or more boxes in the category's noises (0 to 1)
        {"danger": [0.40, 0.62], "wildness": [0.0, 1.0], "priority": 0}
    ],
    "rules": [
        {
            "entity": "Goblin",             // A MOB of ENTITY_LIST with this table's spawnCategory
            "weight": 10,                   // Chance against the other rules of the table (at least 1)
            "groupMin": 1,                  // Fewest spawned together (1 if left out)
            "groupMax": 3,                  // Most spawned together (groupMin if left out)
            "placement": "GROUND",          // GROUND (default, caves included), SURFACE (top of the terrain only), AIR or LIQUID
            "capPerCell": 4,                // Most of this entity in a spawn cell. 0: only the category cap
            "conditions": [ ... ]           // All must pass. See Step 3
        }
    ]
}
```

- **Noise boxes:** a region whose danger and wildness are inside a box can take the table. The highest `priority` wins when boxes overlap, and the nearest box wins when none holds the values. Tables whose boxes touch end up in neighbouring regions, so place them in noise space by which tables should border each other. Values near 0.5 are the most common (see the distribution in [Entity_Spawning.md](../Game%20Details/Entity_Spawning.md#picking-a-regions-table)).
- **Cover the whole noise space** of the category on the layer, or regions outside every box take whatever box is nearest.
- **Empty tables** (`"rules": []`) are allowed. Use them for regions where the category doesn't spawn.
- **Caps:** a spawn stops at the category's `capPerCell` (in `SPAWNING.json`) and at the rule's `capPerCell`, whichever comes first.

## Step 3: Conditions

Each condition is an object with a `"type"`:

| Type | Fields |
|---|---|
| `Biome` | `biomes`: codenames of `BIOME_LIST` |
| `Height` | `min`, `max`: feet height inside the layer (0 to 255). At the top level it also limits where the search for a spot looks |
| `TimeOfDay` | `from`, `to`: `"HH:MM"`. `to` before `from` goes past midnight |
| `GroundBlock` | `blocks`: block or object codenames under the feet (`GROUND` and `SURFACE` only) |
| `Light` | `naturalMin`, `naturalMax`, `extraMin`, `extraMax`: 0 to 15. Left out keys keep the whole range |
| `Any` | `conditions`: at least one passes |
| `Not` | `condition`: it fails |

Light is an estimate on the Server that ignores walls, and natural light doesn't change at night: use `TimeOfDay` for night spawns and `Light` for dark places.

A new condition type is a `SpawnCondition` subclass `Add<T>`ed to `AITypeRegistry.SPAWN_CONDITIONS`, with an `[AIDoc]` on the class and its fields so the AI Editor offers it (see [AI_Editor.md](../Game%20Details/AI_Editor.md#adding-a-new-ai-type)).

## Step 4: A new category or setting

Categories and their caps, rates and noise sizes are in `Assets/Resources/Spawning/SPAWNING.json`. A table whose category isn't declared there stops loading. Adding a new category also needs a value in the `SpawnCategory` enum.

## Step 5: Test

1. Start the game and check that loading logs nothing from `SpawnLoader`, `SpawnTable`, `SpawnRule` or `AITypeRegistry`.
2. Walk into a region of the table. `SpawnInfo` names the table of each category, the noise values and the populations.
3. Check the conditions: `SetTime` for `TimeOfDay`, and the light estimate printed by `SpawnInfo` for `Light`.
4. Watch populations in `SpawnInfo` stay under the caps.

A **Server build** (then run `fix_server.bat`) and a **Client build** are needed for the new resources to be included.
