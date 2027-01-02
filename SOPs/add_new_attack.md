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
    "voxelDamage": "FALLBACK",                      // FALLBACK (default): damages the voxel it reaches when it hit no entity. NEVER: never touches voxels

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

**Heals:** a heal attack uses a `Heal` effect, with `relations` `["ALLY"]` and `hitSelf` true. Give it `"voxelDamage": "NEVER"`.

**Voxels:** only `Damage` effects hurt voxels, and only when the attack hit no entity. Voxels take 10% (`voxelNonBreakMultiplier` in `COMBAT.json`) of damage whose element isn't `VOXEL_BREAK`, so give tools that should mine well the `VOXEL_BREAK` element. A player's swing mines the voxel under the crosshair if it's within the delivery's reach.

**Projectiles:** use a `Projectile` delivery instead of `Melee`:

```
    "delivery": {
        "type": "Projectile",                       // Flies through the world and hits what it passes
        "speed": 18,                                // Launch speed, in blocks per second
        "gravity": 20,                              // Fall, in blocks per second squared (0: flies straight)
        "radius": 0.15,                             // Size against hitboxes, in blocks
        "maxDistance": 24,                          // Blocks it flies before it disappears
        "maxTargets": 1,                            // Targets it hits before stopping (0: every one on its way)
        "aimArc": true,                             // Monsters lob it onto the middle of their target
        "launchOffset": 0.5,                        // Blocks ahead of the eyes it starts from
        "texture": "Projectiles/Stone",             // Drawn as this picture of Resources, always facing the camera
        "spinDegrees": 720                          // Spin while flying, in degrees per second
    },
```

Give it exactly one way to be drawn:
- `texture`: a picture in `Resources/Projectiles/` (path without extension), 32×32 pixel art like an item's. It always faces the camera, so round things (stones, orbs) never look flat.
- `item`: an item of `ITEM_LIST.txt`, drawn like a dropped item.
- `prefab`: a prefab path in `Resources` (arrows, fireballs with trails).

On flat ground it reaches at most speed² / gravity blocks: the monster's `TargetInRange` distance should stay below that. Its damage is taken from the thrower's stats when it's thrown.

**Items thrown by players:** the attack in the `throwAttack` of an item (see `add_new_item.md`). Copy `BASE_PebbleThrow.json`. It uses these fields:
- `throwRange`, instead of `speed`: blocks away it lands on flat ground. Aiming up makes a higher arc, never a farther one. It needs `gravity`, and can't be used with `aimArc`.
- `rangeAttribute`, `rangeStep` and `rangePerStep` (optional): every full `rangeStep` points of that attribute add `rangePerStep` blocks.
- `thrownItem`: true, instead of `texture`, `item` or `prefab`. It's drawn as the item that was thrown. Monsters can't use it.
- `maxDistance` counts the whole path, so leave room for high arcs (128 for the pebbles).
- `"wearsWeapon": false`, outside `delivery`: the weapon in the player's hand loses no durability.
- `releaseSeconds`, outside `delivery`: from the click until the item leaves the hand, in the throw animation (0.46). It can't be longer than `cooldownSeconds`.
- `cooldownSeconds`: 1.4 or more, or the next throw cuts the end of the animation.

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
3. In the chasing state, add a rule `{"trigger": {"type": "TargetInRange", "distance": <reach>, "perception": "Sight"}, "goto": "Attack"}`. For a ranged attack, add `"minDistance"` (so it doesn't fire when it's about to melee) and `"attackReady": "<attack>"` (so it only goes to that state once the cooldown is over), like the goblin's `Throw` state.
4. If the animation is new, add it to `Resources/Animations/<Set>/states.json` and run *Editor Tools > Animations > Build Controllers*.
5. Optional: to make this monster's hits deal another damage type or element without a new attack file, add an entry to the entity's `attackOverrides` (`attack`, plus `attackType`, `element` or both). See [Combat.md](../Game%20Details/Combat.md#per-monster-overrides).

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

## Step 3c: Give it sounds (optional)

Add an entry for the attack to `Resources/Audio/COMBAT_SOUNDS.json`: its `swingSounds`, `hitSounds` and their volumes. A projectile can have `impactSounds` instead of `hitSounds`, heard when it stops on anything, even without damage. Without one it's silent. Hits are heard from then on; swings also need the moment they're heard:

- **Weapon:** an `AN_SwingSoundBehaviour` event on each Attack state, in the battle style and its `-FP` copy.
- **Monster:** an entry in `swingSounds` of the entity's `model` (`state`, `time`, `attack`).

See [Combat_Sounds.md](../Game%20Details/Combat_Sounds.md).

## Step 4: Test

- Loading logs nothing from `AttackLoader`, `AITypeRegistry` or `AnimationLoader`.
- With `Health` and `Damage` (Admin Console), the numbers match the terms and the target's defenses.
- The attack doesn't hit through walls, and doesn't hit relations it doesn't list.
- `SeeHitArea true` (Admin Console) draws the volume of each attack as it lands: red when it hit, yellow when it missed. Projectiles show their predicted path.
- An attack that misses every entity chips the voxel it reaches (cracks appear), unless it's `NEVER` or, for monsters, the world rule `mobVoxelDamage` is off.

Both a **Client build** and a **Server build** are needed after adding attacks.
