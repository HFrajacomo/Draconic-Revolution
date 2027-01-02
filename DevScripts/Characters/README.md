# Character models (3.0, blocky)

The modular character body and its tools: a connected low-poly surface made of blocks, wearing crisp, point-filtered pixel art at **twice the voxel texel density**. One body mesh serves both masculine and feminine characters. How to add models is in `SOPs/add_new_character_model.md`.

## Files

| File | What it is |
|---|---|
| `Assets/BlenderFiles/Characters.blend` | The single Blender file: `CharacterArmature` (with the `BodyShape` drivers), every model and **every character animation** (62 actions, each with a fake user). |
| `Assets/Resources/CharacterModels/Characters.fbx` | What the game loads (`Resources` path `CharacterModels/Characters`): the armature, every mesh and every action as a take named `CharacterArmature\|<action>`. Build Controllers copies the takes into `Resources/AnimationClips`. |
| `Assets/Resources/CharacterModels/Textures/C3_Skin.png` | The skin mask. **Shared** by every unclothed part (head, torso with its hands, legs, feet, ears). |
| `Textures/C3_Top_Gloves.png`, `C3_Pants_Simple.png`, `C3_Boots_Simple.png`, `C3_Hair_*.png`, `C3_Horns.png` | One mask for each other model. |
| `Textures/C3_*_Mining_*.png` | The masks of the clothes of the Mining skill. |
| `Textures/C3_Face_Gentle.png`, `C3_Face_Cheerful.png`, `C3_Face_Stern.png`, `C3_Face_Weary.png` | Face strips, one 128×128 frame per expression: eyes open and blink. Drawn by the Face shader with its own colour code. |
| `paint_faces.py` | Paints the face strips from small drawings made of letters, one letter per pixel of the body's textures. To change a face, edit its drawing and run `python DevScripts/Characters/paint_faces.py --overwrite`, which also replaces changes made by hand to the PNGs. It doesn't need Blender. |
| `build_characters.py` | The generator: rebuilds the `C3_` models and their masks inside `Characters.blend`. |
| `class_clothes/` | The clothes that only characters with a skill can wear, one file per skill (`mining.py`), read by `build_characters.py`. `_garments.py` has the cuts they share. They aren't scripts to run by themselves. See *Clothes of a skill* in `SOPs/add_new_character_model.md`. |
| `check_characters.py` | Checks the models, the masks' colour code and the db files, and renders previews. It takes the clothes and hats to check from the db files. Never saves anything in the project. |
| `export_characters.py` | Exports `Characters.fbx`. Never changes the `.blend`. Run it after any edit in Blender. |
| `fill_unweighted.py` | After adding geometry by hand: gives every unweighted vertex the weights of the nearest weighted vertex it is connected to, in place. |

Every script is run from the repository root with the `.blend` **closed in Blender**, for example:

```
"C:\Program Files\Blender Foundation\Blender 5.1\blender.exe" -b Assets/BlenderFiles/Characters.blend --python DevScripts/Characters/export_characters.py
```

## Editing the models
**By hand:** edit the mesh or paint its texture, save, close Blender, then run `check_characters.py` and `export_characters.py`.

**With the generator:** change the boxes or the painting in `build_characters.py` and run it with `-- --overwrite`, then check and export.
- It rebuilds **all** the models it generates, and their masks. The rig, the actions, the face strips and any model you added yourself stay as they are.
- **Edits are protected:** every generated mesh stores a fingerprint of its shape, UVs, weights and texture. If one was edited by hand since, the generator names it and stops. Port the edit into the script, or pass `--discard-edits` to lose it.
- The previous `.blend` is copied to `%TEMP%\character_backups` first. The masks aren't, so commit them before regenerating.

**Checking:** `check_characters.py` should end with `RESULT: OK`. Add `-- --renders <folder>` for pictures, and `-- --reference <file.blend>` to also check that the rig and the actions still match another file. `-- --check <groups>` runs only some checks and `-- --only <groups>` only some pictures, so several Blenders can share the work (the groups are listed at the top of the script).

## Conventions
- Metric units, Z up, the character **faces -Y**, and `.L` is +X.
- The model is about 4.2 Blender units tall. Unity scales it by `PLAYER_MODEL_SCALING_FACTOR` (0.45).
- **Texel density:** 64 px per Unity metre = **28.8 px per Blender unit**. Boxes can taper, and each face's UVs keep its real shape, rounded to whole pixels, so the pixel art never shears.
- **The head** is one connected surface too: `HEAD` lists its eight-sided outlines (`Level`) from the top to the neck. The front is flat from the forehead to the chin, where the face goes, and the cheeks, jaw and crown slant away from it. The hair is built around the same outlines (`head_at(z).grown(pixels)`), so change both together. Pieces of hair must overlap, or the head shows through: `check_characters.py` looks for such gaps. Only the nose is a separate block.
- **One connected surface.** Each block of the trunk, arms, hands, legs and feet starts on exactly the polygon where its neighbour ends, with the same vertices, and there is no face between them. Never push one block into another to join them.
- **Joints bend on the bone's pivot.** The polygon of a joint sits there, weighted half to each bone. Elbows and knees are hinges: one edge on the outer side, and a narrow strip on the inner side (front of the elbow, back of the knee) that folds away, so the limb doesn't get thin.
- **Models share the vertices of their joints.** Where two models meet, both end on the same polygon, with the same positions and weights, so no pose can open the joint. Every garment must end on the polygons of the part it replaces:

| Joint | Models that share it | Ring, in Blender units | Weights |
|---|---|---|---|
| Neck | Head / torso or top | z 3.335, 0.326 wide, 0.306 deep, centre y 0.012 | half `UpperTorso`, half `Neck` |
| Hips | Torso or top / legs or pants | z 2.10, 0.701 wide, 0.424 deep, centre y 0.004, plus a vertex in the middle of its front and back edges | corners half `Hips`, half `Shape_Hip` of their side; middles `Hips` |
| Ankles | Legs or pants / feet or boots | z 0.30, 0.271 wide, 0.271 deep, centre x ±0.255, y 0.037 | `LowerLeg` of its side |

  These are `RING_NECK`, `RING_HIPS` with `HIPS_MID`, and `RING_ANKLE` in `build_characters.py`. A hem, a collar or a boot shaft hangs from the garment's own vertices, over the joint.
- **No two faces on the same plane**, or they flicker. Hair, ears and horns are still separate boxes that overlap, so they must differ a little in size.
- **Neutral build.** One body serves male and female characters: slim, tapered limbs, a light waist and no painted muscles. The `bust` boxes sit hidden just under the chest, and the `BodyShape` slider brings them out.
- **Colour code:** R = skin, G = primary, B = secondary, one channel per pixel. The plain surface is exactly 255, so the picked colour shows as it is. Folds, stitching, laces, soles and strands are darker values of the same channel.
- **Skin UVs:** left and right limbs share their pixels in `C3_Skin`. Clothes and hair have separate pixels for each side.
- **Preview materials** only colour the Blender viewport, and the export leaves them out. Change the colours in their RGB nodes.
- Unity import settings (Point filtering, no mipmaps, uncompressed RGBA32, Read/Write) are applied by `Assets/Scripts/Editor/CharacterImportSettings.cs`, which also sets the Keyframe Reduction of the takes. Face strips are imported as sRGB because their names start with `C3_Face`.

## Objects

| Object | Collection | Part |
|---|---|---|
| `C3_Head` | Body | Required. Head plus neck. |
| `C3_Face` | Body | A flat piece in front of the head with the outline of its front, so faces and expressions can be swapped. It narrows towards the chin. Of a 128 px frame it shows rows 13 to 105 from the top, centred on x = 64: 84 px wide at the brows, 83 at the eyes and nose, 75 at the mouth and 62 at the chin. Keep features inside it. |
| `C3_Torso` | Body_Unclothed | Required. Chest, abdomen, both arms and both hands (thumb, index finger and a three-finger mitten). |
| `C3_Legs` | Body_Unclothed | Required. Pelvis and both legs. |
| `C3_Feet` | Body_Unclothed | Required. Bare feet, with four toes of the same size. |
| `C3_Top_Gloves` | Clothes | `Basic with Gloves`: replaces the torso. Shirt in the primary colour, gloves in the secondary. |
| `C3_Pants_Simple` | Clothes | `Simple Pants`: replaces the legs. |
| `C3_Boots_Simple` | Clothes | `Simple Boots`: replaces the feet. |
| `C3_Top_Mining_*`, `C3_Legs_Mining_*`, `C3_Boots_Mining_*`, `C3_Hat_Mining_*` | Class_Clothes, inside Clothes | The two looks of the Mining skill, `Vest` and `Hauler`, each in a male (`_M`) and a female (`_F`) cut. Hats have a second material slot with the hairline plane, which is never drawn. |
| `C3_Ears_Human`, `C3_Ears_Elven`, `C3_Ears_Orcish` | Addons | Race addons, coloured by the skin. |
| `C3_Horns_Dragonling` | Addons | Race addon. Dragonlings have no ears. Its mask is green, and `addons_db.txt` fixes that colour to `111111`, so the horns are always very dark grey. |
| `C3_Hair_Short_SidePart`, `C3_Hair_Long_Straight` | Hair | Solid hair, in the primary colour. |

`Body_Unclothed`, `Class_Clothes`, `Hair_Long` and the other race addons start hidden. Click their eye in the Outliner to show them (`Alt+H` over the viewport shows hidden objects, but not hidden collections).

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
The 62 animations are actions in `Characters.blend`, keyed on `CharacterArmature` at 24 fps (third-person and `-FP` sets for unarmed, sword, pickaxe and torch, plus locomotion). They come from the original character file and were changed on 2026-12-12:
- **Index finger:** `Index`/`IndexTip` follow `Fingers`/`FingerTips`, so the index curls with the mitten in every grip and fist. Each index key is the finger key converted to the index bone's frame, `q_index = C · q_fingers · C⁻¹` with `C = Rest_index⁻¹ · Rest_fingers` (rest rotations in armature space): the index bones are rolled about 180° from the fingers, so the values can't be copied directly. Keys are at the fingers' key frames, plus whole-frame keys where the index would drift more than 0.5° between them. In actions where a hand never curls, its index is held at rest on the first and last frame.
- **Faster (1⅓×):** every key time and frame range was scaled by 2/3 of the original (for example 42-frame attacks became 28 frames and 120-frame idles 80). Keys that fell between frames moved to the nearest free whole frame (at most half a frame), so a loop's length rounds too: the 40-frame walks became 27 frames and the 25-frame FP runs 17. One key had no free frame and was removed: frame 8 of `Attack 1 - Sword -FP` (original numbering).
- When you make a new grip or fist, curl the index with the fingers the same way.
- To add or change one, edit the action in Blender (give new actions a fake user), run `export_characters.py`, list it in `Assets/Resources/Animations/<Controller>/<Controller>.json` and run **Editor Tools → Animations → Build Controllers** in Unity.
- Every take is baked for **every bone**, so bones an action doesn't animate (the `Shape_*` bones, for example) are keyed at their rest pose.
- **A bone that an action doesn't key is exported at rest.** `Carry Draw - Torch` and its `-FP` version, for example, don't key the right arm.

## Open items
- **Body shape at runtime:** every clip keys the `Shape_*` bones at rest, so the runtime body shape (and the shoulder offset) must be applied **after the Animator** (in `LateUpdate`). Male and female characters use the same meshes until then.
- **Races:** each race has its own addon (human, elven and orcish ears, dragonling horns), coloured by the skin, except the horns, which are always `#111111` (a fixed colour in `addons_db.txt`). The Dragonling scales (skin) don't exist yet.
- **Clothing and hats:** everyone has one top, one pair of pants, one pair of boots and two hairstyles, and no hat. Only the Mining skill has clothes of its own.
