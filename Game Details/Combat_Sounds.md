# Combat Sounds

Attacks make a sound when they swing and another when they hit, and weapons make one when they are drawn and another when they are put away. The sounds of swings and hits belong to the **attack**, not to the weapon or the monster, so anything that uses an attack sounds the same.

## Data

- **`Resources/Audio/COMBAT_SOUNDS.json`**: one entry per attack with its `swingSounds`, `hitSounds`, `impactSounds` and volumes, plus the settings they share (pitch, amount of sources). Every parameter is explained in the file. An attack without an entry is silent. Its `styles` have the sounds and volume of drawing and putting away each style.
- **`Resources/Audio/SOUNDS_LIST.json`**: each sound is a normal `SFX_3D`. Swings, unsheathes and sheathes are heard up to 16 blocks away (`MIDLOW`) and hits up to 32 (`MID`).
- **Files**: `StreamingAssets/Audio/sfx_3d/Combat/<Weapon>/`. They're synthesized, without recordings, except the goblin's idle, hurt and death sounds.

One of the sounds of a list is picked at random, never the same twice in a row, with a small random pitch. They follow the 3D SFX slider.

`voxelHitVolume` is lower than `hitVolume` because a voxel that is hit already plays its own sound ([Voxel_Sounds.md](Voxel_Sounds.md)).

## Code

| Class | Does |
|---|---|
| `CombatSoundSettings`, `CombatSound` | The JSON file and its entries. Read by `AudioLoader` |
| `CombatSoundPlayer` | Plays the swings and hits. Owned by `ChunkLoader` (`cl.combatSounds`). Loads every clip when the world opens |
| `AN_SheatheSoundBehaviour` | Battle style and Carry Style event that plays an unsheathe or a sheathe |
| `SoundPool` | The reusable AudioSources. `VoxelSoundPlayer` has its own |
| `SoundPicker` | Finds sounds by name and picks one at random. Shared with `VoxelSoundProfile` |
| `AN_SwingSoundBehaviour` | Battle style event that plays a player's swing |
| `SwingSoundDef` | The `swingSounds` of a monster's model, played by `MobVisual` |

## Swings

Every client already plays every swing's animation, so swings need no network messages, like slash trails ([Slash_Trails.md](Slash_Trails.md)).

- **Local player**: heard from the First Person animation, without a direction, so it doesn't jump to one ear while moving. Its Third Person model stays silent.
- **Other players**: heard from their Third Person animation, at their model. That controller can play an attack in two layers at once, which runs the event twice, so `CombatSoundPlayer` drops a repeated swing of the same player within 0.1 s.
- **Monsters**: heard once per action, when the clip of `state` gets to `time`.
- **Items thrown by players**: `ProjectileVisuals` plays the swing where the item leaves, when `PROJSPAWN` arrives. That is the moment the arm swings, so the throw's clip has no sound event.

The event must be in the Third Person style **and** its `-FP` copy. A clip used by several states (the pickaxe's) only gets the events of the first one, so all of them must have the same events.

## Unsheathing and sheathing

Each style has one sound for each, played by an `AN_SheatheSoundBehaviour` event: in `Weapon Unsheathe` and `Weapon Sheathe` of battle styles, and in `Carry Draw` and `Carry Stow` of Carry Styles, in the Third Person file **and** its `-FP` copy. Like swings, they need no network messages, and the local player is only heard from its First Person animation.

- `style` names the entry of `styles`. The torch's Carry Style uses the same one as its battle style.
- `sheathe` is true when the item is put away.
- `offHand` is true in Carry Styles. It multiplies the volume by `offHandVolume`, and lets the item be heard together with the main weapon.

The clips are made to match the animation, so the event starts them early enough for the important moment to land in time:

| Clip | Moment in the clip | Matches |
|---|---|---|
| `Unarmed_Unsheathe` | Smack at 0.16 s | The fists' fastest movement, at 0.46 of the clip |
| `Sword_Sheathe` | Click at 0.28 s | The sword reaching the belt, at 0.8 |
| `Pickaxe_Sheathe` | Knock at 0.16 s | The pickaxe reaching the belt, at 0.8 |
| `Torch_Unsheathe` | Fire catches at 0.44 to 0.46 s | The fire appearing, at 0.7 |
| `Torch_Sheathe` | Knock at 0.08 s, under the hiss | The torch reaching the belt, at 0.8 |

The other clips start when the hand takes the weapon.

A monster's attack without an animation can't swing (slimes hurt by touch), so it's only heard when it hits.

## Idle sounds of monsters

`idleSounds` of an entity's `model` are sounds it makes at random while alive: `sounds`, `volume`, `minSeconds` and `maxSeconds`. `MobVisual` counts the time of each monster and `MobSoundPlayer` (`cl.mobSounds`) plays them, with a pool of 8 sources of its own so they never replace the sounds of a fight. Each client picks its own moments, so players don't hear them at the same time.

## Taking damage

Heard together with the attack's hit sound, only when health was really lost (not when healed or when everything was resisted). The killing blow is heard too: monsters with `deathSounds` play one of those instead of a hurt sound.

- **Monsters**: `hurtSounds` and `hurtVolume`, and the optional `deathSounds` and `deathVolume`, of the entity's `model`. `EntityHandler.SetMobHealth` plays them when `MOBHEALTH` lowers the health, through `MobSoundPlayer`. Nothing extra is sent.
- **Players**: `playerHurtSounds` and `playerHurtVolume` of `COMBAT_SOUNDS.json`, the same for every character. Clients only know their own health, so `CombatSystem.Finish` sends `PLAYERHURT` to the clients that have the chunk, at most once per player per tick. When the player dies, `CombatSystem.Kill` sends it with its `Died` flag instead, and `playerDeathSounds` and `playerDeathVolume` are used (empty: a hurt sound). The local player hears its own without a direction.

## Breaking weapons

`weaponBreakSounds` and `weaponBreakVolume` of `COMBAT_SOUNDS.json`, the same for every weapon. Heard together with the hit that took the last of the durability, only once, because a broken weapon doesn't wear out any more. `Server.WearWeapon` sends `WEAPONBREAK` to the clients that have the player's chunk, and `EntityHandler.PlayerWeaponBreak` plays it at the player. The local player hears its own without a direction. See [Combat.md](Combat.md#weapon-durability).

## Dodging

`dodgeSounds` and `dodgeVolume` of `COMBAT_SOUNDS.json`, played by `CombatSoundPlayer.PlayDodge`. **Nothing calls it yet**: combat has no dodging (Evasion isn't used). When it does, the Server must tell the clients who dodged, like `PLAYERHURT`.

## Hits

Only the Server knows what an attack hit. `CombatSystem.Hit` and `HitVoxel` send `ATTACKHIT` to the clients that have the chunk loaded, once per target, when an effect of the attack does damage. Heals, and voxels protected from monsters by `mobVoxelDamage`, send nothing.

The Server sends it for every attack, even the silent ones: it knows nothing about sounds. The hit is heard after a round trip to the Server, like health bars.

## Impacts

`impactSounds` and `impactVolume` of an attack are heard when its projectile stops on a creature or a voxel, **even when it does no damage**, like a pebble landing on the ground. Hits, instead, need damage. The Server's `PROJEND` already says where the projectile stopped and if it hit something, so nothing else is sent: `ProjectileVisuals.End` plays it with `CombatSoundPlayer.PlayImpact`. A projectile that flew too far or left the loaded chunks is silent.

Pebbles and the goblin's rock use `Pebble_Hit` here and have no `hitSounds`, or both would be heard on creatures. A projectile that goes through several targets plays its impact only where it stops.

## Cost

Nothing runs per frame, except a timer for each monster with `idleSounds`. A swing, a hit, an unsheathe or a sheathe takes one AudioSource of the pool (at most `maxVoices`, 16), and a hit is one message of 16 bytes per target.
