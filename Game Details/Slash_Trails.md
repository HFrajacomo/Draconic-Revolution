# Slash Trails

A slash trail is the short-lived ribbon a blade leaves behind while it swings. Players' weapons and fists and monsters' attacks draw one, so swings are easy to read, including other players' and monsters'. Trails are pixel-art strips drawn with the same lit material as the particles, so they look like the rest of the world.

Trails are **client visuals only**. Every client already plays every swing's animation: the local player's First Person and Third Person models, other players' Third Person models, and MOBs through `MOBANIM`. So each client builds its own trails from those animations. There are no network messages and no Server code.

To add a trail look, or trails to a battle style or a monster, follow [SOPs/add_new_slash_trail.md](../SOPs/add_new_slash_trail.md).

## Pieces

| Piece | Where | What it does |
|---|---|---|
| `SlashTrailRenderer` | `Assets/Scripts/VFX/` | Every trail of the session. Owned by `ChunkLoader` (`cl.slashTrails`) and ticked in its `LateUpdate`, after the animators have moved the blades this frame. Pools the trails and their meshes. Does nothing while no trail is active |
| `SlashTrail` | `Assets/Scripts/VFX/` | One trail: samples the blade, rebuilds the ribbon mesh, draws it |
| `SlashTrailKey` | `Assets/Scripts/VFX/` | Which trail an event starts or stops: entity, view (player Third Person, player First Person, MOB) and trail name |
| `SlashTrailProfile` | `Assets/Scripts/VFX/` | How a trail looks. Loaded from `Resources/VFX/Trails/<Name>.json`, listed in `TRAIL_LIST.txt` |
| `AN_SlashTrailStartBehaviour`, `AN_SlashTrailStopBehaviour` | `Assets/Scripts/Animation/AnimationBehaviour/` | Animation events of the battle styles that start and stop a player's trails |
| `SlashTrailDef` (`trails` of an entity's `model`) | `Assets/Scripts/AI/Data/ModelDescriptor.cs` | The trails of a MOB's actions, played by `MobVisual` |
| `SeeTrailPoints` | Admin console | Tuning aid (see [below](#tuning-seetrailpoints)) |

## How a trail is built

- **Inputs:**
  - **Source:** the blade, either a weapon attachment or a bone.
  - **Base and tip points:** two points on the source, which give the blade the ribbon spans.
  - **Space:** the model the trail belongs to, its animator object.
  - **Light anchor:** the entity's feet, where the Voxel Light is read.
- **Samples are kept in the model's own space.** The trail moves and turns with the character. Running doesn't smear it, a first-person trail stays on screen while the camera turns, and floating-origin shifts don't affect it. A swing lasts about 0.25 s, so a trail fixed in the world would add nothing but smearing.
- **Sampling:**
  - While emitting, the blade's base and tip are sampled every frame.
  - The newest sample always follows the blade. A new one is kept every 1/28 of the lifetime, so at most 32 are stored whatever the framerate.
  - Samples older than the lifetime are dropped, except one, so the tail reaches the end of the strip instead of popping.
- **Smoothing:** the ribbon is rebuilt every frame. Between two samples, Catmull-Rom points are added where the blade turned: one every 6°, at most 4. A fast swing at 60 fps is an arc, not a polygon.
- **Vertex data:**
  - UV x is the sample's age over the lifetime (0 at the blade, 1 at the tail end).
  - UV y goes from the base (0) to the tip (1).
  - `TEXCOORD0.zw` holds the Voxel Light, natural and extra, read every 0.2 s.
  - The vertex colour is the profile's tint.
- **Stopping:** a trail stops emitting at its stop event, after its profile's `maxSeconds` (an interrupted swing: stagger, death, a style change), or as soon as its source is destroyed (unequipped). It then fades out and goes back to the pool.
- **The same event twice:** a start for a trail that is still emitting stops the old one, unless it started less than 0.05 s earlier. In that case it's the same event running twice and is ignored.
- **Layer:** each trail is drawn on its model's layer. The local player's First Person trails are on layer 12, so they only show in first person. Its Third Person trails are on layer 9, so only the death camera shows them, like the Third Person body itself. Other players and MOBs use their model's layer. Trails never cast shadows.

## Looks and lighting

Trails are drawn with a copy of `Resources/Particles/Materials/ParticleBase` per profile: the lit `ParticleLit` Shader Graph the particle emitters use. So HDRP lights a trail like the terrain and the particles: by the sun, the time of day and the camera exposure, and by the Voxel Light the trail sends in `TEXCOORD0.zw`. A steel trail is dim in a cave and bright at noon. An `emissive` profile sends extra light 15, so it's lit as if next to a light block and glows in the dark (fire, magic).

The look is the strip texture:
- **Size:** 32 × 8 pixels, with Point filtering, Clamp wrapping, no mipmaps and no compression.
- **Axes:** X goes from the blade (left) to the end of the tail (right), Y from the base (bottom row) to the tip (top row).
- **Alpha is the fade:** the tail fades out in hard alpha steps painted into the strip, and Point filtering keeps every texel a hard square. That's what makes the trail read as pixel art.

Profile fields (`Resources/VFX/Trails/<Name>.json`):

| Field | What it sets |
|---|---|
| `texture` | Resources path of the strip |
| `tint` | Colour multiplied over the strip (`#RRGGBB`). White keeps its colours |
| `brightness` | Multiplies the tint. Above 1 brightens the strip |
| `lifetime` | Seconds each sample lives: how long the tail is (about 0.18) |
| `maxSeconds` | The trail stops by itself after this long |
| `emissive` | Lit as if next to a light block |
| `widthScale` | Part of the blade the ribbon covers, from the tip (1 = base to tip) |

| Profile | Used by |
|---|---|
| `Steel` | Sword (`BASE_Sword`) |
| `Iron` | Pickaxe (`BASE_Pickaxe`) |
| `Ember` | Torch (`BASE_Torch`), emissive |
| `Wind` | Punches (`BASE_Unarmed`) |
| `Claw` | Goblin slash |

An unknown profile is logged once and draws nothing. The placeholder strips come from `DevScripts/VFX/make_trail_placeholders.py`, which never overwrites a repainted strip.

## Player swings

Two animation behaviours go on the `Attack N` states of a battle style, in both the Third Person style and its `-FP` copy. Unlike `AN_AttackHitBehaviour`, they run on every animator that plays the clip, including other players' models, since nothing is sent to the network.

**`AN_SlashTrailStartBehaviour`:**

| Field | What it does |
|---|---|
| `normalizedTime` | When it starts in the clip |
| `trailName` | Names the trail, so the stop event finds it. Two names can run at once, for two weapons |
| `anchor` | The `BoneAnchorType` the weapon hangs from |
| `useAttachment` | `true` follows the weapon attachment on the anchor. `false` follows the anchor's bone itself (punches) |
| `profile` | A profile of `TRAIL_LIST.txt` |
| `baseX/Y/Z`, `tipX/Y/Z` | The blade's base and tip, in blocks along the axes of the weapon or bone. A bone always needs them |
| `baseFraction` | Only for automatic points: where the base sits between the tip (0) and the grip (1). Default 0.35 |

**Automatic blade points:** when `tipX/Y/Z` are left out, a weapon's points come from its mesh (`SlashTrail.GetBladePoints`), so new weapons get trails without being measured. The blade lies along the longest axis of the mesh's bounds, and its tip is the end of that axis farthest from the attachment's pivot (the grip).

**`AN_SlashTrailStopBehaviour`** takes `normalizedTime` and `trailName`.

The first events put every trail from 0.25 to 0.5 of its clip, around the hit at 0.4. Punches follow the hand that throws them: right for `Attack 1` and `Attack 3`, left for `Attack 2`.

## Monster swings

A MOB's model can list `trails` (`SlashTrailDef`):

| Field | What it does |
|---|---|
| `state` | The action's animator state |
| `start`, `end` | Fractions of its clip |
| `anchor` | An anchor of the animation set's `anchors.json` |
| `baseOffset`, `tipOffset` | In blocks along that bone's axes |
| `profile` | A profile of `TRAIL_LIST.txt` |

`MobModelCache` resolves each trail's state hash and bone path once per definition. `MobVisual` starts and stops the trails of the action being played as its clip passes `start` and `end`. While crossfading in, the action is the animator's next state, so its time is read from there. The trails also stop when the action ends early, another action replaces it, the MOB dies or leaves view. A despawned MOB's trails vanish with its model. The Goblin's `Attack 1` (the slash) has a `Claw` trail. The rock throw has none.

`ModelDescriptor.PostDeserialize` checks every trail on load: a state, 0 ≤ `start` < `end` ≤ 1, a valid anchor, a `tipOffset` and a profile. The AI Editor checks the same, plus that the profile is in `TRAIL_LIST.txt`.

## Tuning: SeeTrailPoints

`SeeTrailPoints true` (a client command of the Admin Console) draws the base-to-tip segment of every sample of every trail in magenta. It also keeps a stopped trail frozen on screen for 3 s, so the whole swing can be looked at. Use it to place `base`/`tip` points on fists and claws and to tune the start and stop times: the segments should sit along the blade for the whole swing. `SeeTrailPoints false` hides them.

## Performance

| | Cost per frame (client) |
|---|---|
| No swing happening | One empty-list check |
| Each active trail | At most 32 samples to at most 250 vertices, rebuilt without allocations, plus 1 draw call |
| A MOB playing an action | Two float comparisons per trail |
| A typical fight (you and 3 goblins) | About 4 trails for 0.3 s per swing: well under 0.1 ms of CPU and 4 small transparent draws |

The local player's Third Person trails are built in first person too, since that animator always runs, but they're never drawn there.
