# Main Menu

The first screen of the game: its name over four bookmarks at the right side, in front of the land the player last left. Only on the Client.

- The land is the [stage](Menu_Stages.md) of the **biome the player last left a world in**, with **the character they last played** standing in it.
- Before the first world it's the Plains, with nobody there.
- A biome without a stage shows the Plains too. The loader logs one warning with all of them.

| Class | What it does |
|---|---|
| [InitialMenu](../Assets/Scripts/UI/Menus/InitialMenu.cs) | Builds the title, the bookmarks and the character, and picks the stage |
| [MainMenuBookmark](../Assets/Scripts/UI/Menus/MainMenuBookmark.cs) | One option: a button that slides out under the cursor, or when reached with the arrow keys |
| [LastSession](../Assets/Scripts/UI/LastSession.cs) | Saves and reads the last biome and character |

## Last session

`last_session.json` is in `%APPDATA%/DraconicRevolution/`. It has the biome, race, gender, skin, and the model and colors of every part. Everything is saved by name, so reordering a list of the game doesn't change what it means.

- **When it's saved:** `ChunkLoader.SaveLastSession` runs at the start of `Cleanup` (leaving or being disconnected) and in `OnApplicationQuit` (closing the game inside a world), in singleplayer and multiplayer. Nothing is saved if the world never finished loading, or if the game crashes.
- **When it can't be read:** a missing or broken file counts as a first run. A model that doesn't exist anymore becomes the default one of its part.
- To see a first run again, rename the file. To see another biome, change `biome` to any codename of `BIOME_LIST` that has a stage.

## The UI

It's built in code when the menu opens, and again if the UI theme or the language changed since. In the scene, `InitialMenu/Content` is only an empty canvas.

- **Size:** the design is 1080 units tall and stays at the right edge of the screen. It shrinks on screens wider than 16:9, like the journal.
- **Bookmarks:** the `bookmark` and `bookmark_hover` pictures of the [UI theme](../SOPs/add_new_ui_theme.md). Their right end is past the edge of the screen, and shows when they slide out.
- **Title:** always the same colors, with a dark outline and shadow, because it's drawn over the stage and must be readable on snow and in the dark. The game's name isn't translated.
- **Sounds:** the click sounds follow the names of the objects, so `ExitButton` must keep its name (see [UI_Sounds.md](UI_Sounds.md)).

**Adding an option:** add a bookmark to the list in `InitialMenu.Build` and its text to `ui.json` in every language. The four options fill the height of the screen, so a fifth one needs a smaller `OPTION_SPACING`.

## Opening

`MenuManager.Start` reads `config.cfg` before it opens the first menu, so the menu already has the player's theme and language. A server that has no character for the player sends them to Character Creation, which then opens directly, without building the Main Menu's stage first.

The stage is built in the frame it's first shown. Its time is logged as `[Menu Stage <codename>] Built 9 chunks in <n> ms`. Coming back from another menu only turns it on again.
