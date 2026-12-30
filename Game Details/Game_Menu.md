# Game Menu

What **Esc** opens inside a world: two bookmarks at the right edge of the screen, **Settings** and **Quit**. The game isn't paused: the world and its monsters go on, and the player only stands still. It only exists on the Client.

## What Esc does

| When | Esc |
|---|---|
| Playing | Opens the menu |
| The menu is open | Closes it |
| The journal or a container is open | Closes it |
| In Settings | Cancels the changes and goes back to the bookmarks |
| In Settings, with a list open or waiting for a key | Only closes the list, or stops waiting |
| The Admin Console is open | Closes the console |
| Dead | Opens the menu over the death screen, so the player can quit |

- Esc is the default key of **Close**, in Options > Controls. A player who changes that key changes all of the above, except the console and the wait for a key, which always use Esc.
- **Quit** leaves the world at once (`MainControllerManager.Leave`). It's the only way out for players: the Leave World key (Numpad 0) only works in Debug Mode.
- **Dying**, or a container that the Server opens, closes the menu. Changes in Settings that weren't saved are undone.
- While the menu is open, the journal, the hotbars, attacks and Drop don't work. Movement keys still held when it closes work again at once.

## Code

| File | What it does |
|---|---|
| [GameMenu.cs](../Assets/Scripts/UI/HUD/GameMenu.cs) | The bookmarks, what the Close key does, and opening and closing Settings. Created by `ChunkLoader` (`cl.gameMenu`) |
| [GameSettingsApplier.cs](../Assets/Scripts/Configs/GameSettingsApplier.cs) | Applies saved settings to the world being played |
| [OptionsMenu.cs](../Assets/Scripts/UI/Menus/OptionsMenu.cs) | The same menu as in the Main Menu. `CreateInWorld` makes the one of the world (see [Journal_Menus.md](Journal_Menus.md#options)) |
| [MainMenuBookmark.cs](../Assets/Scripts/UI/Menus/MainMenuBookmark.cs) | The bookmarks of the [Main Menu](Main_Menu.md), drawn here at 70% of their size (`SCALE`) |
| `MainControllerManager` | `SetGameMenu` makes the player stand still, and `SetInputActive` turns the player's input off in Settings |

- **Its own Canvas** is at sorting order 110: over the death screen (100) and under the Admin Console (1000). Hiding the HUD doesn't hide it. `Hide` takes it off the picture of the world.
- **Its own Close action:** the `PlayerInput` is off in Settings and while dead, so `GameMenu` listens to a copy of the action `CloseUI`, made by `SetCloseAction` whenever the keys are applied. Nothing receives the message `OnCloseUI` of the `PlayerInput`. Code that closes the journal calls `MainControllerManager.CloseUI`.
- **Who turned the input off:** the Admin Console and `PlayerDeathHandler` also turn the `PlayerInput` off, and back on. After Settings, `GameMenu.Update` turns it on only when the console is closed and the player is alive.

## Settings inside a world

They're applied on **Save**, by `GameSettingsApplier.Apply`. It remembers what the world is using, so only what changed is applied.

| Setting | How it's applied |
|---|---|
| Field of View, Grass Shadows, Subtitles | Read while playing, so they show even before saving |
| Window Mode, Resolution, VSync, FPS Limit, volumes | `OptionsMenu.Save`, as in the Main Menu |
| Brightness | `AmbientHandler.RefreshBrightness` |
| Fullbright | `ChunkLoader.InitConfigurationFunctions` |
| Shadows, Ambient Occlusion, Reflections, Fog Quality, Anti-Aliasing, Post-processing | `GraphicsSettingsApplier.ApplyQuality`, also when Render Distance changes, because shadows reach a part of it |
| Foliage Fade Distance | `FoliageRenderer.RefreshDistance` |
| Particles | `ChunkLoader.RefreshParticles` creates or removes the emitters and the wind streaks |
| Render Distance | `ChunkLoader.RefreshRenderDistance`. The next `STREAMCENTER` tells the Server, and both load or unload only the chunks at the edge |
| Controls | `MainControllerManager.ApplyKeys` |
| Debug Mode | Read while playing. Turning it on also asks the local Server for its logs |
| UI Theme, Language | The journal is built again (`PlayerInventoryManager.Rebuild`), and the hotbars, the clock and the death screen are refreshed |
| Account ID | Dimmed. The world knows the player by it |

**A new setting** that isn't read while playing needs to be applied in `GameSettingsApplier.Apply`. If applying it costs something, remember its value in `Remember` and compare it first.

**A new UI in the Game scene** is built with the theme and the language of that moment, so `GameSettingsApplier.RebuildUI` must refresh it too. Settings can't open while the journal is open, so nothing is being held or dragged then.

## Cost

These are estimates from reading the code, not measurements.

- **Playing:** one `Update` that checks a few flags. Its Canvas has nothing to draw while the menu is closed.
- **Saving a new theme or language:** a short hitch, while the journal is built again.
- **Saving a bigger Render Distance:** the new chunks load over some seconds, at the usual streaming pace.
