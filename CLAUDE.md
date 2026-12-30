# Draconic Revolution — Project Guidelines

## What the Project Is

Draconic Revolution is a procedurally generated, voxel-based late-medieval **action RPG** made in Unity. It supports singleplayer, LAN and dedicated-server multiplayer. It is a digital adaptation of a homebrew tabletop RPG system created in 2016. The project lead is Henrique Frajacomo, who works with volunteers. See [README.md](../README.md) for the full vision, lore and progress table.

Core design pillars (respect these when proposing features):
- **No levels, only skills**: 21 skills (Alchemy, Combat, Sorcery, Smithing, Thievery, etc.), each going from 1 to 100. Some skills have subclasses. All skills are always unlocked. Attributes (Strength, Precision, Vitality, Evasion, Magic, Charisma) come from skill levels. The player is never locked into a build.
- **Two gamemodes**: Sandbox, which is fully procedural and whose completion marks the end of Beta, and Campaign, a partially preset world with authored cities, NPCs and quests.
- **World**: 4 vertical depth layers stacked as chunks: Surface, Underground, Hells and Core. Chunks are 16×256×16, and the world is fully destructible and buildable. Biomes exist on each layer and drive structures and post-FX.
- **Feel**: real-time action combat with 1st/3rd person and a battle hotbar, plus exploration and a "chill" life-sim (farming, crafting, trade).
- **Art**: 32×32 pixel-art voxels with normal maps, low-poly models, a semi-cartoonish but desaturated look, vibrant magic and biome color correction. HDRP.
- **Audio**: custom audio engine with 2D/3D layers, dynamic music intensity per biome and runtime reverb-zone generation. Music features "Bard" NPCs.
- **Roadmap**: Alpha (current: core engine, inventory, combat/animation, UI, basic AI) → Beta (all 21 skills, cities, dungeons, stores, quests) → Release (Draconic Revolution campaign).

Team values: favor the *best* solution over the fastest one. There are no hard deadlines and no half-solutions. Remake systems when a better approach is found.

## Tech Stack

- Unity **6000.6.11f1** (Unity 6.6) with the **HDRP** render pipeline (`com.unity.render-pipelines.high-definition` 17.6.0). HDRP's shader config is an embedded package (`LocalPackages/com.unity.render-pipelines.high-definition-config`) whose only customization is `FPTLMaxLightCount = Higher` (127 lights per tile, used by `RealtimeLightHandler`); keep its version in step with HDRP when upgrading Unity.
- Burst plus Jobs/`NativeArray` for chunk meshing, lighting and world generation. Also used: Input System, Animation Rigging, AI Navigation and UI Toolkit.
- Networking is **custom raw TCP sockets** (`System.Net.Sockets`), not Netcode/Mirror. Even singleplayer runs a local server process.
- See [Packages/manifest.json](../Packages/manifest.json) for dependencies.

## Architecture

All gameplay code is in [Assets/Scripts/](../Assets/Scripts/), organized by domain folder (AI, Animation, Audio, Blocks, Character, Inventory, Items, Networking, Persist, Player, Rendering, UI, VFX, WorldGeneration, etc.). There are **no asmdefs** and **no namespaces**: everything is in the global namespace.

- **Boot flow**: the `Loader` scene runs [GameLoader.cs](../Assets/Scripts/Loading/GameLoader.cs). It instantiates every `*Loader` ([BaseLoader](../Assets/Scripts/Loading/BaseLoader.cs) subclasses: Shader, Item, Voxel, Audio, Structure, Ambient, WorldGeneration, Biome, Animation, Inventory, Action) and runs `Load()` and then `RunPostDeserializationRoutine()`. After that it opens `Menu` (client) or `Server` (when build index 1 is the Server scene). The scenes are `Loader`, `Menu`, `Game`, `Client`, `Server` and `Testing`.
- **Client/Server split**: `World.isClient` and the `isClient` flags passed to loaders gate client-only work such as rendering and audio. [Server.cs](../Assets/Scripts/Networking/Server.cs) owns authoritative state. [Client.cs](../Assets/Scripts/Networking/Client.cs) talks to it with [NetMessage](../Assets/Scripts/Networking/NetMessage.cs) packets (a `NetCode` byte header, framed by a 4-byte length prefix) over a [NetConnection](../Assets/Scripts/Networking/NetConnection.cs), and [NetDecoder.cs](../Assets/Scripts/Networking/NetDecoder.cs). Sends are queued and written once per frame (`LateUpdate`), and received frames are pooled arrays that can be bigger than the message, so handlers must use the message size and not `data.Length`. Client and Server are always built together, so message layouts can change freely, but `NetDecoder` methods used by `Persist/` must keep their byte layout. Any new gameplay state change usually needs a `NetCode`, server handling and client handling. Server CLI args are `-Local` and `-World <name>`, and dedicated servers read `server.cfg`. See [Game Details/Networking.md](../Game%20Details/Networking.md).
- **Chunks**: [ChunkLoader.cs](../Assets/Scripts/ChunkLoader.cs) (client) and `ChunkLoader_Server.cs` (server), plus `Rendering/Core/Chunk.cs`, `ChunkRenderer.cs` and Burst jobs in `Rendering/Burst/`. Block updates go through `BUDScheduler`/`BUDSignal`.
- **Persistence**: region files, defragmentation and character/inventory/entity files are in `Assets/Scripts/Persist/`.
- **Data-driven content**: blocks, objects, items, actions, structures, battle styles and inventories are JSON plus assets under [Assets/Resources/](../Assets/Resources/). They are deserialized at load time, and their behaviour is defined by C# behaviour classes (for example `Blocks/VoxelBehaviour/`, `Items/ItemBehaviour/` and `EntityAction/EntityActionBehaviour/`).
- **Client Build**: is done by changing the order of scenes in Unity's Build Settings, ensuring that the `Loader` scene is first, followed by `Menu`, `Game`, `Blank`. The `Server` and `Testing` scenes are not included in the client build.
- **Server Build**: is done by changing the order of scenes in Unity's Build Settings, ensuring that the `Loader` scene is first, followed by `Server`. The `Menu`, `Game`, `Client` and `Testing` scenes are not included in the server build. After a build whose scenes are exactly `Loader` and `Server`, the Editor script `Assets/Scripts/Editor/ServerBuildRenamer.cs` renames the output (`Draconic Revolution.exe`, `_Data`, ...) to `Server.exe`, `Server_Data`, ..., which is what the client starts. `fix_server.bat` is no longer needed. Right before that, `ServerBuildDebloater.cs` (same folder) removes what only a client uses from the build, like all the audio: add new paths to its `UNUSED_PATHS`.
- **Fonts**: [GameFonts.cs](../Assets/Scripts/UI/GameFonts.cs) is the one place that sets the game's fonts: Title (Jacquard 24) and Body (Jersey 15), both SIL OFL fonts in `Assets/Resources/Fonts/<Font>/` next to their `OFL.txt`. Text built in code asks `GameFonts.Title()`/`Body()` for its font. A new scene text gets its font (Title or Body TMP font asset) set by hand in the scene. Both fonts are scaled to look as big as the fonts they replaced, so font sizes keep their meaning.
- **Localization**: every text the player reads has a key, translated in `Assets/Resources/Localization/<code>/*.json` (en, pt-BR, es, de, pl) and picked in Options > Game > Language ([Localization.cs](../Assets/Scripts/Localization/Localization.cs), Client only). Code writes `Localization.Get("key")`/`Format("key", value)` instead of English literals, and fixed scene texts get a `LocalizedText` with their key. Code must never compare a label's text: use the object's name or an index. A new player-facing text needs its key in every language (`SOPs/add_new_language.md`), checked by `DevScripts/Localization/localization_check.py`.
- **ChunkLoader and ChunkLoader_Server classes**: although no main classes are contained in a Unity Project, these classes are responsible for managing the game session of the client and server respectively, handling chunk loading, unloading, and updates. They are also responsible for holding a reference to every other MonoBehaviour that is part of the game session.


Deep-dive technical docs (read them before changing these systems):
- [Game Details/Chunk_Renderer.md](../Game%20Details/Chunk_Renderer.md), which also covers `ChunkVisibility`, which stops drawing the chunks that can't be seen through open space (`ChunkCulling` console command). A new renderer that belongs to a chunk must follow `Chunk.SetSight`
- [Game Details/Voxel_Lighting.md](../Game%20Details/Voxel_Lighting.md)
- [Game Details/World_Generation.md](../Game%20Details/World_Generation.md)
- [Game Details/Block_Updates.md](../Game%20Details/Block_Updates.md)
- [Game Details/World_Save.md](../Game%20Details/World_Save.md)
- [Game Details/Networking.md](../Game%20Details/Networking.md)
- [Game Details/Optimization.md](../Game%20Details/Optimization.md), which covers Burst, unsafe NativeTools and IL2CPP
- [Game Details/Dynamic_Reverb.md](../Game%20Details/Dynamic_Reverb.md), which covers the voxel acoustic probe that drives the listener's `AudioReverbZone`. Tune it in `Resources/Audio/DYNAMIC_REVERB.json`
- [Game Details/Voxel_Sounds.md](../Game%20Details/Voxel_Sounds.md), which covers the sounds of walking on, hitting, breaking and placing voxels: the `soundProfile` of every voxel JSON, the profiles (`Resources/Audio/VOXEL_SOUND_PROFILES.json`), the pooled `VoxelSoundPlayer` and `FootstepHandler`. A new voxel needs a `soundProfile`
- [Game Details/Combat_Sounds.md](../Game%20Details/Combat_Sounds.md), which covers the swing and hit sounds of attacks, and the sounds of drawing and putting away weapons: `Resources/Audio/COMBAT_SOUNDS.json` (sounds and volumes per attack and per style), the `AN_SwingSoundBehaviour` and `AN_SheatheSoundBehaviour` animation events, monster model `swingSounds`, `idleSounds`, `hurtSounds` and `deathSounds` (`MobSoundPlayer`), `ATTACKHIT`, `PLAYERHURT`, `CombatSoundPlayer` and the `SoundPool` it shares with voxel sounds. A new attack or style is silent until it has an entry there
- [Game Details/Item_Sounds.md](../Game%20Details/Item_Sounds.md), which covers the sound of dropped items being picked up: `Resources/Audio/ITEM_SOUNDS.json`, `ITEMPICKUP` (`DroppedItemAI.SendPickup`, which any entity that takes items must call) and `ItemSoundPlayer`
- [Game Details/UI_Sounds.md](../Game%20Details/UI_Sounds.md), which covers the click sounds of the Menu scene and its music (`MenuMusic`): `Resources/Audio/UI_SOUNDS.json` (`ui_confirm`, `ui_back`, the object names in `backButtons` and `menuMusic`) and `UIClickSound`, which `MenuManager` adds to every toggle and every button with a click event (buttons whose action comes from `onClick.AddListener` need `UIClickSound.AddTo`)
- [Game Details/Ambient_Sounds.md](../Game%20Details/Ambient_Sounds.md), which covers the client-only loops around the player (cave, rain, underwater, wind, and lava, leaves, seawater and water, which follow Anchors): `AmbientSoundHandler`, `AmbientSoundChannel`, the `AMBIENCE_CLIP`/`AMBIENCE_3D` usecases and their settings (`Resources/Audio/AMBIENT_SOUNDS.json`). A new block that caves are made of must be added to its `naturalBlocks`, and a new type of leaves needs an Anchor in its `leaves` section
- [Game Details/Journal_UI.md](../Game%20Details/Journal_UI.md), which covers the inventory screen, drawn as a journal: the Inventory and Character sections and their keys (I and C), `JournalUI` and its pages, `PlayerInventoryManager.ShowSection`/`SortBag`/`CreateSlot`, the placeholder art with its sizes and style rules, how `DevScripts/Art/ui_grain.py` paints it with the grain of the blocks from the flat shapes in `DevScripts/Art/ui_flat/` (what is drawn straight over a picture it paints is lost when it runs), and the UI themes (`UITheme`, `Resources/UI/Themes/`) that dress it and the hotbars. Every new UI takes its pictures and colors from `UITheme`, never its own. The game has no carry weight, and a section only gets a tab when its system exists
- [Game Details/Menu_Stages.md](../Game%20Details/Menu_Stages.md), which covers the blocks shown behind menus, like the ruined wall of Character Creation and the land of the Main Menu: stage files (`Resources/UI/Stages/`), `MenuStageHandler`, `MenuStage`, the `stage` field of every `Menu`, the copy of the Game scene's sky they're under (`MenuStageSkybox`, which must write every value `AmbientHandler` drives; `SkyLights` draws the sun of both and the moon of the game, as stages have none), and `IChunkProvider`, which lets the chunk pipeline build chunks without a `ChunkLoader`
- [Game Details/Main_Menu.md](../Game%20Details/Main_Menu.md), which covers the Main Menu: `InitialMenu` and its bookmarks, built in code, the stage of the biome the player last left (every biome needs one, see `SOPs/add_new_menu_stage.md`) and `LastSession` (`last_session.json`), which remembers that biome and the character
- [Game Details/Journal_Menus.md](../Game%20Details/Journal_Menus.md), which covers the menus without a stage (Select World, Multiplayer, Create, Rename, Reset, Defragment and Delete World, and Options), drawn as the open or closed journal: the tabs and groups of Options, its rows (`UI/Options/`), descriptions and usage bars (`Resources/UI/OPTIONS_USAGE.json`), what Select World says about a world (`WorldInfo`), `JournalShell`, the frame they share with Character Creation, `JournalProgressBar`, and `JournalMenu`, `WorldMenu` and `ConfirmWorldMenu`, whose pages are built in code (the scene only has empty canvases)
- [Game Details/Character_Creation.md](../Game%20Details/Character_Creation.md), which covers the three steps of Character Creation, drawn as the journal: `CharacterCreationStep` and its pages built in code (the scene only has empty canvases), `CreationShell` (tabs, Back, Next and what is missing), `CreationOption`, `CharacterLook`, the pictures of the models (`CharacterPictures`) and which color buttons show
- [Game Details/Controls.md](../Game%20Details/Controls.md), which covers the keys of the player's actions and Options > Controls: `KEYBINDS.json` (actions and default keys), `KeyBinds` and `controls.cfg`, key names in every keyboard layout, held actions, and adding an action. A new key of the player goes there, never fixed in code
- [Game Details/Game_Menu.md](../Game%20Details/Game_Menu.md), which covers what Esc opens inside a world (Settings and Quit, without pausing): `GameMenu`, what the Close key does in each case, and `GameSettingsApplier`, which applies saved settings to the running world. A new setting that is only read when a world opens, or a new UI of the Game scene that uses the theme or the language, must be refreshed there
- [Game Details/Color_Picker.md](../Game%20Details/Color_Picker.md), which covers the color picker of Character Creation: `ColorPicker` (`Open`/`Close`, usable by any menu), the color formats it copies and pastes (`ColorText`), recent colors, and why skin only takes the race's tones
- [Game Details/Admin_Console.md](../Game%20Details/Admin_Console.md), which covers the Debug Mode console: log capture, the overlay, input blocking, forwarding of singleplayer Server logs and adding commands
- [Game Details/Localization.md](../Game%20Details/Localization.md), which covers translation tables, the `Localization` API, `LocalizedText`/`LocalizedDropdown` and the check and review scripts
- [Game Details/Entity_AI.md](../Game%20Details/Entity_AI.md), which covers the server entity pipeline: JSON entity definitions, the entity registry, sleeping entities, timers, the state machine brain, bodies, terrain vision and perception
- [Game Details/Entity_Spawning.md](../Game%20Details/Entity_Spawning.md), which covers natural spawning: regions and their spawn tables, border blending, spawn cells and caps, conditions and the server light estimate
- [Game Details/Slash_Trails.md](../Game%20Details/Slash_Trails.md), which covers the client-only slash trails of swings: profiles (`Resources/VFX/Trails/TRAIL_LIST.txt`), the `AN_SlashTrail*` battle style events, monster model `trails`, the lit ParticleLit material they use and `SeeTrailPoints`
- [Game Details/Wind_Streaks.md](../Game%20Details/Wind_Streaks.md), which covers the client-only lines of wind that sweep past the player outside, mostly in gusts: `WindStreakRenderer`, `WindStreak` and their settings (`Resources/VFX/WIND_STREAKS.json`)
- [Game Details/Graphics_Options.md](../Game%20Details/Graphics_Options.md), which covers the Video and Graphics tabs' options, and UI Theme: the display settings in `config.cfg` (window mode, resolution, VSync, FPS Limit, Brightness), the quality options and presets (`GraphicsQuality`, the quality volume of `GraphicsSettingsApplier.ApplyQuality`, the shadow distance rule), Render Scale (enlarged by FSR 1, through HDRP's dynamic resolution) and the Server's own frame cap
- [Game Details/First_Person_Overlay.md](../Game%20Details/First_Person_Overlay.md), which covers how the local player's first-person meshes are drawn by custom passes (`FirstPersonOverlay`) so Screen Space Reflections never see them: the `FP-Viewmodel` layer (14) every opaque first-person mesh must use, and why `HDRPAsset.asset` needs Lit Shader Mode = Both
- [Game Details/Combat.md](../Game%20Details/Combat.md), which covers the Server-resolved combat pipeline: attack files (deliveries, effects, damage terms), the staged `DamageResolver` (formulas plug in per stage), the layered `TargetResolver` and factions, poise and stagger, built-in monster death (fall, lie, sink: `AbstractAI.TickDeath`, the entity's `death` block), and `PLAYERATTACK`/`MOBANIM`/`PLAYERKNOCKBACK`
- [Game Details/AI_Editor.md](../Game%20Details/AI_Editor.md), which covers the browser AI Editor (`DevScripts/AIEditor/`) for entities, spawn tables, attacks, factions and presets, and its schema that Unity exports when AI or Combat code changes. Every new AI or combat type must be `Add<T>`ed to `AITypeRegistry` and get `[AIDoc]` on its class and JSON fields (plus `[AIChild]`/`[AIRef]`/`[AIEnum]`/`[AIOptional]` where they apply), and new loader checks go in `web/validate.js` too, so the editor stays current. `web/spawnnoise.js` is a JavaScript copy of `SpawnRegions.cs` for the editor's noise map: change both together

## Adding Content

Follow the SOPs in [SOPs/](../SOPs/): blocks, items, audio, animation sets, battle styles, character models, inventories, animated objects, biomes, ambient profiles, particle emitters, entities, spawn tables, attacks, languages, UI themes and menu stages. Content is **only imported if registered** in its list file:
- `Assets/Resources/Voxels/Blocks/BLOCK_LIST.txt`, plus `NORMAL_INTENSITY.txt`
- `Assets/Resources/Voxels/Objects/OBJECT_LIST.txt`
- `Assets/Resources/Items/ITEM_LIST.txt`
- `Assets/Resources/Actions/ACTION_LIST.txt`
- `Assets/Resources/Entities/ENTITY_LIST.txt` (append only: an entity's ID is its position in the list). Server entity definitions, see `SOPs/add_new_entity.md`
- `Assets/Resources/Spawning/Tables/SPAWN_TABLE_LIST.txt` (natural spawn tables; global settings in `Assets/Resources/Spawning/SPAWNING.json`), see `SOPs/add_new_spawn_table.md`
- `Assets/Resources/Combat/Attacks/ATTACK_LIST.txt` (attacks shared by monsters and battle styles; an attack's code is its line, sent in `PLAYERATTACK`; factions in `Assets/Resources/Combat/FACTIONS.json`, settings in `Assets/Resources/Combat/COMBAT.json`), see `SOPs/add_new_attack.md`
- `Assets/Resources/World Generation/Structures/Standalone/STRUCTURE_LIST.txt`, plus the structure groups in `Assets/Resources/World Generation/Structures/Group/STRUCTUREGROUPS.json`
- `Assets/Resources/World Generation/Biomes/BIOME_LIST.txt` (append only: a biome's code is its position in the list)
- `Assets/Resources/World Generation/Ambience/AMBIENT_LIST.txt`
- `Assets/Resources/Particles/Anchors/ANCHOR_LIST.txt` (block-driven Anchors, at most 32, used by particle emitters and ambient sounds) and `Assets/Resources/Particles/Emitters/EMITTER_LIST.txt` (ambient particle emitters that listen to Anchors). Client only, see `SOPs/add_new_particle_emitter.md`
- `Assets/Resources/VFX/Trails/TRAIL_LIST.txt` (slash trail looks of swings, used by battle style events and monster model `trails`). Client only, see `SOPs/add_new_slash_trail.md`
- `Assets/Resources/Localization/LANGUAGE_LIST.txt` (languages of Options > Game > Language, in its order; `en` is required). Client only, see `SOPs/add_new_language.md`
- `Assets/Resources/UI/Themes/THEME_LIST.txt` (looks of the UI, in the order of Options > Game > UI Theme; `wood` is required). Client only, see `SOPs/add_new_ui_theme.md`
- `Assets/Resources/UI/Stages/STAGE_LIST.txt` (sets of blocks shown behind menus). Client only, see `SOPs/add_new_menu_stage.md`

All world generation data is in commented JSON under `Assets/Resources/World Generation/`: one generation profile per layer in `Generation/` (terrain noises, splines, sea level, caves) plus the rock deposits (`ROCKS.json`) and the rock outcrops above the ground (`OUTCROPS.json`), one profile per biome in `Biomes/`, one ambient profile per ambience in `Ambience/`, and structures and structure groups in `Structures/`. Voxels are referenced by name. Tune terrain there, not in code.

Some SOPs reference older `Resources/Textures/...` paths. The list files above are the current locations.

## Code Style

Match the existing C# style (see [NetMessage.cs](../Assets/Scripts/Networking/NetMessage.cs)):
- Tabs for indentation, opening braces on the same line (`void Start(){`) and no space before `(` in `if(`/`foreach(`.
- PascalCase for types and methods, camelCase for fields, `UPPER_SNAKE` for `static readonly` constants. Explicit `this.` is common.
- Global namespace, with one primary type per file and the file named after it.
- Prefer allocation-free, Burst-friendly code in hot paths (chunk, lighting and world-gen), using `NativeArray` and structs.

## Build and Validation

- There is **no CLI build and no automated test suite**. Code is compiled and validated by opening the project in the Unity Editor (6000.6.11f1). Builds go to `Build/`, which is git-ignored.
- Do not touch `Library/`, `Logs/`, `Temp/` or generated `*.csproj`/`*.sln` files.
- When adding or moving assets, keep the matching `.meta` files and never regenerate or alter existing GUIDs, because this breaks scene and prefab references.
- Helper Python scripts are in [DevScripts/](../DevScripts/) for code generation and checks.
- Branches are named after features (for example `BasicCombatUI`), and `master` is the main branch.

## Do's and Dont's

- Never try to compile, build or test any code.
- Always include if a Client and/or Server build needs to be done manually by the user after every big change