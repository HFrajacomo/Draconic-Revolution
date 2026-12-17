# Character models ("Pixel-Forged")

The modular character body and its tools: faceted low-poly geometry wearing crisp, point-filtered pixel art at **twice the voxel texel density**. One body mesh serves both masculine and feminine characters. How to add models is in `SOPs/add_new_character_model.md`.

## Files

| File | What it is |
|---|---|
| `Assets/BlenderFiles/Characters.blend` | The single Blender file: `CharacterArmature` (with the `BodyShape` drivers), every body part, both hair examples and **every character animation** (60 actions, each with a fake user). It has **no materials**. |
| `Assets/Resources/CharacterModels/Characters.fbx` | What the game loads (`Resources` path `CharacterModels/Characters`): the armature, every mesh and every action as a take named `CharacterArmature\|<action>`. Build Controllers copies the takes into `Resources/AnimationClips`. |
| `Assets/Resources/CharacterModels/Textures/C2_Skin.png` | 128×128, full red (255,0,0): all skin. **Shared** by every unclothed part (head, torso, hands, legs, feet, ears): they all register this one texture. |
| `Assets/Resources/CharacterModels/Textures/C2_Hair_Short_SidePart.png`, `C2_Hair_Long_Straight.png` | 128×128, full green: hair takes its Primary colour. Alpha cuts the fringe tips and card ends. |
| `Assets/Resources/CharacterModels/Textures/C2_Face.png` | 512×128 face strip, one 128×128 frame per expression (open, blink, open, blink). Drawn by the Face shader, not by the mask. |
| `build_characters.py` | The generator that rebuilds parts of the `.blend` (see below). The rig and the animations are copied from the file unchanged. It ends by running `finalize_characters.py`. |
| `finalize_characters.py` | Makes the `.blend` follow the texture rules, then exports: removes every material and image, gives each part its own 128×128 UV square (moving its islands at the same pixel density, apart if they overlap, or re-unwrapping them when they are off the texture or at the wrong density), writes the base textures **that don't exist yet** (existing textures may be painted by hand and are never overwritten) and runs `export_characters.py`. Geometry, weights, the rig and the animations are never changed. |
| `export_characters.py` | Exports `Characters.fbx`: armature, meshes and every action, baked on every frame without key reduction, with `BodyShape` at rest. Never changes the `.blend`. Run it after any edit in Blender. |
| `reweight_hands.py` | Re-applies the weight painting of the hands (the part of `C2_Torso` past the wrists) in place, keeping the edited geometry. The wrist rings keep the forearm's weights. |
| `fill_unweighted.py` | After adding geometry by hand: gives every unweighted vertex (in any part) the weights of the nearest weighted vertex it is connected to, in place. |
| `reshape_legs.py` | Widens each leg of `C2_Legs` side to side and moves it towards the middle, by height (its `RINGS` table), in place or into a copy (`-- --in-place` / `-- --out file.blend`). Bones, weights, UVs, the hip seam and the ankle seam stay as they are. It applies its change again on every run, so run it once. Used on 2026-12-16: thighs 0.30 → 0.36 wide, crotch gap 0.21 → 0.11. |

Every script is run from the repository root with the `.blend` closed in Blender, for example:

```
"C:\Program Files\Blender Foundation\Blender 5.1\blender.exe" -b Assets/BlenderFiles/Characters.blend --python DevScripts/Characters/export_characters.py
```

**Textures are RGB masks:** R = skin, G = primary, B = secondary, A = cut-out (under 0.5 isn't drawn). Every model texture is 128×128. The full rules, including the face's colour code, are in `SOPs/add_new_character_model.md`.

**Parts are edited by hand in Blender, so the generator only rebuilds what you ask for.** Close Blender before running it, because it saves the file.

- **Rebuild some parts:** `-- --overwrite --only C2_Feet` (comma-separated part names) rebuilds just those parts. Every other part is copied from the existing `.blend` unchanged (geometry, UVs and weights). Each rebuilt part gets its own 128×128 UV square.
- **Rebuild everything:** `-- --overwrite` rebuilds every part. The hands are part of `C2_Torso`, so rebuilding the torso also rebuilds procedural hands, welded to the wrists.
- **Edits are protected:** every generated mesh stores a fingerprint of its geometry (`c2_hash` on the mesh). If a part about to be rebuilt was edited in Blender since it was generated, the generator names it and stops. Leave it out of `--only`, port the edit into `build_characters.py`, or pass `--discard-edits` to rebuild it anyway.
- **Seams are still checked:** when a rebuilt part meets a kept one, the report checks that the kept part's seam ring is still where the generator expects it; a seam between two kept parts is not checked.

**After editing the hand geometry,** re-apply its weights instead:

```
"C:\Program Files\Blender Foundation\Blender 5.1\blender.exe" -b Assets/BlenderFiles/Characters.blend --python DevScripts/Characters/reweight_hands.py
```

The re-weighting script works like this:
- It classifies every hand vertex as palm, index finger, mitten or thumb, using its position relative to the bones.
- It weights each vertex along that part's bone chain, then smooths the weights once across welded joins.
- The wrist ring copies the torso's wrist weights exactly.
- Close Blender before running it, because it saves the file.

To rebuild parts (Blender 5.1), for example only the feet:

```
"C:\Program Files\Blender Foundation\Blender 5.1\blender.exe" -b --python DevScripts/Characters/build_characters.py -- --overwrite --only C2_Feet
```

The generator prints a validation report. It checks that every vertex group is a bone, that no vertex has more than 4 influences, that weights sum to 1, that seam rings match (including the kept hands against the torso wrists), that no arm vertex sits inside the chest, that the legs are no wider than the hips, the triangle counts and that every part fits its 128×128 texture. It should end with `RESULT: OK`.

## Conventions
- Metric units, Z up, the character **faces -Y**, and `.L` is +X.
- The model is about 4.2 Blender units tall. Unity scales it by `PLAYER_MODEL_SCALING_FACTOR` (0.45).
- **Texel density:** 64 px per Unity metre = **28.8 px per Blender unit**. UVs are straightened strips snapped to whole pixels, so the pixel art never shears.
- **No material slots** (hats are the one exception, see the SOP), and every surface is flat-shaded. Each part's UVs fill its own 0–1 square, one 128×128 texture.
- Unity import settings (Point filtering, no mipmaps, uncompressed RGBA32, Read/Write) are applied by `Assets/Scripts/Editor/CharacterImportSettings.cs`, which also imports the takes of `Characters.fbx` without compression.

## Objects

| Object | Collection | Part |
|---|---|---|
| `C2_Head` | Body | Required. Head plus neck. |
| `C2_Face` | Body | Decal over the head front, so faces and expressions can be swapped. Its texture is projected straight from the front, so keep painted features between the head's rows: mouth between z 3.59 and 3.70, eyes between 3.70 and 3.86, brows between 3.86 and 3.98 (`HEAD_ROWS` in `build_characters.py`). |
| `C2_Torso` | Body | Required. Chest, abdomen, both arms and both hands (thumb, index finger and a three-finger mitten; joined into the torso on 2026-12-11, so tops and gloves replace the whole part). Each arm is a straight tube that runs on into the body: its socket is the arm tube cut by one slanted plane, from the armpit corner on the chest side to the outer shoulder edge, so the vertices are shared, nothing overlaps and there is no ledge at the armpit. |
| `C2_Legs` | Body | Required. Pelvis and both legs down to the ankles. The thighs are welded to the pelvis bottom through a shared crotch vertex and are never wider than the hips. |
| `C2_Feet` | Body | Required. Bare feet: one continuous tube per foot that starts on the ankle seam and bends forward to the toes (heel at the back, flat sole, instep, ball and toes), so no part of the foot overlaps another or pokes through the leg when the foot bends. Tall enough at the heel, instep and ball to read as a foot. |
| `C2_Ears_Human` | Addons | Race addon (the human ears). |
| `C2_Ears_Elven` | Addons | Race addon (`Elven_Ears`): the human ear's root and plate with the top drawn up and back into a long point that leans outwards. |
| `C2_Ears_Orcish` | Addons | Race addon (`Orcish_Ears`): broader and lower than the human ear, with a point aimed back and out and a notch in the back edge. |
| `C2_Horns_Dragonling` | Addons | Race addon (`Dragonling_Horns`): a tapering six-sided horn on each side of the top of the forehead, curving back over the skull. Dragonlings have no ears. Textured with the full-green `C2_Primary`, whose G takes the fixed colour `111111` from `addons_db.txt`, so the horns are always very dark grey. |
| `C2_Hair_Short_SidePart` | Hair/Hair_Short | Hair example 1: a solid shell mesh (tier 2). |
| `C2_Hair_Long_Straight` | Hair/Hair_Long, hidden | Hair example 2: shell plus double-sided, alpha-clipped strand cards (tier 3). |

**Seams:** neck (Head/Torso, 12 vertices), hip line (Torso/Legs, 12) and ankles (Legs/Feet, 8). The wrists are inside `C2_Torso`.
- Inside a part, joins are welded rather than overlapped: the arm sockets weight from the chest (armpit) to `Shoulder` (top), and the pelvis bottom ring and crotch vertex blend `Hips` into each `UpperLeg`.
- On both sides of a seam the ring has the same vertex positions **and** weights, so the runtime stitch leaves no gap.
- Clothing that replaces a part must keep its seam rings identical.

## Rig
`CharacterArmature` keeps the bone names, rest pose and rolls of the original character rig, so the animations made for it still play. The following bones were added to it.

| Bone | Parent | Purpose |
|---|---|---|
| `Index.L/R`, `IndexTip.L/R` | `Hand` | Separate index finger. `Fingers`/`FingerTips` now drive the three-finger mitten. |
| `Shape_Chest.L/R` | `UpperTorso` | Body shape: chest volume. |
| `Shape_Waist` | `LowerTorso` | Body shape: waist width. |
| `Shape_Hip.L/R` | `Hips` | Body shape: hip width. |

The armature object has a **`BodyShape`** custom property:
- **0** is masculine, **0.5** is the rest pose (androgynous) and **1** is feminine.
- Drivers move the shape bones and also pull `Shoulder.L/R` inward for narrower shoulders.
- This is a Blender preview of what the game will do at runtime.

To preview it, select the armature and drag the property under Object Properties › Custom Properties.

## Animations
The 60 animations are actions in `Characters.blend`, keyed on `CharacterArmature` at 24 fps (third-person and `-FP` sets for unarmed, sword, pickaxe and torch, plus locomotion). They come from the original character file and were changed on 2026-12-12:
- **Index finger:** `Index`/`IndexTip` follow `Fingers`/`FingerTips`, so the index curls with the mitten in every grip and fist. Each index key is the finger key converted to the index bone's frame, `q_index = C · q_fingers · C⁻¹` with `C = Rest_index⁻¹ · Rest_fingers` (rest rotations in armature space): the index bones are rolled about 180° from the fingers, so the values can't be copied directly. Keys are at the fingers' key frames, plus whole-frame keys where the index would drift more than 0.5° between them. In actions where a hand never curls, its index is held at rest on the first and last frame.
- **Faster (1⅓×):** every key time and frame range was scaled by 2/3 of the original (for example 42-frame attacks became 28 frames and 120-frame idles 80). Keys that fell between frames moved to the nearest free whole frame (at most half a frame), so a loop's length rounds too: the 40-frame walks became 27 frames and the 25-frame FP runs 17. One key had no free frame and was removed: frame 8 of `Attack 1 - Sword -FP` (original numbering).
- When you make a new grip or fist, curl the index with the fingers the same way.
- To add or change one, edit the action in Blender (give new actions a fake user), run `export_characters.py`, list it in `Assets/Resources/Animations/<Controller>/<Controller>.json` and run **Editor Tools → Animations → Build Controllers** in Unity.
- Every take is baked for **every bone**, so bones an action doesn't animate (the `Shape_*` bones, for example) are keyed at their rest pose.

## Open items
- **Body shape at runtime:** every clip keys the `Shape_*` bones at rest, so the runtime body shape (and the shoulder offset) must be applied **after the Animator** (in `LateUpdate`). Male and female characters use the same meshes until then.
- **Races:** each race has its own addon (human, elven and orcish ears, dragonling horns), coloured by the skin, except the horns, which are always `#111111` (a fixed colour in `addons_db.txt`). The Dragonling scales (skin) don't exist yet.
- **Clothing and hats:** only the unclothed body and the two hair examples exist.
