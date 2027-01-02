# Combat

## Overview

Combat is resolved on the Server. Monsters and players use the same **attacks** (JSON files in `Assets/Resources/Combat/Attacks/`). An attack is made of:
- a **delivery**, which finds who it hits;
- **targets** and **relations**, which say what it may hit;
- **effects**, which say what it does to each target.

The rest of this page describes the pieces in the order a hit goes through them:
1. **Starting an attack:**
   - a monster's brain runs the `Attack` action;
   - a player's swing animation sends `PLAYERATTACK`.
2. **Finding targets:** the delivery finds the targets, and the `TargetResolver` filters them.
3. **Damage:** each effect makes a `DamagePacket`.
4. **Resolving:** the `CombatSystem` resolves every packet of the tick through the `DamageResolver`. It then sends HURT and STAGGER to the targets' brains, and kills monsters and players that reached 0 health.

Current scope:
- **Done:** the damage pipeline, factions, melee for players and the goblin, projectiles and voxel damage, the HUD and enemy health bars, monster death, and player death and respawn.
- **Not yet:** Area and Direct deliveries (waiting for content that uses them), loot drops.

## Classes

All are in `Assets/Scripts/Combat/`, except where noted.

| Class | Role |
|---|---|
| `AttackDefinition` | One attack file. Its code is its line in `ATTACK_LIST.txt` (client and Server load the same list) |
| `AttackLoader` | Loads `FACTIONS.json`, `COMBAT.json` and the attacks, on both builds, before the `AnimationLoader` and the `EntityLoader` |
| `AttackDelivery` / `AD_Melee` | How an attack reaches its targets |
| `AttackEffect` / `AE_Damage`, `AE_Heal`, `AE_Knockback` | What an attack does to one target. Each builds one `DamagePacket` |
| `DamageTerm` / `DT_Attribute`, `DT_Fixed`, `DT_WeaponDamage` | Parts of a damage or heal amount, summed |
| `DamagePacket` | One effect on one target: kind, attacker, target, attack type, element, amount, poise, vector, flags |
| `DamageResolver` | The damage formula, one method per stage |
| `CombatSystem` | Queues packets during a tick and resolves them at its end. Owned by `EntityHandler_Server` (`handler.combat`) |
| `TargetResolver` | Can this entity be hit, and what is the attacker's relation to it |
| `FactionTable` / `FactionConfig` | The directional faction matrix from `FACTIONS.json` |
| `CombatConfig` | `COMBAT.json`: player health floor, poise regeneration, stagger time, health bar settings |
| `EnemyHealthBars` | Client: the health and poise bars above monsters, in one mesh and one draw call |
| `UI/HUD/PlayerBarsHUD` | Client: the player's Health and Poise bars on the HUD |
| `CombatSight` | Voxel ray used by deliveries so hits don't go through walls |
| `AI/Actions/AA_Attack` | Brain action of monsters |
| `AI/Triggers/TR_TargetInRange`, `TR_Hurt`, `TR_Staggered` | Triggers for attacking, being hit and being staggered |
| `AI/Perception/EF_Relation` | Perception filter: only entities of some relations (who a monster chases) |
| `Animation/AnimationBehaviour/AN_AttackHitBehaviour` | Battle-style event: the frame a player's swing lands |

## Attacks

The current attacks:

| Attack | Used by | Delivery | Damage | Cooldown |
|---|---|---|---|---|
| `BASE_GoblinSlash` | Goblin's `Attack` action | Melee, reach 1.2, 1 target | Strength × 2, BLUNT | 1.2 s |
| `BASE_SwordSlash` | `BASE_Sword` Attack 1–3 | Melee, reach 2, 1 target | weapon + Strength × 2, SLASH | 0.25 s |
| `BASE_PickaxeSwing` | `BASE_Pickaxe` Attack 1–3 (one shared clip) | Melee, reach 2.5, narrow (20°), 1 target | weapon + Strength × 2, BLUNT, VOXEL_BREAK | 0.4 s |
| `BASE_Punch` | `BASE_Unarmed` Attack 1–3 | Melee, reach 1.7, narrow (20°), 1 target | Strength × 2, BLUNT | 0.25 s |
| `BASE_TorchSwing` | `BASE_Torch` Attack 1 | Melee, reach 1.8, 1 target | Strength × 2, BLUNT, FIRE | 0.5 s |
| `BASE_GoblinRockThrow` | Goblin's `Throw` state (5–14 blocks) | Projectile, speed 18, gravity 20, lobbed, texture `Projectiles/Stone` | Strength × 1.5, BLUNT, poise 5 | 4 s |
| `BASE_PebbleThrow` | `throwAttack` of the pebble items, with the action `BASE_ThrowItem` | Projectile, throwRange 10 (+0.5 per 5 Strength), gravity 20, drawn as the thrown item | Strength × 2, BLUNT, poise 5. Never damages voxels | 1.4 s |

Every player swing lands at `normalizedTime` 0.4 of its clip. Tune each one with `SeeHitArea`. The slash trails of swings are client visuals driven by the same animations, not part of combat: see [Slash_Trails.md](Slash_Trails.md).

```
{
    "name": "BASE_GoblinSlash",
    "targets": ["PLAYER", "MOB"],       // EntityTypes it may hit
    "relations": ["HOSTILE"],           // Relations it hits (HOSTILE if left out)
    "hitSelf": false,                   // It may hit the attacker itself
    "cooldownSeconds": 1.2,             // Per attacker
    "voxelDamage": "FALLBACK",          // FALLBACK (default): damages the voxel it reaches when it hit no entity. NEVER: never
    "delivery": {"type": "Melee", ...},
    "effects": [{"type": "Damage", ...}, {"type": "Knockback", ...}]
}
```

**Timing lives with the animation, not the attack.** Windup and the hit frame depend on the rig, so one attack file works for every rig:
- **Monsters:** the brain's `Attack` action has `windupSeconds` and `recoverySeconds`.
- **Players:** the swing's `AN_AttackHitBehaviour` event has `normalizedTime`.

### Deliveries

Every delivery hits a target when **any part of its hitbox** is inside the delivery's volume, never by testing a single point of it. Convex volumes (Melee, and Area or Direct when they're made) cut the hitbox with their half-spaces through `ConvexClosestPoint` (`Begin`, `SetHitbox`, `AddHalfSpace`, `TryFind`), which also gives the hit point: the part inside nearest the attacker. Projectiles test their path against the hitbox.

**Melee** (`AD_Melee`) is a thin slash from the attacker's eyes, along its aim (yaw and pitch):
- **Shape:** a thin slice of a sphere around the eyes:
  - within `reach` of the eyes;
  - inside `angle` (degrees) around the aim;
  - at most `height` from the plane of the slash. That plane goes through the aim and is level with the attacker's sides, so looking up or down tilts it.
- **Hitting:** a target is hit when any part of its hitbox is inside the slice. The hitbox, the slab and the wedge are all half-spaces, so the part of the hitbox inside the slice is convex: `ConvexClosestPoint` finds its point closest to the eyes exactly. There's a hit when that point exists and is within `reach`, and the target is hit there (the white cube of `SeeHitArea`). A wedge wider than 180° is the union of its two sides, tested one at a time. The slab is `height` + 0.05 thick on each side, so `height` 0 still makes a thin slab.
- **Finding targets:** targets are looked up by the chunk of their feet, so the chunks within `reach` + 2 blocks are searched, which covers a hitbox that crosses a chunk border.
- **`requireSight`:** a voxel ray (`CombatSight`) from the eyes must reach that point, or the target's center.
- **Choosing targets:** candidates are sorted by distance, and only the first `maxTargets` are kept (0 means no limit).
- **Push:** the push direction is horizontal, from the attacker to the target.

Players slash along their look direction (pitch and yaw, as sent in `PLAYERATTACK`), from their camera at their Server position: `PlayerAI.GetAttackOrigin`, 3.8 × the race's scale above the feet (1.71 for humans, 1.28 for dwarves and halflings, `PlayerHitbox.GetEyeHeight`), where their crosshair aims from. Every delivery starts at `GetAttackOrigin`, which is the eyes for everything else; perceptions keep using the eyes (`eyeOffset`). Monsters slash along their facing, pitched at the middle of their target (`AA_Attack`).

When a slash hits no entity, it can hit a voxel instead (see [Voxel damage](#voxel-damage)).

**Projectile** (`AD_Projectile`) launches something that flies; `Execute` only launches it and the hits come later:
- **Flight:** leaves `launchOffset` blocks ahead of the eyes at `speed` blocks/s (or as fast as `throwRange` needs, see [Throwing items](#throwing-items)) and falls with `gravity` (blocks/s², 0 = straight) for at most `maxDistance` blocks.
- **Aim:** players throw along their look direction. With `aimArc`, a monster lobs it on the lower ballistic arc that lands on the middle of its target, or at 45° when the target is out of reach. `GetRange` (used by `AA_Attack`) is the flat-ground reach, speed² / gravity, capped at `maxDistance`.
- **Hitting:** `ProjectileSystem` (Server, owned by `EntityHandler_Server`) steps every projectile once per tick, after the entities ticked and before `CombatSystem.Resolve`:
  1. gravity, then a segment from the old position to the new one;
  2. a voxel walk along the segment finds the first solid voxel (`CombatSight` blockers);
  3. hitboxes (grown by `radius`) the segment passes before that voxel are hit through `CombatSystem.Hit`, nearest first, up to `maxTargets` (0 = every one). The thrower is never hit.
  4. It stops on the voxel (which it damages if it hit no entity), when out of targets, after `maxDistance`, in an unloaded chunk or below the world.
- **Stats at launch:** each effect's amount is taken when it's launched (`AttackEffect.Snapshot`, kept per projectile), and the thrower's faction is kept too, so a rock still lands as thrown after its goblin died.
- **Look (clients only):** exactly one of `thrownItem` (the picture of the item a player threw, like `texture`), `item` (drawn like a dropped item), `texture` (a picture of Resources, like `Projectiles/Stone`, on the same quad but always facing the camera) or `prefab` (a Resources path); `spinDegrees` spins it (pictures turn in place). Clients get `PROJSPAWN` and fly it themselves with the same gravity (`ProjectileVisuals`), stop it on their own solid voxels, and hide it at `PROJEND`.
- Projectiles are plain structs: never entities, never saved.

### Throwing items

Any item with a `throwAttack` in its JSON can be thrown from the action hotbar, with the action `BASE_ThrowItem` (`EA_ThrowItemBehaviour`). See `SOPs/add_new_item.md`.
- **Keys:** Left Click (Attack) throws. Holding Right Click (Use) raises the arm and shows where it lands. Aiming isn't needed to throw.
- **Client (`PlayerThrow`, `cl.playerThrow`):** a click plays the throw, and the item leaves the hand `releaseSeconds` later. Only then the item is used up and the Server is told, with the aim of that moment. Changing the slot, the hotbar or the item, dying or being stunned before it cancels the throw and nothing is lost. A click while a weapon is still being put away waits for it.
- **Path:** the client uses up the item and sends `THROWITEM`. `Server.ThrowItem` checks that the item is in that slot, has a `throwAttack` and that its cooldown is over (with the same tolerance as `PLAYERATTACK`), takes one, and runs the attack. Otherwise it answers `THROWDENIED` and the client gets the item back. The item is always lost: nothing drops where it lands.
- **Range:** `throwRange` is used instead of `speed`. `AD_Projectile.GetLaunchSpeed` finds the speed that lands that many blocks away on flat ground, with the steps of `ProjectileSystem` and from the height of the thrower's eyes, so every race reaches the same distance. Aiming up uses the speed that lands on the range with that arc, never more than the one of a level throw, so it goes higher but not farther. From a high place it lands farther, because it falls for longer. `rangeAttribute`, `rangeStep` and `rangePerStep` add to the range.
- **Aim line:** `ThrowAimLine` (client) flies the same path with the same speed and steps, until the first solid voxel, where it draws a white cube. It only shows once `Throw Aim` has played to its end (`PlayerActionController.IsThrowAimReady`), so it's hidden while the arm goes up and during the throw. It doesn't stop on creatures. It's a dashed, bluish white band that starts at the item in the hand and is hidden by what is in front of it. Its dashes are measured in degrees of the player's view (`DASH_ANGLE`, `GAP_ANGLE`), so they look equally long near and far. Its color is in `Resources/Materials/ThrowAim.mat`.
- **Weapon:** `"wearsWeapon": false` in the attack keeps the held weapon from losing durability.
- **Animation:** the states `Throw Aim` (`Action - StartingThrow`, held on its last frame), `Throw` (`Action - Throw`) and `Throw End` (`Action - EndingThrow`, which is `StartingThrow` backwards) of `BASE_Character` and `BASE_Character_FP`, which no battle style overrides. `PlayerActionController.SetThrowAiming`, `PlayThrow` and `StopThrow` play them on the Base layer, so the legs walk and jump in `Bottom`. The player can't run meanwhile, as with attacks. `Throw End` lowers the arm when the player stops aiming without throwing, or a throw is cut, and starts at the height the arm had (`AnimationHandler.GetStartTime`). Drawing a weapon doesn't wait for it. They need the weapon put away. `releaseSeconds` must follow the clip: if `Action - Throw` changes, update it in every throw attack.
- **Item in the hand:** `HeldThrowItem` draws the picture of the item in the right hand during `Throw Aim`, during `Throw` until `releaseSeconds`, and during `Throw End`. There is no message for it: other clients know the Animator states (`SENDANIMATIONLAYER`) and the item connected to the selected action (`SENDITEMINHAND`). The local player has it in the first-person hand, drawn by the `FirstPersonOverlay`.

### Voxel damage

Attacks damage voxels only when they hit **no entity** (`voxelDamage` FALLBACK, the default). A swing at a goblin standing in front of a wall only hurts the goblin.
- **Which voxel:**
  - **Players:** the client sends the voxel under its crosshair in `PLAYERATTACK`. The Server only uses it if it's loaded, isn't air or liquid, and either the ray from the camera along the aim reaches it first (`CombatSight.FindVoxel`), or some visible part of it is within the delivery's reach (+0.1): `CombatSight.CanReachVoxel` tests the centre and 4 inset points of every face that faces the camera, so a block at the back of a hole counts even when the ray to its nearest corner grazes the hole's side.
  - **Monster melee:** a voxel walk from the eyes along the aim, within reach, finds the first voxel (`CombatSight.FindVoxel`). Blocks use their `VoxelShape` boxes; objects count as their whole cell, because the Server has no object meshes.
  - **Projectiles:** the voxel they stopped on.
- **Packets:** only `Damage` effects reach voxels (`BuildVoxel`). They become VOXEL packets, resolved after every entity packet of the tick, so the order stays deterministic.
- **Amount** (`DamageResolver.ResolveVoxel`, a placeholder like `Mitigate`):
  - × `voxelNonBreakMultiplier` (`COMBAT.json`, 0.1) unless the element is VOXEL_BREAK, which isn't reduced;
  - × `voxelMissingLevelMultiplier` (`COMBAT.json`, 0.1) when a player doesn't have the skill level the voxel needs (`Server.IsMissingNode`), also with VOXEL_BREAK;
  - × 100 / (100 + defense): physical for SLASH, PIERCE and BLUNT, magical for MAGIC, none for TRUE;
  - × (1 − resistance / 100) for the element (VOXEL_BREAK has its own resistance);
  - rounded up, at least 1. Air, liquids and indestructible voxels take nothing.
- **Voxel defenses:** optional fields in each block and object JSON (`physicalDefense`, `magicalDefense`, `fireResistance`, `coldResistance`, `lightningResistance`, `poisonResistance`, `curseResistance`, `voxelBreakResistance`), all 0 by default. `VoxelLoader` copies them into a flat `VoxelDefense` array by voxel code.
- **Applying:** `VoxelDamageApplier` does what mining used to: HP in the chunk's metadata, crack decals, `BLOCKDAMAGE` to clients, `Server.ApplyBreak` (drops, block updates) and saving the chunk.
- **Skill levels:** `VoxelDamageApplier` passes the attacker to `Server.ApplyBreak`. If the voxel is in a node of a skill tree (`Resources/Skills/MINING.json`, read by `SkillTreeLoader`), it only drops its items when the player has the level of that node, and breaking it gives the node's EXP. It always breaks, but players without the level deal less damage to it and are warned on every hit (`Server.WarnExtract`). Whatever isn't a player counts as level 1. Voxels in no node always drop and give no EXP. See [Skills.md](Skills.md).
- **World rule:** with `mobVoxelDamage=false` in the world's `rules.cfg` (see [World_Save.md](World_Save.md#world-rules)), voxel hits whose attacker isn't a player are dropped.

### Serial Mining

With its Prodigy and its key held, a player who breaks a voxel also breaks the ones connected to it. The key comes in the flags of `PLAYERATTACK` and goes with the hit (`AttackAim`, `VoxelHit`, `DamagePacket.FLAG_SERIAL_MINING`). `CombatSystem.MineSerially` runs [SerialMining.cs](../Assets/Scripts/Combat/SerialMining.cs) after the wear of the hit, and adds the wear of the extra voxels to it. See [Skills.md](Skills.md#serial-mining).

### Weapon durability

Attacks wear out the weapon in the player's main hand. Every weapon has 30000 `maxDurability` for now, in its item JSON.
- **How much:** the raw amount of the `Damage` packet (weapon + Strength bonus), before defenses, resistances, `voxelNonBreakMultiplier` and `voxelMissingLevelMultiplier`. Rounded, at least 1. Every target counts, so a swing that hits 3 monsters takes 3 times the damage. Hitting nothing, or a voxel that takes no damage, takes nothing.
- **Where:** `CombatSystem.Resolve` adds it up per player (`AddWeaponWear`) and takes it once at its end: `Server.WearWeapon`, then `PlayerServerInventory.AddWear`. It's saved with the character sheets (`FlushWear`), not on every hit.
- **Stored as wear:** items, saves and messages keep what was *taken* (`BaseWeapon.wear`), so 0 is a new weapon and changing `maxDurability` needs no change in saves. Ask `GetDurability`, `IsLow` (below 20%) and `IsBroken`.
- **Broken:** the weapon stays equipped, but `WeaponDamage` terms give 0, and its VOXEL_BREAK becomes NONE against voxels, so only the Strength bonus is left. Nothing repairs weapons yet: a repair only has to lower the wear.
- **No durability:** items without `hasDurability`, like the Torch.
- **On the client:** `WEAPONWEAR` tells the owner (see [Networking.md](Networking.md)), who sees it in the slots and the tooltip (see [Journal_UI.md](Journal_UI.md)). When the weapon breaks, `WEAPONBREAK` tells everyone close, who hears it (see [Combat_Sounds.md](Combat_Sounds.md#breaking-weapons)).
- **Projectiles of players** wear the weapon held when they hit, not the one that launched them. Attacks that don't use the weapon, like thrown items, have `"wearsWeapon": false` and wear nothing.

**Mining is attacking.** There is no separate block break any more: a drawn tool mines with its swing, at the swing's reach and speed. While sheathed nothing swings, so nothing mines. The pickaxe deals VOXEL_BREAK and mines at full damage; every other swing deals 10% to voxels. The old Break All debug option is gone.

### Effects and terms

| Effect | Fields | Packet |
|---|---|---|
| `Damage` | `attackType`, `element`, `poise`, `terms` | DAMAGE: the sum of the terms, later mitigated |
| `Heal` | `terms` | HEAL: the sum of the terms, never mitigated |
| `Knockback` | `force`, `up` (blocks/s) | KNOCKBACK: a velocity along the push direction, plus up |

| Term | Fields | Value |
|---|---|---|
| `Attribute` | `attribute` (AttributeName), `multiplier`, `flat` | attacker's attribute × multiplier + flat |
| `Fixed` | `amount` | amount |
| `WeaponDamage` | `multiplier` | damage of the player's main-hand weapon × multiplier (0 for monsters) |

Every monster's basic melee attack is `Attribute STRENGTH × 2`. New formula pieces only need a new `DT_*` class plus `Add<T>` in `AITypeRegistry.DAMAGE_TERMS`.

### Per-monster overrides

A MOB can change the damage type and element of an attack it uses, without touching the attack file. That way one attack (like `BASE_DamageOnTouch`) serves monsters that hit differently. The entity's optional `attackOverrides` holds one entry per attack:
```
"attackOverrides": [
    {
        "attack": "BASE_DamageOnTouch",            // Attack the entity uses
        "attackType": "MAGIC",                     // Replaces the attackType of its Damage effects. Left out: the attack's own
        "element": "POISON"                        // Replaces their element. Left out: the attack's own
    }
]
```
- **How it works:** at load, `AttackOverride.PostDeserialize` makes a variant of the attack for that entity (`AttackDefinition.CreateVariant`). The variant is a copy whose `AE_Damage` effects (all of them) take the given values. The delivery, terms and other effects are shared. The entity's `Attack` actions and `TargetInRange` triggers get it from `EntityDefinition.GetAttack` in their `PostDeserialize`.
- **What stays the same:** the variant keeps the attack's code and name, so cooldowns, `attackReady`, `MOBANIM`, projectile visuals and hit-area displays see one attack. A projectile carries its variant, so it lands with the override even after its thrower died.
- **Checks:** MOBs only. The attack must have a Damage effect, an entry needs `attackType`, `element` or both, and an attack can't be overridden twice. An override that no `Attack` action or `attackReady` uses is a warning.
- **Cost:** none per hit. The variant is made once per entry when entities load.

### Types and elements

- `AttackType`:
  - SLASH, PIERCE and BLUNT use physical defense;
  - MAGIC uses magical defense;
  - TRUE ignores defense.
- `Element`: NONE, FIRE, COLD, LIGHTNING, POISON, CURSE or VOXEL_BREAK.
  - FIRE to CURSE each use their own resistance on the `CreatureSheet`.
  - NONE is never resisted.
  - VOXEL_BREAK is the element of tools that break voxels (the pickaxe). Creatures have no resistance to it, so they take it like NONE. Against voxels it isn't reduced by `voxelNonBreakMultiplier`, and `voxelBreakResistance` in a voxel's JSON can resist it (see [Voxel damage](#voxel-damage)).

## Damage pipeline

`DamageResolver` has one method per stage, so each part of the formula can be replaced on its own:

1. **Offense** (when the packet is built): sums the terms over the attacker's sheet as it is at that moment.
2. **Dealing modifiers** (`ApplyDealingModifiers`): an empty hook for the attacker's special effects (buffs, critical hits). It can set `FLAG_CRITICAL` and `FLAG_IGNORE_DEFENSE`.
3. **Mitigation** (`Mitigate`): a **placeholder** formula: `raw × 100/(100 + defense) × (1 − resistance/100) × damageReductionMultiplier`.
   - Resistance is clamped to ±100.
   - TRUE and `FLAG_IGNORE_DEFENSE` skip defense.
4. **Receiving modifiers** (`ApplyReceivingModifiers`): an empty hook for the target's special effects (shields, vulnerabilities).
   The result is rounded, with at least 1 for any hit that isn't fully resisted.
5. **Apply** (`CombatSystem.ApplyDamage`): lowers health by that amount, down to the target's floor:
   - `isImmortal`: 1;
   - otherwise: 0.

Packets made during a tick are only queued. `CombatSystem.Resolve` runs once, after every awake entity ticked, so the result never depends on which entity ticked first. Packets queued while resolving wait for the next tick.

## Who can be hit

`TargetResolver` answers three questions for every candidate of a delivery. Perception (`EF_Relation`) uses the same relation.

**1. Can it be hit at all?** (`IsHittable`, about the target only)
- **No `CreatureSheet`** (drops, future projectiles): never.
- **Dead:** never.
- **`invulnerable`:** never. It's an optional field on the definition, plus a runtime flag on the entity (the `God` and `Invulnerable` commands; later spawn protection, safe zones, cutscenes). It only stops harm: a HEAL packet just needs its target alive (`IsAlive`), so the `Heal` command works on it. Attacks still can't pick it as a target, not even healing ones.
- **`stats.isImmortal`:** takes damage, knockback and poise, but health stops at 1 (essential NPCs).

**2. What is the attacker's relation to it?** (`GetRelation`) The first layer that answers wins:

| Layer | Status | Example |
|---|---|---|
| Self | done | SELF |
| Personal relations | slot | hitting a NEUTRAL villager makes it HOSTILE to you only |
| Player groups | slot | party members are ALLY, duels are HOSTILE |
| Reputation | slot | low standing with a city makes its guards HOSTILE |
| Faction table | done | `FACTIONS.json` |
| World rules | slot | a PvP setting clamps player-against-player relations |

The slots are empty methods called in order, so filling one changes neither attacks nor brains.

**3. Does the attack hit that relation?** The attack's `relations` list decides. SELF is only hit with `hitSelf`.

### Factions

`Resources/Combat/FACTIONS.json` lists the factions and the relations between them. An entity's faction is the `faction` of its definition; with no faction, it's NEUTRAL to everything.
- **Direction:** relations are directional ("from" attacker or watcher, "to" target), and `mutual` adds the reverse.
- **Defaults:** unlisted pairs are NEUTRAL, and a faction is ALLY to itself.
- **No PvP yet:** players are all PLAYERS, so they're ALLY to each other.

NEUTRAL means "can be hit by attacks that list NEUTRAL, but isn't chased". Brains chase only what passes their `Relation` filter (HOSTILE by default).

## Poise and stagger

- **Losing poise:** a Damage effect's `poise` is taken from the target's poise bar.
- **Regenerating:** poise comes back at `poiseRegenPerSecond`, starting `poiseRegenDelaySeconds` after the last poise hit.
- **Breaking:** at 0, poise refills at once and a monster is **staggered** for `staggerSeconds`:
  - `AIBrain.Stagger` stops its durative action and fires STAGGER (`TR_Staggered`);
  - a state entered while staggered starts its action only when the stagger ends.
- **Players:** their poise goes down and regenerates, but there's no stagger reaction yet.

## Hurt and knockback

- **HURT event:** after resolving, each damaged monster gets one HURT event, with the attacker as `other` and the health taken as `meta`. `TR_Hurt` fires on it, so `SetTarget` targets the attacker.
- **Hurt face:** clients see `MOBHEALTH` go down and show `model.hurtExpression` for `hurtSeconds`.
- **Monster knockback:** it's an impulse on `WalkerBody` (`BodyState.knockback`, slowed by `knockbackDrag`).
  - While knocked back, the 2-block ledge guard is off, so monsters can be pushed off ledges.
  - A monster pushed more than 1.5 blocks off its path re-plans.
- **Player knockback:** players get `PLAYERKNOCKBACK`, and their client calls `PlayerMovement.AddKnockback`.

## Monster death

At 0 health (with a floor of 0), `CombatSystem` calls `AbstractAI.Die`. Death is part of the engine, not of the brain: every killable MOB dies the same way, and entities that can't die with an animation (anything that isn't a MOB or a player) despawn at once. Players die their own way (see [Player death](#player-death)).

1. **Dying** (`MobAI.Die` → `AbstractAI.StartDeath`): the brain's running action stops (`AIBrain.OnDeath`), its target, stagger and events are dropped, and `brainState.dead` is set. From then on:
   - it doesn't think: no brain, perceptions or actions, only `AbstractAI.TickDeath`;
   - it can't be hit or targeted (monsters chasing it lose it: `BrainState.GetValidTarget`), it doesn't push or get pushed by other MOBs, and it's never saved;
   - clients get `MobAI.FLAG_DEAD` in its flags.
2. **FALL** (`fallSeconds`): clients play the model's `deathAnimation` with its `deathExpression`. The body still steps, so the killing blow's knockback pushes it and a MOB killed in the air lands.
3. **LIE** (`corpseSeconds`): clients hold the model's `fallenAnimation`. It sleeps once its body rests; `AbstractAI.DEATH_TIMER` wakes it when the phase ends.
4. **SINK** (`sinkSeconds`): no body step. Its feet slide down `sinkDepth` blocks through the ground (sent as normal movement, so clients interpolate it), then it despawns.

**Settings:** the defaults are in `COMBAT.json` (`deathFallSeconds` 2, `corpseSeconds` 30, `sinkSeconds` 1.5, `sinkExtraDepth` 0.2: the sink depth is the hitbox height plus this). Each MOB's optional `death` block (`DeathSettings`) overrides any of `fallSeconds`, `corpseSeconds`, `sinkSeconds` and `sinkDepth`. The goblin only sets `fallSeconds` 2 (Goblin Death is 48 frames at 24 fps).

**No clips:** a model without `deathAnimation` or `fallenAnimation` (or whose controller lacks them) keeps its last pose: its animator is frozen, and it still lies and sinks. Loading warns.

**Clients** (`MobVisual`): from the dead flag on, stances, brain states, `MOBANIM`, blinking and hurt faces are ignored, and `EnemyHealthBars` hides its bar. A MOB that arrives already dead (a client joining, or coming into range) shows `fallenAnimation` directly.

**Later:** loot drops in `CombatSystem.Kill`, just before `Die`.

## Player death

A player's health floor is 0 (1 while immortal; `God` makes the player unhittable instead). At 0 health `CombatSystem.Finish` kills it like a MOB, through `PlayerAI.Die`.

**Server** (`PlayerAI`):
1. **Dying** (`Die`):
   - what's in hand runs its unhold event, then every item of the inventory and hotbars becomes a drop where the player died, with a small random launch (`PlayerServerInventory.TakeAllItems`; weapons keep their durability, refine and enchantment). Only the `HOTBAR` and `PLAYER` inventories drop: the `EQUIPMENT` inventory and actions stay, and a weapon held through an attack action of the equipment stays in hand;
   - the emptied inventory goes to the client (`SENDINVENTORY`), and other players see empty hands (`SENDITEMINHAND`);
   - `AbstractAI.BeginDeath` (LIE until now + `playerRespawnSeconds`): it can't be hit or targeted, and monsters chasing it lose it;
   - its client gets `PLAYERDEATH` (the respawn seconds).
2. **While dead:** positions from its client are still taken (the body may still be falling), but `PLACEBLOCK`, `PLAYERATTACK`, `THROWITEM`, `INTERACT`, `DROPITEM`, `SENDINVENTORY`, `SENDHOTBARPOSITION`, `EQUIPITEM` and `CONTAINEROP` are ignored (`Server.IsBlockedWhileDead`). It sleeps; `DEATH_TIMER` wakes it when the time is up.
3. **Respawning** (`Respawn`), when the time is up or the client sends `RESPAWNREQUEST` (Quick Respawn):
   - every bar of the sheet is filled, and `dead` is cleared (`AbstractAI.EndDeath`);
   - it moves to `SpawnFinder.GetNewPlayerSpawn()` (the world spawn new players start on), written to its `PlayerData` and moved out of voxels (`Server.ResolveSpawn`);
   - its client gets `PLAYERRESPAWN` (position, yaw) and the new bars. If the emptied hands change the battle style (a carried torch), `SENDBATTLESTYLE` follows;
   - until a position from its client arrives within 4 blocks of the spawn, its positions are ignored (`PlayerAI.AcceptsClientPosition`), so ones sent from the death spot before the client teleported can't undo it.
4. **Leaving while dead:** on disconnect, and when the Server closes (`ChunkLoader_Server.OnApplicationQuit` → `EntityHandler_Server.RespawnDeadPlayers`), a dead player respawns without telling its client, so it's saved alive at the spawn. Its items stay where it died.

**Client** (`PlayerDeathHandler`, added by `ChunkLoader`):
- **On `PLAYERDEATH`:**
  - open UIs close, the HUD shows even if it was hidden (the death screen is in its Canvas), every `PlayerInput` is deactivated and the cursor is freed. Esc still opens the [game menu](Game_Menu.md), to quit. The Admin Console still works; closing it gives the inputs back, so they're taken again every frame while dead;
  - `PlayerActionController.EnterDeath` adds the SYSTEM restriction and drops queued actions and the combo. Until `ExitDeath` only `Death` and `Fallen` can play. `Death` plays, then `Fallen` once its clip ends; both reach other players through the usual animation relay, and late joiners see the cached `Fallen`. Gravity still moves the body;
  - the head and spine stop following the camera (`AnimationHandler.UpdateRigState`, for every player's body): while `Death` or `Fallen` plays, the rigs of `rigs.json` without the `dead` state are taken out of the Animator (the `RigBuilder` is disabled when none is left) and their bones ease to the clips in 0.25 s, so the body lies exactly as the clips say. They're built again at the respawn. Setting the constraints' weights to 0 isn't enough: the Animator can write the old value back;
  - **death camera:** `MouseLook` stops, the camera stops drawing the first-person layer (12) and draws the local third-person body (9). Over 2 s it eases to 3.5 blocks behind and 2.5 above the body, looking at it. A sphere cast against the terrain only (the chunks' main colliders, layer 8) keeps it out of walls: it moves in at once when blocked and back out at 2 blocks/s, and never closer than 0.6 blocks;
  - the `DeathScreen` shows: "You died", "Respawning in N" and a **Quick Respawn** button, which sends `RESPAWNREQUEST` once.
- **On `PLAYERRESPAWN`:** the camera goes back in the head, and the player is frozen (`PlayerMovement.Freeze`: no input, gravity nor momentum) and moved to the spawn (+0.8 like a join). The floating origin moves there at once (`ChunkLoader.RebaseOrigin`), and the chunk window follows by itself, as when walking. Once the spawn chunk has its colliders (`ChunkLoader.HasColliders`), it's unfrozen, `Idle` plays, the screen goes away, and the inputs and locked cursor come back (after the Admin Console closes, if it's open).

**Settings:** `playerRespawnSeconds` in `COMBAT.json` (30, more than 0). **Testing:** the `Die` console command kills your own player.

## Attacking

**Monsters.** `AA_Attack` (durative) runs in three phases:
1. **Waiting:** faces the target and waits for the attack's cooldown, with the target within reach. It fails if the target leaves reach + 0.5.
2. **Windup:** sends `MOBANIM` (clients play `animation` once, then go back to the stance), then resolves the delivery after `windupSeconds`.
3. **Recovery:** waits `recoverySeconds`, then finishes with SUCCESS.

The goblin goes Chase → (`TargetInRange 1.6`) → Attack → (ActionFinished) → Chase. Between 5 and 14 blocks, once its rock throw is off cooldown (`TargetInRange` with `minDistance` and `attackReady`), it goes Chase → Throw → Chase instead.

**Players.** `AN_AttackHitBehaviour` is an event on the Attack states of a third-person battle style (copies in `-FP` styles are ignored, so it's never sent twice). On the local player it sends `PLAYERATTACK`: attack code, combo hit, aim pitch and yaw, timestamp, and the voxel under the crosshair (if any). `Server.PlayerAttack` then:
1. checks that the attack belongs to the player's current battle style (`BattleStyleData.HasAttack`);
2. checks its cooldown, allowing 75% of it for network jitter;
3. resolves the delivery from the player's camera at its Server position along the sent aim. The crosshair voxel is only used when the swing hit no entity, after the Server's own reach and sight checks.

**The Normal Attack tooltip (client).** Hovering the Equipment Attack action in the inventory's action hotbar shows its damage. `EA_EquipmentBehaviour.OnTooltip` resolves the battle style from the client's own equipment (`BattleStyleDeterminator.ResolveLocal`, the same rules as the Server's), takes the attack of the style's first swing (`BattleStyleData.GetFirstAttackCode`) and sums its Damage effects with `AttackDefinition.EstimateDamage`. That is the same formula as stage 1 (`DamageResolver.EstimateOffense`), evaluated over the player's `CharacterSheet` and main-hand weapon through `DamageTerm.Estimate`, so it shows weapon damage plus the Strength bonus, before the target's defenses.

## Health bars

**Where the values come from.** The Server owns every bar. `CombatSystem` marks each entity whose health or poise changed (hits, heals, poise regen) and calls its `SendBars` at the end of `Resolve`, even when the entity is asleep:
- **Monsters:** `MobAI.SendBars` sends `MOBHEALTH` (health and poise) to the clients that see its chunk. `MOBSPAWN` carries the same values.
- **Players:** `PlayerAI.SendBars` sends `PLAYERBARS` to its own client, which updates its `CharacterSheet` and the HUD. At join the HUD starts from the sheet in `SENDCHARSHEET`.
- **Throttle:** a health change is sent at once. A poise-only change (regen changes it every tick) is sent at most every `MobAI.BAR_POISE_TICKS` (4) ticks, and the latest value always goes out.
- **Targets:** `MobAI.OnTickEnd` sends `MOBTARGET` (the AccountID of the player it targets, 0 for none) when its target changes, and `MOBSPAWN` carries it too.
- **Sheets from clients:** a connected player can't send its sheet any more (`SENDCHARSHEET` is refused outside character creation), so a client can't heal itself.

**The HUD (`PlayerBarsHUD`).** Built in code in the bottom left corner of the screen, in the Canvas that holds the hotbars, so it hides with the rest of the HUD. It has its own nested Canvas.
- **Health:** "current / max" on the bar. Lost health stays light (the damage trail) for `damageTrailDelaySeconds`, then drains over `damageTrailSeconds`. Heals fill at once. Under `lowHealthFraction` the fill pulses.
- **Poise:** a thin bar under health. Once full for `poiseHideSeconds`, it fades out; it comes back when poise drops.
- **Cost:** the component disables itself while nothing animates.
- Sizes and colors are constants at the top of `PlayerBarsHUD.cs`, to be replaced by painted art later.

**Bars above monsters (`EnemyHealthBars`).**
- **When:** while the monster targets you, or for `enemyBarHurtSeconds` after it was hurt, within `enemyBarDistance` blocks of the camera. Bars fade over `enemyBarFadeSeconds`. A monster whose health reached 0 never shows it: a monster killed in one blow shows no bar, and a visible bar fades out at the killing blow, before the death flag arrives (`MobVisual.IsDying`).
- **What:** border, health (with the same damage trail as the HUD) and a thin poise bar, facing the camera at `model.healthBarHeight` (left out: hitbox height + 0.35). Past 12 blocks they grow with distance so they stay readable.
- **Which monsters are looked at:** only those in the client `EntityHandler`'s bar list. A monster joins it when it's hurt or targets you, and leaves once its bar has faded out.
- **Drawing:** every bar goes into one dynamic mesh drawn with a single `Graphics.RenderMesh`; nothing is drawn without bars. HDRP Unlit has no vertex colors, so each quad's UV picks its color and opacity from an 8×8 point-filtered palette texture made at load.
- **Material:** `Resources/Materials/EnemyHealthBar` is HDRP Unlit, transparent, in the After post-process queue (biome color grading, bloom and vignette don't touch it) with depth testing on (`_ZTestTransparent` LessEqual), so terrain hides the bars. Depth testing in that queue works because the game camera uses SMAA, not TAA.

| `COMBAT.json` field | Default | Effect |
|---|---|---|
| `enemyBarDistance` | 32 | Blocks from the camera within which monsters show their bar |
| `enemyBarHurtSeconds` | 6 | How long a monster's bar stays after its last hit |
| `enemyBarFadeSeconds` | 0.3 | Fade in and out of a monster's bar |
| `damageTrailDelaySeconds` | 0.4 | How long lost health stays light before draining |
| `damageTrailSeconds` | 0.5 | How long the light part takes to drain |
| `lowHealthFraction` | 0.25 | The HUD's health bar pulses below this fraction |
| `poiseHideSeconds` | 1.5 | The HUD's poise bar fades out after being full this long |

## Console

These commands run on the Server and need admin rights:

| Command | Effect |
|---|---|
| `Damage <amount> [type] [element]` | Damages the nearest living MOB within 16 blocks through the full pipeline (TRUE / NONE by default) |
| `Kill` | Kills the nearest MOB: it falls, lies and sinks like any killed MOB |
| `Health` | Your health and poise as the Server has them |
| `Heal [amount]` | Heals you (fully by default), also while `God` is on |
| `God` | Toggles your `invulnerable` flag |
| `Invulnerable` | Toggles the nearest MOB's `invulnerable` flag |
| `SeeHitArea <true\|false>` | Shows the volume of every attack executed within 128 blocks of you, for 1.5 s: red when it hit something, yellow when it didn't, with the hitbox points it hit as white cubes |
| `SeeTrailPoints <true\|false>` | Shows the blade points slash trails follow and freezes finished trails. See [Slash_Trails.md](Slash_Trails.md) |
| `SeeHitboxes <client\|both\|off>` | Shows the hitbox of every MOB, other player and dropped item as a wireframe box. See [Admin_Console.md](Admin_Console.md#seehitboxes) |

`SeeHitArea` is drawn by the client from the attack's own delivery (`AttackDelivery.BuildHitAreaMesh`), at the origin and aim the Server sent in `HITAREA`, so it's exactly the volume the Server tested. For Melee that's the thin slice of the slash, tilted with the aim, plus the voxel it hit when it hit no entity. For Projectile it's the predicted path to `maxDistance` (a thin ribbon), drawn at launch. `HitAreaDisplay` draws it with `Resources/Materials/DebugHitArea` (transparent unlit), which draws over terrain. New deliveries override `BuildHitAreaMesh` to be shown. Nothing is collected or sent while no admin has it on.

## Network

| Message | Direction | Layout |
|---|---|---|
| `PLAYERATTACK` | C→S | Attack 2, ComboHit 1, Pitch 2, Yaw 2, Timestamp 4, HasVoxel 1, ChunkPos 9, Local 2 (crosshair voxel) |
| `PROJSPAWN` | S→C | ID 4, Attack 2, Position 12, Velocity 12, Timestamp 4, ThrownItem 2 (to clients with the launch chunk) |
| `THROWITEM` | C→S | Pitch 2, Yaw 2, ItemID 2, InventoryCode 1, Slot 1, ActionSlot 1, ActionID 2 |
| `THROWDENIED` | S→owner | ItemID 2, InventoryCode 1, Slot 1, ActionSlot 1, ActionID 2 (the item is given back) |
| `PROJEND` | S→C | ID 4, Position 12, Hit 1 |
| `WEAPONWEAR` | S→owner | Counter 4, ItemID 2, WearBefore 4, WearAfter 4 (the weapon lost durability) |
| `WEAPONBREAK` | S→C | AccountID 8 (the player's weapon broke, for its sound: [Combat_Sounds.md](Combat_Sounds.md)) |
| `BLOCKDAMAGE` | S→C | ChunkPos 9, Local 2, HP 2, ShouldRedraw 1 (a voxel's new HP) |
| `ATTACKHIT` | S→C | Attack 2, IsVoxel 1, Pos 12 (an attack did damage there, for its hit sound: [Combat_Sounds.md](Combat_Sounds.md)) |
| `PLAYERHURT` | S→C | AccountID 8, Died 1 (a player lost health or died, for its hurt or death sound: [Combat_Sounds.md](Combat_Sounds.md)) |
| `MOBANIM` | S→C | ID 4, StateHash 4, Timestamp 4 |
| `PLAYERKNOCKBACK` | S→owner | Velocity 12 |
| `HITAREA` | S→admin | Attack 2, Origin 12, Yaw 2, Pitch 2, Count 1, Count × Point 12 (debug, `SeeHitArea`) |
| `MOBHEALTH` | S→C | ID 4, Health 2, MaxHealth 2, Poise 2, MaxPoise 2 |
| `MOBTARGET` | S→C | ID 4, Target 8 (AccountID, 0 for none) |
| `PLAYERBARS` | S→owner | Health 2, MaxHealth 2, Poise 2, MaxPoise 2 |

See [Networking.md](Networking.md).

## Performance

- **Per tick:** idle and wandering entities cost nothing new. A chasing goblin adds one distance check per Sight scan.
- **One melee hit:** a box and angle test for each candidate in at most a few chunks, plus one sight ray per candidate (a few µs in total).
- **Resolving:** about 1 µs per packet, once per tick.
- **One projectile:** per tick, gravity, a voxel walk of at most a cell or two, and a slab test per entity in 1–4 chunks (about 1–3 µs; 100 projectiles ≈ 0.2 ms). Clients move one pooled object per frame.
- **Voxel hits:** one short voxel walk when a swing hit nobody, then one array lookup per defense and the same HP code mining always had.
- **Network:** about 28 B per player swing (24 B message) and 17 B per monster attack; 39 B + 22 B per projectile (spawn and end), with no per-tick updates. Bars: 13 B per monster hit, at most 10 × 13 B per second while a monster's poise refills, 14 B per target change, 9 B per change of a player's bars.
- **Weapon durability:** one addition per hit, one slot lookup per player that hit something in the tick, and a 15 B message to it. No disk write per hit.
- **Bars on the client:** one count check per frame without bars; with bars, 24 vertices each rebuilt per frame and one draw call for all. The HUD costs nothing while idle.

## Adding things

- **A new attack:** [add_new_attack.md](../SOPs/add_new_attack.md).
- **A new delivery, effect or term:**
  1. Subclass `AttackDelivery`, `AttackEffect` or `DamageTerm`. A `DamageTerm` must also give `Estimate`, the same amount for the local player's client (their sheet and main-hand weapon), which action tooltips show. An `AttackEffect` that deals damage overrides `EstimateDamage`.
  2. `Add<T>` it to the matching table of `AITypeRegistry`.
  3. Give it `[AIDoc]` on the class and its JSON fields, so the AI Editor shows it.
  4. Copy any new loader checks into `DevScripts/AIEditor/web/validate.js`.
