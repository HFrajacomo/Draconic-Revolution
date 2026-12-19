# [SOP] Adding New Attacks

## Overview

An attack says how something hits, what it may hit and what it does. Monsters use attacks through the `Attack` action of their brain, and players through the swings of their battle style. One attack file can serve many monsters and weapons. Attacks are loaded by the `AttackLoader` on both builds, but only the Server resolves hits. See [Combat.md](../Game%20Details/Combat.md).

Attacks can also be made with the **AI Editor** (`DevScripts/AIEditor/run_ai_editor.bat`, see [AI_Editor.md](../Game%20Details/AI_Editor.md)): **+ New** under *Attacks* creates the file and registers it.

## Step 1: Register the attack

Add the file name (without `.json`) to the end of `Assets/Resources/Combat/Attacks/ATTACK_LIST.txt`. An attack's code is its line, and clients send it in `PLAYERATTACK`. Client and Server builds must have the same list.

## Step 2: Create the attack

Create `Assets/Resources/Combat/Attacks/<Name>.json`. Write a header comment saying who uses it, and comment every field:

```
/*
The goblin's basic claw slash. Used by the Attack action of Goblin.json. Base damage is Strength x 2.
*/
{
    "name": "BASE_GoblinSlash",                     // Must match the file name and its line in ATTACK_LIST.txt
    "targets": ["PLAYER", "MOB"],                   // EntityTypes it can hit: PLAYER, MOB, NPC
    "relations": ["HOSTILE"],                       // Relations it hits: HOSTILE, NEUTRAL, ALLY (HOSTILE if left out)
    "hitSelf": false,                               // It can hit the attacker itself (heals on self)
    "cooldownSeconds": 1.2,                         // Least time between two uses by the same entity

    "delivery": {
        "type": "Melee",                            // Hits what is in front of the attacker
        "reach": 0.8,                               // Blocks from its eyes to the closest point of the target's hitbox
        "angle": 67.5,                              // Width of the slash in degrees, around the aim (360: all around)
        "height": 0.2,                              // Half the thickness of the slash, across its plane (which tilts with the aim)
        "maxTargets": 1,                            // Closest targets hit (0: no limit)
        "requireSight": true                        // Doesn't hit through walls
    },

    "effects": [
        {
            "type": "Damage",
            "attackType": "SLASH",                  // SLASH, PIERCE, BLUNT (physical defense), MAGIC (magical defense), TRUE (no defense)
            "element": "NONE",                      // NONE, FIRE, COLD, LIGHTNING, POISON, CURSE (resistance), VOXEL_BREAK (tools: creatures don't resist it)
            "poise": 5,                             // Poise taken from the target
            "terms": [                              // Summed
                {"type": "Attribute", "attribute": "STRENGTH", "multiplier": 2}
            ]
        },
        {
            "type": "Knockback",
            "force": 3,                             // Push away from the attacker, in blocks/s
            "up": 1.5                               // Push upwards, in blocks/s
        }
    ]
}
```

**Terms:**
- `Attribute`: an attacker attribute × `multiplier` + `flat`.
- `Fixed`: an `amount`.
- `WeaponDamage`: the player's main-hand weapon damage × `multiplier`. It's 0 for monsters.

Every monster's basic melee attack uses `Attribute STRENGTH × 2`.

**Heals:** a heal attack uses a `Heal` effect, with `relations` `["ALLY"]` and `hitSelf` true.

## Step 3a: Give it to a monster

In the monster's `Resources/Entities/<Name>.json`, do the following:
1. Make sure the monster has a `faction` (see `Resources/Combat/FACTIONS.json`). Give its Sight perception the filter `{"type": "Relation", "relations": ["HOSTILE"]}`, so it only chases enemies.
2. Add an Attack state with the action below:
   ```
   "action": {
       "type": "Attack",
       "attack": "BASE_GoblinSlash",       // This attack
       "animation": "Attack 1",            // Animator state of its animation set, played once when the swing starts
       "windupSeconds": 0.4,               // Start of the swing to the hit frame
       "recoverySeconds": 0.5,             // Stands still after it
       "faceTarget": true                  // Turns to the target while waiting
   }
   ```
   with rules `ActionFinished → Chase`, `Staggered → Chase` and `TargetLost → ClearTarget → Wander`.
3. In the chasing state, add a rule `{"trigger": {"type": "TargetInRange", "distance": <reach>, "perception": "Sight"}, "goto": "Attack"}`.
4. If the animation is new, add it to `Resources/Animations/<Set>/states.json` and run *Editor Tools > Animations > Build Controllers*.

## Step 3b: Give it to a weapon swing

In the third-person battle style (`Resources/BattleStyles/<Style>.json`, not the `-FP` one), add an event to each Attack state that should hit:

```
"events": [
    {
        "type": "AN_AttackHitBehaviour",
        "json": "{\"normalizedTime\": 0.4, \"attack\": \"BASE_SwordSlash\"}"
    }
]
```

`normalizedTime` is the share of the clip at which the swing lands. The Server only accepts attacks that appear in the player's current battle style.

## Step 4: Test

- Loading logs nothing from `AttackLoader`, `AITypeRegistry` or `AnimationLoader`.
- With `Health` and `Damage` (Admin Console), the numbers match the terms and the target's defenses.
- The attack doesn't hit through walls, and doesn't hit relations it doesn't list.
- `SeeHitArea true` (Admin Console) draws the volume of each attack as it lands: red when it hit, yellow when it missed.

Both a **Client build** and a **Server build** (then run `fix_server.bat`) are needed after adding attacks.
