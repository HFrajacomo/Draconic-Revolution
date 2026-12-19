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
4. **Resolving:** the `CombatSystem` resolves every packet of the tick through the `DamageResolver`. It then sends HURT and STAGGER to the targets' brains, and kills monsters that reached 0 health.

Current scope is phase C1:
- **Done:** the damage pipeline, factions, melee for players and the goblin, and monster death.
- **Not yet:**
  - player death (health stops at `playerMinimumHealth`);
  - the HUD and enemy health bars (C2);
  - projectiles, Area and Direct deliveries, and voxel damage (C3).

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

Every player swing lands at `normalizedTime` 0.4 of its clip. Tune each one with `SeeHitArea`.

```
{
    "name": "BASE_GoblinSlash",
    "targets": ["PLAYER", "MOB"],       // EntityTypes it may hit
    "relations": ["HOSTILE"],           // Relations it hits (HOSTILE if left out)
    "hitSelf": false,                   // It may hit the attacker itself
    "cooldownSeconds": 1.2,             // Per attacker
    "delivery": {"type": "Melee", ...},
    "effects": [{"type": "Damage", ...}, {"type": "Knockback", ...}]
}
```

**Timing lives with the animation, not the attack.** Windup and the hit frame depend on the rig, so one attack file works for every rig:
- **Monsters:** the brain's `Attack` action has `windupSeconds` and `recoverySeconds`.
- **Players:** the swing's `AN_AttackHitBehaviour` event has `normalizedTime`.

### Deliveries

**Melee** (`AD_Melee`) is a thin slash from the attacker's eyes, along its aim (yaw and pitch):
- **Shape:** a thin slice of a sphere around the eyes:
  - within `reach` of the eyes;
  - inside `angle` (degrees) around the aim;
  - at most `height` from the plane of the slash. That plane goes through the aim and is level with the attacker's sides, so looking up or down tilts it.
- **Hitting:** a target is hit when its hitbox enters that slice. The point tested is the closest point of its hitbox to the eyes that lies inside the slab, found by projecting alternately onto the hitbox and the slab.
- **`requireSight`:** a voxel ray (`CombatSight`) from the eyes must reach that point, or the target's center.
- **Choosing targets:** candidates are sorted by distance, and only the first `maxTargets` are kept (0 means no limit).
- **Push:** the push direction is horizontal, from the attacker to the target.

Players slash along their look direction (pitch and yaw, as sent in `PLAYERATTACK`), from their eyes at their Server position. Monsters slash along their facing, pitched at the middle of their target (`AA_Attack`).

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

### Types and elements

- `AttackType`:
  - SLASH, PIERCE and BLUNT use physical defense;
  - MAGIC uses magical defense;
  - TRUE ignores defense.
- `Element`: NONE, FIRE, COLD, LIGHTNING, POISON, CURSE or VOXEL_BREAK.
  - FIRE to CURSE each use their own resistance on the `CreatureSheet`.
  - NONE is never resisted.
  - VOXEL_BREAK is the element of tools that break voxels (the pickaxe). Creatures have no resistance to it, so they take it like NONE. Voxels will resist it, or take more of it, once attacks can damage voxels (Phase C3, resistances in each voxel JSON).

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
   - players: `playerMinimumHealth`;
   - `isImmortal`: 1;
   - otherwise: 0.

Packets made during a tick are only queued. `CombatSystem.Resolve` runs once, after every awake entity ticked, so the result never depends on which entity ticked first. Packets queued while resolving wait for the next tick.

## Who can be hit

`TargetResolver` answers three questions for every candidate of a delivery. Perception (`EF_Relation`) uses the same relation.

**1. Can it be hit at all?** (`IsHittable`, about the target only)
- **No `CreatureSheet`** (drops, future projectiles): never.
- **Dead:** never.
- **`invulnerable`:** never. It's an optional field on the definition, plus a runtime flag on the entity (the `God` and `Invulnerable` commands; later spawn protection, safe zones, cutscenes).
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

At 0 health (with a floor of 0), `CombatSystem` calls `AIBrain.Kill`:
- **With a `deathState`:** `HierarchicalStateMachineBrain` enters the state named by `brain.deathState` and marks the monster dead. From then on:
  - `anyState` and other rules are ignored;
  - it can't be hit or targeted;
  - it's never saved;
  - an ACTION_FINISHED that no death rule handles despawns it.
- **Without a deathState:** the monster despawns at once.

Future death behaviour (loot, a death clip) becomes actions in that state. The goblin's Death state shows the Pain face and runs `Despawn`.

The death state can't have a parent or children, and its rules can't `goto`.

## Attacking

**Monsters.** `AA_Attack` (durative) runs in three phases:
1. **Waiting:** faces the target and waits for the attack's cooldown, with the target within reach. It fails if the target leaves reach + 0.5.
2. **Windup:** sends `MOBANIM` (clients play `animation` once, then go back to the stance), then resolves the delivery after `windupSeconds`.
3. **Recovery:** waits `recoverySeconds`, then finishes with SUCCESS.

The goblin goes Chase → (`TargetInRange 1.6`) → Attack → (ActionFinished) → Chase.

**Players.** `AN_AttackHitBehaviour` is an event on the Attack states of a third-person battle style (copies in `-FP` styles are ignored, so it's never sent twice). On the local player it sends `PLAYERATTACK`: attack code, combo hit, aim pitch and yaw, timestamp. `Server.PlayerAttack` then:
1. checks that the attack belongs to the player's current battle style (`BattleStyleData.HasAttack`);
2. checks its cooldown, allowing 75% of it for network jitter;
3. resolves the delivery from the player's Server position along the sent yaw.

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
- **When:** while the monster targets you, or for `enemyBarHurtSeconds` after it was hurt, within `enemyBarDistance` blocks of the camera. Bars fade over `enemyBarFadeSeconds`.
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
| `Kill` | Kills the nearest MOB (its deathState runs) |
| `Health` | Your health and poise as the Server has them |
| `Heal [amount]` | Heals you (fully by default) |
| `God` | Toggles your `invulnerable` flag |
| `Invulnerable` | Toggles the nearest MOB's `invulnerable` flag |
| `SeeHitArea <true\|false>` | Shows the volume of every attack executed within 128 blocks of you, for 1.5 s: red when it hit something, yellow when it didn't, with the hitbox points it hit as white cubes |

`SeeHitArea` is drawn by the client from the attack's own delivery (`AttackDelivery.BuildHitAreaMesh`), at the origin and aim the Server sent in `HITAREA`, so it's exactly the volume the Server tested. For Melee that's the thin slice of the slash, tilted with the aim. `HitAreaDisplay` draws it with `Resources/Materials/DebugHitArea` (transparent unlit, a copy of `BasicTransparent`), which draws over terrain. New deliveries override `BuildHitAreaMesh` to be shown. Nothing is collected or sent while no admin has it on.

## Network

| Message | Direction | Layout |
|---|---|---|
| `PLAYERATTACK` | C→S | Attack 2, ComboHit 1, Pitch 2, Yaw 2, Timestamp 4 |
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
- **Network:** about 16 B per player swing and 17 B per monster attack. Bars: 13 B per monster hit, at most 10 × 13 B per second while a monster's poise refills, 14 B per target change, 9 B per change of a player's bars.
- **Bars on the client:** one count check per frame without bars; with bars, 24 vertices each rebuilt per frame and one draw call for all. The HUD costs nothing while idle.

## Adding things

- **A new attack:** [add_new_attack.md](../SOPs/add_new_attack.md).
- **A new delivery, effect or term:**
  1. Subclass `AttackDelivery`, `AttackEffect` or `DamageTerm`.
  2. `Add<T>` it to the matching table of `AITypeRegistry`.
  3. Give it `[AIDoc]` on the class and its JSON fields, so the AI Editor shows it.
  4. Copy any new loader checks into `DevScripts/AIEditor/web/validate.js`.
