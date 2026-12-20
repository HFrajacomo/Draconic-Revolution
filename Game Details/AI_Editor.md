# AI Editor

The AI Editor is a browser tool to view, create and edit everything the Entity AI pipeline reads from JSON:
- entity definitions (`Resources/Entities/`);
- spawn tables (`Resources/Spawning/Tables/`);
- the spawning settings (`Resources/Spawning/SPAWNING.json`);
- attacks (`Resources/Combat/Attacks/`), the factions (`Resources/Combat/FACTIONS.json`) and the combat settings (`Resources/Combat/COMBAT.json`);
- a library of presets: copies of any element (a body, a terrain vision, a perception, a brain, a state, a rule, a spawn rule, a condition…) that can be inserted into other files.

It lives in [DevScripts/AIEditor/](../DevScripts/AIEditor/) and needs only Python 3 (standard library). Nothing of it is part of the game or the builds.

See [Entity_AI.md](Entity_AI.md), [Entity_Spawning.md](Entity_Spawning.md) and [Combat.md](Combat.md) for what the files mean.

## Running it

Run `DevScripts/AIEditor/run_ai_editor.bat`, or `python DevScripts/AIEditor/ai_editor.py`. It serves the editor on `http://127.0.0.1:8765/` and opens the browser. `--port <n>` picks another port, and `--no-browser` doesn't open one. Ctrl+C stops it.

The server only listens on this computer. It works with Unity open or closed: Unity notices changed JSON files when it regains focus, and creates the `.meta` files of new ones.

## Using it

- **Sidebar:** every document by type, with **+ New**, and the preset library. *unlisted* marks a file that isn't in its list file (the game doesn't load it: saving adds it), and *no file* marks a listed name without a file.
- **Tabs:** *General* holds the simple fields and the file's header comment. Each object, element or list of the document has its own tab (for an entity: `stats`, `body`, `terrainVision`, `movement`, `pathing`, `perception`, `brain`, `model`). *Raw JSON* shows the file exactly as it will be saved, and can be edited and applied.
- **Fields:** each row has its value and its comment. Hovering a name shows its description. Optional keys show *not set* with a **Set** button, and **Unset** leaves them out of the file again. Elements with a `"type"` have a type picker: its menu lists every type of the kind with its description (the `[AIDoc]` of its class) under its name, marks actions as *durative* or *instant*, and has a filter box. Changing the type keeps the values of the fields both types share. Color fields have a color picker next to their `#RRGGBB` text. Lists have ▲▼ to reorder, ⧉ to duplicate, ✕ to delete and **+ Add…**.
- **Names:** fields that name something offer the possible names: states, perceptions, stances and expressions of the open entity, and voxels, biomes, MOBs, resource paths and animator states of the project.
- **Presets:** ★ saves a copy of an element in the library. The **★ preset…** menus insert a copy where an element of that kind goes. A preset is a copy: editing it later doesn't change the files it was inserted into.
- **Brain graph:** an entity whose brain is a `StateMachine` shows its Brain tab as a graph, with an inspector on the right (**List** switches to the form, **Graph** back).
  - **Reading it:** states are boxes with their action, stance and face; ▶ marks the `initialState` (or a parent's `initialChild`); `+N` counts rules that stay in the state (hover for them). Parents are dashed boxes around their children. Every rule with a `goto` is an arrow labelled with its trigger (and its action); arrows between the same two states curve apart, a `goto` to its own state loops, and a `goto` to a missing state is a red stub. *Any state* appears once `anyState` has rules. States and arrows with issues are outlined in red or yellow.
  - **Moving around:** drag the background to pan, the wheel zooms, **Fit** shows everything. Dragging a state moves it with its children.
  - **Editing:** clicking a state or an arrow opens its form in the inspector; clicking the background shows the brain's own fields. **+ State** or a double-click on the canvas adds a state. Renaming (the name box at the top of the inspector) also renames every `goto`, `parent`, `initialChild` and `initialState` that names it. Delete (key, inspector or right-click) lists what it changes first: rules that go to the state are removed, its children move to its parent, and an `initialState` or `initialChild` naming it is cleared.
  - **Connecting:** drag the ● on a state's edge onto a state to add a rule that goes there (from *Any state*, an `anyState` rule), then pick its trigger in the inspector: it starts with the first trigger type. Drag an arrow's head onto another state to change its `goto`.
  - **Nesting:** drop a state onto another to make it its child, drag it out of its parent's box to take it out. Drops that would make a loop are refused. Right-click: set as initial, rename, duplicate, save as preset, take out of the parent, delete.
  - **Positions:** laid out automatically the first time (columns follow the arrows from the initial state), then kept as you drag them in `layouts/EntityDefinition/<entity>.json`. **Re-layout** lays everything out again. A new entity keeps its positions until its first save, and renaming an entity moves its layout file.
- **Noise map:** spawn tables have a *Noise map* tab (read-only on the spawning settings, with a layer and category picker).
  - **Chart:** the danger × wildness square of the table's layer and category, coloured by the table each point gets (highest priority box containing it, else the nearest box: hatched). Every table's boxes are outlined and labelled; the open table's are solid and can be dragged, or resized by their squares (snapped to 0.01), which writes their `danger` and `wildness`. The list under it edits priorities, deletes boxes and has **+ Box**.
  - **World preview:** the regions around 0,0 for a seed (remembered by the browser), coloured by their table, with each table's share in the legend. Hovering a region shows its coordinates, blocks, noise values and table, as `SpawnInfo` reports them in game. Drag to pan, the wheel or ＋/－ to zoom.
  - The unsaved values of the open table are used, with the other tables as they are on disk.
- **Checks:** the right panel lists errors and warnings as you type. Clicking one opens its tab and card (in the brain graph, it selects the state or rule). They mirror the loaders' own checks (`PostDeserialize`), but the game has the last word: check Unity's console after loading.
- **Unsaved changes:** opening another document or preset never discards anything. A document left with unsaved changes stays open in memory with a yellow ● next to its name in the sidebar, and clicking it brings it back as you left it (same tab, same graph selection). New documents that were never saved are listed in their section with a *new* badge. Only closing or reloading the page loses them, and the browser asks first.
- **Saving:** Save (or Ctrl+S) writes the file and, for a new document, appends it to its list file. Saving with errors asks first. Renaming a document renames its file, its `.meta` and its line in the list (an entity keeps its line, so its ID). Other files that name it (spawn tables, presets) aren't changed.
- **Deleting:** spawn tables and presets can be deleted. Entities can't: `ENTITY_LIST.txt` is append only, because an entity's position in it is its ID, saved in worlds.
- **Import and Export:** Export downloads the file as it would be saved. Import opens a JSON file (an entity, a spawn table, the spawning settings or an exported preset) as an unsaved document.
- **Backups:** the previous version of every file the editor overwrites or deletes is copied to `DevScripts/AIEditor/.backups/` (git-ignored).

## Comments and formatting

Files keep the project format: a `/* */` header, 4-space indentation, a `//` comment on every field aligned to a column, blank lines between sections, and short objects and lists on one line.

`jsonc.py` reads a file into its values plus metadata: the comments, their columns, blank lines, which objects were on one line, and the exact text of numbers. It writes the file back from them, so a file the editor opens and saves unchanged is byte-identical. Run `python DevScripts/AIEditor/roundtrip_check.py` to check this on every entity, spawn table, `SPAWNING.json` and preset.

New fields get their `[AIDoc]` description as their comment, and every comment can be edited in the editor.

## The schema: how the editor knows the AI types

The editor builds its forms from `DevScripts/AIEditor/schema/ai_schema.json`, which Unity exports by reflection. The file is committed, so the editor works without opening Unity.

[AISchemaExporter](../Assets/Scripts/EditorTools/AISchemaExporter.cs) (Editor only) runs after every compile, but only exports when AI code changed:
1. It lists the `.cs` files of `Assets/Scripts/AI/` and `Assets/Scripts/Combat/`, plus `AITypeRegistry.cs` and `AITypeTable.cs`, and compares their newest write time and count with the ones stored in the schema (about 1 to 3 ms).
2. If they changed, it hashes the files' contents (SHA-1) and only rewrites the schema when the hash changed.

**Editor Tools > AI Editor > Export Schema** forces an export.

The schema holds:
- the **documents**: classes with `[AIDocument]`, their folder and list file;
- the **kinds**: every table of `AITypeRegistry`, with its type names and classes (and, for actions, whether they're durative);
- the **classes**: every field read from JSON, with its key, type, default, description and markers.

The editor's server hashes the AI scripts the same way. When they changed since the last export (Unity hasn't compiled yet), the editor shows a banner, and with no schema at all only the Raw JSON tab works.

### Attributes

The schema comes from the C# classes and these attributes ([Assets/Scripts/AI/Schema/](../Assets/Scripts/AI/Schema/)). They're metadata only: they cost nothing at runtime.

| Attribute | On | Meaning |
|---|---|---|
| `[AIDoc("…")]` | Classes and JSON fields | The description shown in the editor and written as the default comment |
| `[AIChild]` / `[AIChild("kind")]` | Hand-parsed `[NonSerialized]` fields | A field read by hand from the JSON: an element (or list) of a kind of `AITypeRegistry` (`"action"`, `"trigger"`…), or of the field's own class without a kind (`StateDef[]`, `TriggerRule[]`…) |
| `[AIRef("KIND")]` | `string` and `string[]` fields | A name of something: `STATE`, `PERCEPTION`, `STANCE`, `EXPRESSION` (in the same entity), `VOXEL`, `BIOME`, `ENTITY`, `MOB`, `ATTACK` (`ATTACK_LIST.txt`), `FACTION` (`FACTIONS.json`), `RESOURCE`, `ANIMATION_SET`, `ANIMATOR_STATE` |
| `[AIEnum(typeof(E))]` / `[AIEnum("A", "B")]` | `string` and `string[]` fields | One of these names (fields the code reads with `Enum.TryParse`) |
| `[AIOptional]` | Fields | The key may be left out of the file |
| `[AIColor]` | `string` fields | A `#RRGGBB` color: the editor shows a color picker next to the text |
| `[AIDocument(title, path, listFile, appendOnly)]` | Root classes | A kind of file: `path` is a folder (ending in `/`) or one file under Resources |

Polymorphic classes are listed in the tables of [AITypeRegistry](../Assets/Scripts/Loading/Helper/AITypeRegistry.cs) ([AITypeTable](../Assets/Scripts/Loading/Helper/AITypeTable.cs)): `Add<T>("Name")`, plus the extra keys the class reads by hand. The `"type"` field of the base class picks the class, so the editor writes it from the type picker.

The exporter logs a warning for every class or JSON field without `[AIDoc]`, and for a field of a kind's base type without `[AIChild("kind")]`.

### Adding a new AI type

1. Write the class (see [SOPs/add_new_entity.md](../SOPs/add_new_entity.md#step-3-adding-a-component-in-c)) and `Add<T>` it to its table in `AITypeRegistry`.
2. Give the class and each JSON field an `[AIDoc]`. Mark hand-read children with `[AIChild]`, names with `[AIRef]`, enum strings with `[AIEnum]`, `#RRGGBB` strings with `[AIColor]` and keys that may be left out with `[AIOptional]`.
3. If its loader rejects some values, add the same check to [web/validate.js](../DevScripts/AIEditor/web/validate.js).
4. Let Unity compile: the schema is exported, and the type appears in the editor after a reload.

A new kind (a new base class) is a new `AITypeTable` added to `AITypeRegistry.KINDS`. A new kind of file is a class with `[AIDocument]`.

## Files

| File | Role |
|---|---|
| `ai_editor.py` | The local server: the API, writes, list files, backups, references |
| `jsonc.py` | Comment-keeping JSON reader and writer |
| `roundtrip_check.py` | Checks that reading and writing every file changes nothing |
| `run_ai_editor.bat` | Starts the server |
| `schema/ai_schema.json` | Exported by Unity (committed) |
| `presets/<slot>/<name>.json` | The preset library (committed). A slot is `kind_<kind>` or `class_<class>` |
| `layouts/` | Editor-only layout data, such as graph positions (committed). Game files never hold UI data |
| `web/` | The page: `app.js` (sidebar, tabs, saving), `forms.js` (forms from the schema), `graph.js` (the brain graph), `noisemap.js` (the noise map tab), `spawnnoise.js` (region noise), `schema.js`, `model.js` (comment metadata), `validate.js` (checks), `api.js`, `style.css` |

`web/spawnnoise.js` is a copy of `SpawnRegions.cs` (`Lattice`, `ValueNoise`, `GetNoise`, `Select`) in JavaScript, with the same 32-bit integer and single-precision float steps, so the preview matches the game. **Change it whenever `SpawnRegions.cs` changes.** A value that lands within about 1e-7 of a box edge could still pick the other table in game.

The server only writes the document files the schema lists (under `Resources/Entities/`, `Resources/Spawning/` and `Resources/Combat/`) and the editor's own folders, and every change needs a header the page sends, so other websites can't use it.

## Roadmap

- **Phase A (done):** schema export, the server, forms for every document and preset, import and export, comments, checks.
- **Phase B (done):** the brain graph (states as nodes, rules as arrows; creating, renaming, deleting, connecting and nesting states), and the spawn tables' noise map (chart and world preview).
