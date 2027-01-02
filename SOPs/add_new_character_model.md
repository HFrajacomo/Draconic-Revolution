# Character Models

Every in-game character model is **one Blender mesh plus one texture**. All meshes, the `CharacterArmature` rig and every character animation live in `Assets/BlenderFiles/Characters.blend`, which is exported to `Assets/Resources/CharacterModels/Characters.fbx`. A model's texture is a 128×128 PNG in `Assets/Resources/CharacterModels/Textures/`. Mesh and texture are linked to each other only by the model's line in its db file.

Exporting from Blender and importing into Unity is where most character problems come from, so this SOP lists every rule that has mattered so far. See `DevScripts/Characters/README.md` for the art style (blocky), the objects of the file and the Blender scripts.


## Textures: the RGB mask
A model's texture doesn't hold colours. Each channel says how much of one of the character's colours a pixel takes, and the `CharacterMask` shader mixes them:

| Channel | Colour it takes |
|---------|-----------------|
| R | Skin colour |
| G | Primary colour of the slot (picked in the Character Creator) |
| B | Secondary colour of the slot |
| A | Cut-out: pixels under 0.5 aren't drawn (hair cards, frayed edges) |

`colour = R × skin + G × primary + B × secondary`. Follow these rules, which `check_characters.py` tests on the generated masks:
- **Main surfaces are exactly 255** in their channel: `(255,0,0)` for skin, `(0,255,0)` for primary, `(0,0,255)` for secondary. The colour picked by the player then shows as it is.
- **Only painted details are darker**, such as folds, seams, stitching and laces: `(0,180,0)` is a darker primary.
- **Use one channel per pixel.** Mixing channels blends two of the character's colours, so do it only when you want that blend.

- **Every model texture is 128×128.** Editor Tools → Characters → Validate Models reports any that isn't.
- **Paint in Point filtering, on whole pixels.** UVs are laid out at the body's pixel density (about 28.8 px per Blender unit). Don't scale islands, or their pixels won't match the body's.
- **Textures are shared.** Several models can register the same texture name. The unclothed body parts (head, torso with its hands, legs, feet and ears) all use `C3_Skin`, so the skin is painted only once. `ModelHandler` loads each texture name once.
- **The Character Creator only shows the pickers a texture uses.** If no visible pixel has G, the Primary picker is hidden, and the same for B and Secondary.
- Import settings (Point filtering, no mipmaps, uncompressed RGBA32, Clamp, Read/Write, linear) are applied automatically by `Assets/Scripts/Editor/CharacterImportSettings.cs` to everything in `Resources/CharacterModels/Textures/`, and its model settings to `Characters.fbx`. Don't change them in the Inspector. The character animations (its takes) are imported with Keyframe Reduction (0.05 rotation error, 0.5 position and scale error) and without constant scale curves; to change those errors, follow *Checking the key reduction of the character clips* in `DevScripts/Animations/README.md`.

### Faces are the exception
Faces keep the Face shader and its expression animation. **A face texture's name must start with `C3_Face`**, because that is how `CharacterImportSettings` knows to import it as sRGB. A face texture is a **strip of 128×128 frames, one per expression**, side by side (frames 0/1 are open/blink, 2/3 the second pair). `C3_Face` shows only part of a frame, narrowing towards the chin: rows 13 to 105 from the top, centred on x = 64, 84 px wide at the brows, 83 at the eyes and nose, 75 at the mouth and 62 at the chin:
| Texel | Drawn as |
|---|---|
| Transparent | Skin colour |
| Grey, R = G = B `(v,v,v)`, black and white included | That grey, as it is |
| Only red `(r,0,0)` | Skin colour, scaled by r |
| Only blue `(0,0,b)` | The face's **primary** colour (the eye colour), scaled by b |
| Only green `(0,g,0)` | The face's **secondary** colour, scaled by g (lips, freckles, markings: anything) |
| Red = blue, no green `(v,0,v)` | The **hair** colour (the hair's primary), scaled by v. Use it for brows, lashes and beards |
| Any other colour | Drawn as it is |

- The scale factors use the painted 0–255 value, so `(128,0,0)` is half-bright skin, the same shade a body mask gives for R = 128.
- "Equal" and "0" allow 1 level of slack, so `(200,1,200)` still takes the hair colour. Anything further off is drawn as it is.
- The Character Creator shows the face's Primary picker only if the strip has an only-blue pixel, and the Secondary picker only if it has an only-green pixel. The hair colour comes from the hair's own picker.
- The shader code is `FaceMask` in `Assets/Scripts/Rendering/ShaderFunctions/CharacterMask.hlsl`, used by `Face.shadergraph`.
- **Style:** draw features in squares of 5×5 texels, which are one pixel of the body's textures, so the face matches the skin and clothes. The columns start on multiples of 5 from x = 64, and the rows on 24 from the bottom. The fringe of the hair covers everything above row 24 from the top.
- The easiest way to make one is to add a drawing to `DevScripts/Characters/paint_faces.py` and run it. Then add its `M` and `F` lines at the end of `faces_db.txt`, and its name in every language (see *Name* below).

Faces also have shape keys, which must be created in Blender.


## Modelling rules
- **Name it `C3_<Name>`.** `export_characters.py` only exports meshes whose name starts with `C3_`.
- **At most one material**, used only to preview the colours in Blender. The export leaves it out: the builders give every part its own material at runtime. The only exception is hats (see below).
- **Apply all transforms.** Position, rotation and scale must be zero/zero/one: Object Mode → `Ctrl + A` → All Transforms.
- **Parent to `CharacterArmature`** with an Armature modifier, and weight every vertex. `fill_unweighted.py` weights any vertex you added by hand from its nearest weighted neighbour.
- **At most 4 bones per vertex** ("Limit Total" in Blender), with weights that add up to 1 ("Normalize All"). Unity keeps only the strongest 4, and fewer on the Very Low quality level.
- **Build one connected surface.** Every block starts on the polygon where its neighbour ends, sharing its vertices, with no face between them. No edge may belong to a single face, except around the joints with other models. At a joint, put the shared polygon on the bone's pivot and weight it half to each bone. Hair, ears and horns may be separate boxes that overlap.
- **Models must share the vertices of their joints** (neck: 4, hips: 6, each ankle: 4), with the same positions and weights in both models. The easiest way is to start from a copy of the model you are replacing and never move or re-weight those vertices. They are listed in `DevScripts/Characters/README.md`, and `check_characters.py` checks them, and the open edges, on the generated models.
- **Never leave two faces on the same plane**, or they flicker. Make one of the boxes slightly bigger. `check_characters.py` finds these faces.
- **Clothing replaces a body part.** A top replaces `C3_Torso`, pants replace `C3_Legs`, boots replace `C3_Feet`, so each clothing model must include any skin it leaves bare and end on the same rings as the part it replaces. Paint visible skin red in its texture.
- **The hands are part of `C3_Torso`.** Every top must include both hands (start from a copy of `C3_Torso` or `C3_Top_Gloves`), and gloves are tops too. In first person the arms are the top, hands included.
- **Male and female use the same mesh.** Each model has one db line per sex, and both can point at the same object. Body shape comes from the `Shape*` bones, not from separate meshes. The exception is the [clothes of a skill](#clothes-of-a-skill), which have one cut for each.

### Hats
A hat's last submesh is its **hairline**: a 4-vertex plane, and the last 4 vertices of the mesh. In Unity, every hair vertex on the plane's normal side gets pushed back onto the plane, so hair settles under the hat. The plane is removed after that.
- Give hats exactly **two material slots** in Blender, used only to split the mesh: the hat in the first, the hairline plane in the second. Their names and settings don't matter, since materials aren't imported.
- Sort the faces so the hairline is last: Edit Mode → select all → Mesh → Sort Elements → By Material.

### Armature and animation
- Every model must be exported with the armature in the **same Rest Pose**. Parts are stitched into one mesh at runtime and their bones are matched to `CharacterArmature` **by name** (see `CharacterSkeleton`). A different bind pose for the same bone makes parts drift apart when that joint bends.
- Any change to the armature, even to its Rest Pose, means re-exporting the animations and rebuilding the controllers (see below).
- **Animations are actions in `Characters.blend`**, keyed on `CharacterArmature`. Every action is exported as a take named `CharacterArmature|<action>`, and **Editor Tools → Animations → Build Controllers** copies the takes listed in `Resources/Animations/<Controller>/<Controller>.json` into `Resources/AnimationClips/` (see `SOPs/add_new_animation_set.md`). To add an animation, create the action in Blender (with a fake user, so it is saved even when no object uses it), export, list it in the JSON and rebuild the controllers.


## Exporting
1. Close the `.blend` in Blender.
2. From the repository root, run:
   ```
   "C:\Program Files\Blender Foundation\Blender 5.1\blender.exe" -b Assets/BlenderFiles/Characters.blend --python DevScripts/Characters/export_characters.py
   ```
   It writes `Assets/Resources/CharacterModels/Characters.fbx` with the armature, the meshes and every action as a take: Z Forward, Apply Unit, Use Space Transform and Apply Transform on, modifiers not applied, animations baked on every frame without key reduction. It never changes the `.blend`. Run `check_characters.py` the same way first: it checks the weights, UVs, flickering faces, masks and db files, and should end with `RESULT: OK`.

   If you export from Blender's window instead, set **Bake Animation → Simplify to 0**. Its default (1) drops the small changes between frames, so in slow clips like `Idle` the feet no longer stay planted and the whole character slides over the ground.
3. If animations changed, run **Editor Tools → Animations → Build Controllers** in Unity.
4. In Unity, run **Editor Tools → Characters → Validate Models**. It reports:
   - Bones that don't exist in `CharacterArmature`
   - Bones whose bind pose differs between models (re-export the reported model with the shared Rest Pose)
   - Bind poses that don't match the armature's Rest Pose in the file
   - Vertices without weights, or with weights that don't add up to 1
   - Textures that aren't 128×128

**Never turn on "Weld Vertices"** in Unity: it merges vertices that follow different bones. `CharacterImportSettings` already keeps it off.


## Registering models in the db files
Every model must be registered in its db file in `Assets/Resources/CharacterModels/`. Columns are separated by a **tab**, lines end with **CRLF**, and lines starting with `#` are comments. The **order of the lines is the model's code** saved in character files, so never reorder or remove lines: append new models at the end. A code saved in a character file that no longer exists falls back to the slot's first entry.

| File | Columns |
|------|---------|
| `clothes_db.txt`, `legs_db.txt`, `boots_db.txt` | `Name	Blender_obj_name	Sex	Texture	DoubleSided	Skill` |
| `essentials_db.txt`, `faces_db.txt` | `Name	Blender_obj_name	Sex	Texture	DoubleSided` |
| `addons_db.txt` | `Name	Blender_obj_name	Sex	Texture	Primary	Secondary	DoubleSided` |
| `hair_db.txt` | `Name	Blender_obj_name	Sex	Texture	HasModel	DoubleSided` |
| `hats_db.txt` | `Name	Blender_obj_name	Sex	Texture	CoverHair	HasModel	DoubleSided	Skill` |

- **Blender_obj_name**: the object's name in `Characters.fbx`, or `-` for an entry without a model.
- **Sex**: `M` or `F`. Each model has one line per sex.
- **Texture**: the texture's file name in `CharacterModels/Textures`, without `.png`, or `-` for an entry without a model. Unclothed body parts use `C3_Skin`.
- **HasModel**: `Y` if the model is drawn, `N` for empty entries such as "No Hair" or "No Hat".
- **CoverHair**: `N` doesn't hide the hair. `Y` hides it completely. `P` hides it partially, so the hair triggers its shape keys.
- **Primary**, **Secondary** (addons only): addons have no colour pickers, so these fix the colour that the texture's G (Primary) and B (Secondary) take, as an sRGB hex colour such as `111111`. `-` uses the skin colour. For a part in one fixed colour, paint its mask green and set Primary: the Dragonling horns use `C3_Horns` with Primary `111111`. A fixed colour can't be painted into the mask itself, because the masks are linear textures.
- **DoubleSided**: `Y` renders the model's back faces. Use it on thin, single-plane geometry such as skirts and capes. Models made of closed boxes, hair included, don't need it.
- **Skill** (clothes, legs, boots and hats): `-` for everyone, or the `SkillType` that gives the model, such as `MINING`. See [Clothes of a skill](#clothes-of-a-skill).

`essentials_db.txt` holds the parts every character always has (`Base_Head`; the hands are part of the torso), and `addons_db.txt` holds the race parts: the human, elven and orcish ears and the dragonling horns.

Character creation needs nothing else: it takes the model's picture by itself, and shows a color button only for the channels (G and B) that the texture uses. See [Character_Creation.md](../Game%20Details/Character_Creation.md).

A line with the wrong number of columns, an invalid `Y`/`N` value, an invalid addon colour, a skill that doesn't exist, or `-` on a drawn model throws an error when loading. The error names the file and line.

## Clothes of a skill
A skill can give clothes that only its characters wear. Character creation always shows them, dimmed and with the skill's icon, and lets the player put them on once the skill is the Main or the Secondary one. Mining is the first, with two looks.

- **Each skill has 2 looks, and each look has a top, legs, boots and a hat**, in a male and a female cut: 16 models. The parts are chosen one by one, so any of them can be mixed.
- **Keep them plain**: cloth, leather, stitching, patches and belts. No metal trim, embroidery or ornaments.
- **Both cuts have the same Name**, one on an `M` line and the other on an `F` line. Changing gender then changes the cut. `check_characters.py` reports clothes of a skill that only one gender has.
- **The Server doesn't check them.** It stores the appearance that the Client sends.

To add the clothes of another skill:
1. Create `DevScripts/Characters/class_clothes/<skill>.py`, starting from a copy of `mining.py`. `build_characters.py` finds it by itself. `_garments.py` has the cuts every skill can use: shirts, sleeves, belts, straps, trousers, skirts and boots.
2. Name the models `C3_<Top|Legs|Boots|Hat>_<Skill>_<Look>_<M|F>`, and their textures the same.
3. Add their lines at the end of the four db files, with the skill in the last column, and their names in `models.json` (see below).
4. Run `build_characters.py -- --overwrite`, `check_characters.py` and `export_characters.py`. `check_characters.py -- --only class --renders <folder>` takes pictures of every look standing, running and mining, mixed with the other clothes, and with its hat on every head.

Nothing in the code changes.

## Translating the name (Optional)

A model's **Name** is its English name and also its ID, so it must never change once characters have used it. Character creation shows it translated when `Assets/Resources/Localization/<code>/models.json` has the key `model.<type>.<name>.name`, where `<type>` is `clothes`, `legs`, `footgear`, `headgear`, `hair` or `face`, and `<name>` is the Name in lowercase with words joined by `_` and other characters dropped. For example, `<No Top>` in `clothes_db.txt` is `model.clothes.no_top.name`, and `Short Side Part` in `hair_db.txt` is `model.hair.short_side_part.name`. One key serves both sexes.

Without a translation the English Name is shown. `python DevScripts/Localization/localization_check.py` lists the missing ones with the exact keys. See `SOPs/add_new_language.md`.
