# Journal Menus

The menus of the Menu scene without a stage, drawn as the journal in the middle of the screen, over the theme's backdrop. Select World and Options are the open book, and the others are one page of the closed one. They have the look of [Character Creation](Character_Creation.md), and only exist on the Client. Options also opens inside a world, from the [menu of Esc](Game_Menu.md).

| Menu | Class | Its page |
|---|---|---|
| Select World (Singleplayer) | `SelectWorldMenu` | The worlds at the left, and the picked one at the right |
| Multiplayer | `MultiplayerMenu` | The address of a server, and a button for a server on this computer |
| Create New World | `CreateWorldMenu` | Name, seed and starting biome. An empty seed is random |
| Rename World | `RenameWorldMenu` | The world's picture and name, and its new name |
| Reset World | `ResetWorldMenu` | The question, and what will be lost |
| Delete World | `DeleteWorldMenu` | The same |
| Defragment World | `DefragmentWorldMenu` | What it does, a progress bar, and how much space it frees |
| Options | `OptionsMenu` | Six tabs of settings, in groups, and a box that explains the one under the cursor |

## Select World

- **Order:** the last played world comes first, and is picked when the menu opens. Coming back from another menu keeps the picked world, or picks the one that was just created or renamed (`WorldMenu.worldName`, null for the last played one).
- **What it says about a world** comes from [WorldInfo](../Assets/Scripts/UI/Util/Tools/WorldInfo.cs), which only reads the files of the world:

| Line | Where it is |
|---|---|
| Character | `Characters/characters.cdat`, the one of this player's account |
| Last played | When `world.wdat` or the picture was last written, whichever is later. A world with only the 11 bytes written by Create World, and no picture, was never played |
| Day and hour | `world.wdat`. The first day of a world is 0, and is shown as Day 1. The `SetTime` command still counts from 0 |
| Seed | `world.wdat` |
| Size | The sum of every file in its folder |

- **Files in use:** `WorldInfo` closes every file at once, because the Server can't open a world whose files are open. The Server that was running a world also keeps them for a moment after the player leaves. Until then the menu shows `...` and tries again every half second, and Play says that the world is still in use.
- **Pictures:** `PlayerRaycast.SaveWorldScreenshot` saves the whole frame when the player leaves through the menu. Pictures from before that are only the middle half of a frame, and are cut at the sides. `WorldImageLoader` keeps only the last picture it loaded.

## Create New World

- **Starting Biome** lists None and every biome with `"startingBiome": true` in its JSON, in the order of `BIOME_LIST`. The menu always opens with None.
- A picked biome is written to the `startingBiome` rule of the new world's `rules.cfg` ([World_Save.md](World_Save.md#world-rules)). The Client doesn't look for the biome: the Server does, when the first player joins ([world spawn](World_Save.md#world-data-file)). With None, no `rules.cfg` is written, and the Server makes the default one.
- The list is a [JournalList](../Assets/Scripts/UI/Journal/JournalList.cs), the same one `OptionList` uses. It opens upwards here, because its button is at the bottom of the page.

## Defragment World

- **What it does:** regions with holes are written again without them, by [RegionDefragmenter](../Assets/Scripts/Persist/RegionDefragmenter.cs). See [World_Save.md](World_Save.md#defragmenting). Regions without holes are skipped, and when no region has any, there is no Defragment button.
- **Size** is every file of the world, like in Select World. **Can be freed** is the sum of the holes, and turns into **Freed** at the end.
- **The work** takes up to 8 ms per frame (`WORK_TIME`), a chunk at a time, so the menu never freezes. Cancel stops at once: the regions already finished stay that way, and the one in progress isn't changed.
- **The bar** is a [JournalProgressBar](../Assets/Scripts/UI/Journal/JournalProgressBar.cs), 20 blocks that any page of the journal can use (`Create`, `SetProgress` from 0 to 1, `Clear`, `IsFull`). Its blocks have the `progress` color of the UI theme. It counts bytes, not regions, and fills up in at least 2/3 of a second, so it's seen even in a small world.

## Options

| Tab | Left page | Right page |
|---|---|---|
| Game | Interface: Language, UI Theme, Subtitles | Player: Account ID |
| Video | Screen: Window Mode, Resolution, Brightness. Frame Rate: VSync, FPS Limit | Camera: Field of View |
| Graphics | Quality: Preset, Shadows, Ambient Occlusion, Reflections, Fog Quality, Anti-Aliasing, Post-processing. Resolution: Render Scale | World: Render Distance, Foliage Fade Distance, Grass Shadows, Particles |
| Audio | Music: 2D, 3D. Sound Effects: 2D, 3D | Voices: 2D, 3D. Ambience: Volume |
| Controls | The groups of actions, and Restore defaults | The keys of the picked group |
| Admin | Tools: Fullbright, Debug Mode | |

What the Video and Graphics settings do is in [Graphics_Options.md](Graphics_Options.md), and how keys work is in [Controls.md](Controls.md).

- **Save and Cancel:** a change goes to `Configurations` at once. **Save** writes `config.cfg` and `controls.cfg`, and applies the display settings and the volumes. **Cancel** reads them again, which undoes everything. The Account ID and Render Distance are the exceptions: they're only taken when saving, and an empty Account ID keeps the old one.
- **Inside a world** (`CreateInWorld`), there is no `MenuManager`: whoever opened it is told when it closes, and if the changes were saved. The world shows behind the book (`IsSeeThrough`), and the Account ID is dimmed. [Game_Menu.md](Game_Menu.md#settings-inside-a-world) explains how each setting reaches the world.
- **Language and UI Theme** show at once. `Change` builds the menu again when one of them changes, in the same tab.
- **Rows** ([UI/Options/](../Assets/Scripts/UI/Options/)) read their setting with a function and change it with another. Showing a value never calls the second one, so opening the menu can't change a setting. After every change, all the rows of the tab are read again, which keeps the Preset and the FPS Limit right.

| Row | For |
|---|---|
| `OptionArrows` | A few values, one step per click. A value past the last one is shown but can't be picked, like the Custom preset |
| `OptionList` | Many values: Resolution and Language. It opens over the page and scrolls with more than 7 |
| `OptionSlider` | A range of whole numbers |
| `OptionCheck` | On and off |
| `OptionField` | Something typed |
| `OptionKeys` | The two keys of an action. Its rows are lower, so its description box is too |

- **The description** (`OptionDescription`) is the text `<key of the setting>.description`, for the last setting the cursor was on.
- **The usage bars** show how much GPU, CPU, VRAM and RAM the picked value uses, from 0 to 4. They come from `Resources/UI/OPTIONS_USAGE.json` (`OptionUsage`), and are **estimates, not measurements**: correct them there if you measure one. The Preset shows the highest of its six settings, and VSync and the FPS Limit share the frame rate they allow. Settings that use nothing have no bars.

**A new setting** needs one line in the method of its tab in `OptionsMenu` (`BuildGraphics`...), its name and `.description` in every language, and its field in `Configurations` (see [Graphics_Options.md](Graphics_Options.md#adding-an-option)). If it changes how much the game uses, add it to `OPTIONS_USAGE.json` and call `WithUsage`. If the game doesn't read it while playing, apply it in `GameSettingsApplier` too. With one group, the left page fits 11 rows, and the right one only 7, because of the description.

## How it works

| Class | What it does |
|---|---|
| [JournalShell](../Assets/Scripts/UI/Journal/JournalShell.cs) | The frame: journal, backdrop, buttons under it, message and blinking border. It can have tabs, like the ones of Options. `CreationShell` adds the marks of finished steps to them |
| [JournalMenu](../Assets/Scripts/UI/Menus/JournalMenu.cs) | Base of these menus: builds the page, and has its fields, paragraphs and problems |
| [WorldMenu](../Assets/Scripts/UI/Menus/WorldMenu.cs) | A `JournalMenu` about worlds: its picture, its size as text, the rules of its name and changes to its files |
| [ConfirmWorldMenu](../Assets/Scripts/UI/Menus/ConfirmWorldMenu.cs) | A `WorldMenu` that asks before doing something: Reset and Delete |

- **The scene has no pages.** Each menu only has an empty Canvas (`mainObject`), in Screen Space - Overlay so the post-processing doesn't change the theme's colors. The page is built when the menu opens, and again if the UI theme or the language changed since.
- **Problems are always said.** `ShowProblem` writes the message under the buttons, blinks a border around the field and puts the cursor back in it. Enter in a field does the same as the right button.
- **World names** have only letters and spaces, up to 32, because the name is also the name of the folder. Spaces at the ends are removed, and a name that already exists is refused.
- **Files in use:** the local Server can keep a world's files open for some seconds after the player leaves it. `ChangeFiles` catches that and asks the player to try again.
- **Reset** deletes the files of the regions (`r...`) and the entities (`e...`). Characters, inventories, the seed, the time and the world's rules (`rules.cfg`) stay.
- **Addresses** are four numbers from 0 to 255, the only ones `Redirector` connects to.
- **Pictures** come from `WorldImageLoader`, and are cut to fill the frame. A new world shows the default picture.

## Adding a menu

1. Make a class that extends `JournalMenu` (or `WorldMenu`), with `GetTitleKey`, `Build` and `Refresh`. For tabs, override `GetTabKeys` and `OpenTab`, and return null as the title if they already say it. The page has 684x694 units and the title takes the first 64. For the open book, override `HasOpenBook` and call `shell.CreateRightPage()`.
2. Add its buttons with `shell.AddLeftButton` and `AddRightButton`. The name of the object chooses its [click sound](UI_Sounds.md).
3. In the scene, give it an object with an empty Canvas like the ones of these menus, and add it to `MenuManager` and `MenuID`.
4. Add its texts to `ui.json` in every language.
