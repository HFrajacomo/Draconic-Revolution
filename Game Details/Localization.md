# Localization

The game can be shown in several languages: English, Português (Brasil), Español, Deutsch and Polski for now. The player picks one in **Options > Language**, the menus change at once, and the choice is saved in `config.cfg` as `language:<code>`. The first launch is always in English.

- Every text the player reads has a **key** (`menu.main.singleplayer`), and each language has a text for every key in its **translation tables**.
- A key missing in a language is shown in that language's fallback, then in English. A key missing everywhere shows as `[key]` and is logged once, so it can't go unnoticed in a test.
- Translation runs on the **Client only**. The Server sends codes (an item's ID, a death's cause), never display text, so it doesn't load the tables, and two players in different languages can share a server.
- Not translated: the Admin Console, logs, the world-rule files and the game's name.

To add a language or a text, follow [SOPs/add_new_language.md](../SOPs/add_new_language.md).

## Files

```
Assets/Resources/Localization/
  LANGUAGE_LIST.txt      one language code per line, in the order of the Options dropdown
  <code>/LANGUAGE.json   name (in the language itself), fallback, culture
  <code>/ui.json         menus, Options, HUD, death screen, inventory, tooltips
  <code>/character.json  character creation: races, skills, attributes, religions, alignments and their descriptions
  <code>/items.json      item names (not in en/: see Content names)
  <code>/models.json     clothing, hair and face names (not in en/)
```

Any other `.json` in a language's folder is read as a table too, so a new table needs no code. A key may be in only one table of a language.

A table is a flat JSON object of `"key": "text"`, with comments:

```
/*
	Header: what the table holds and how to edit it
*/
{
	// Death screen (in game)                       <- a section: a comment after a blank line
	"death.title": "You died",
	// {0} = seconds left                           <- a note: a comment right above an entry
	"death.respawn_in": "Respawning in {0}"
}
```

- `{0}`, `{1}`... are filled by `string.Format` with the language's culture. `{0:0.00}` writes 2 decimals, which become `12,50` in Portuguese and Spanish.
- `\n` is a line break. `<b>`, `<i>` and `<color=...>` are Unity rich text.
- Every language keeps the keys in the same order and sections, so the files line up side by side. This departs from "a comment on every JSON field" on purpose: every entry is a text, not a tunable value, and its key says where it is shown.

## Classes

| Class | Role |
|---|---|
| [Localization](../Assets/Scripts/Localization/Localization.cs) | Static. The current language, `Get(key)`, `Format(key, values)`, `GetOr(key, sourceText)`, `SetLanguage(code)` and the `LanguageChanged` event |
| [Language](../Assets/Scripts/Localization/Language.cs) | One language: code, name, fallback, culture and every key of its tables |
| [LocalizationTable](../Assets/Scripts/Localization/LocalizationTable.cs) | Reads one table. A small string-aware reader, because `JsonFormatter.RemoveComments` would cut `//` inside a text and `JsonUtility` can't read a dictionary |
| [LocalizationLoader](../Assets/Scripts/Localization/LocalizationLoader.cs) | A `BaseLoader`, run first by `GameLoader` (Client only). Reads every language and logs duplicate keys, unreadable lines and texts whose placeholders differ from English |
| [LocalizedText](../Assets/Scripts/Localization/LocalizedText.cs) | Component for a fixed scene text (legacy `Text` or TMP): shows its key's text when enabled and when the language changes |
| [LocalizedDropdown](../Assets/Scripts/Localization/LocalizedDropdown.cs) | Component for a legacy `Dropdown`: one key per option |
| [LocalizationSetup](../Assets/Scripts/EditorTools/LocalizationSetup.cs) | Editor tools: **Build Language Tab** and **Bind Scene Texts** (below) |

The language is saved by [Configurations](../Assets/Scripts/Configs/Configurations.cs) (`language`, `SetLanguage`), and picked in [OptionsMenu](../Assets/Scripts/UI/Menus/OptionsMenu.cs) (`FillLanguageDropdown`, `SelectLanguage`).

## Flow

1. **Boot** (Loader scene): `LocalizationLoader` reads `LANGUAGE_LIST.txt` and each language folder, then `Localization.Register` starts in English.
2. **Menu**: `MenuManager` calls `Configurations.LoadConfigFile()`, which applies the saved `language` with `Configurations.SetLanguage`. An unknown code falls back to `en`.
3. **Showing texts**:
   - Fixed texts in scenes have a `LocalizedText`. It sets its text in `OnEnable` and listens to `LanguageChanged` while enabled. Disabled menus refresh when they open.
   - Code-written texts call `Localization.Get` or `Format` when they write: the death screen, the journal (inventory screen), the item tooltip, the container buttons, the world menus' questions, the defragment progress.
   - Character-creation descriptions come from `character.json`, found by the hovered row's **GameObject name** (`Alchemy` → `skill.alchemy.description`), never by its label.
4. **Changing language** (Options > Language): `OptionsMenu.SelectLanguage` → `Configurations.SetLanguage` → `Localization.SetLanguage` fires `LanguageChanged`, and every enabled `LocalizedText` re-reads its key. **Save & Exit** writes it to `config.cfg`.

## Content names

Items and character models already have an English name in their own files, so English needs no table for them and a translation is optional:

| Content | English text | Key | Shown by |
|---|---|---|---|
| Item | `"name"` of `Resources/Items/<codename>.json` | `item.<codename>.name` (and `.description`) | `Item.GetDisplayName()`: the tooltip and the journal. `GetDisplayDescription()` isn't shown anywhere yet |
| Block | its item's translation | `block.<codename>.name` only when it differs from its item | `ContainerInventoryManager.GetVoxelName`: an opened chest's title |
| Character model | first column of `Resources/CharacterModels/*_db.txt` | `model.<type>.<name>.name`, like `model.clothes.no_top.name` | `ModelInfo.GetDisplayName()`: the character creation lists |

They use `Localization.GetOr(key, englishName)`, so a missing translation shows the English name instead of `[key]`. A model's name is also its ID, so its button keeps the name as its GameObject name and only the label is translated (a `LocalizedText` with `fallbackText`, so it follows a language change). `<name>` is made by `Localization.KeyName`: lowercase words joined by `_`, other characters dropped.

The check and review scripts read the English content names from those files, so a new item or model shows up as MISSING in every other language until it is translated.

### Rule: code never reads a label

A label's text changes with the language, so code must identify things by a GameObject name, an index or an enum, never by the displayed text. For example, the world's "more" dropdown is read by index (`SelectWorldMenu.DROPDOWN_*`), and race and gender buttons by their object name (`HumanButton` → `Human`).

## Editor tools

**Editor Tools > Localization > Build Language Tab** (once, safe to run again)
- Clones the Options menu's `AdminTabButton` into `LanguageTabButton` after the Audio button, with its hover Event Trigger pointed at the new tab.
- Clones `Content (Admin Tab)` into `Content (Language Tab)`, keeping one label, `Language_label`, and adding a legacy `Language_dropdown`.
- Styles the dropdown like the Account ID field: same Image and border material (and `OptionsMenu.Awake` gives it the field's tuned copy at runtime), the label's font and colour, and a dark open list whose rows light up on hover. This runs on an existing dropdown too.
- Puts the button in `MenuDIV`'s `SingleButtonGroup.buttons`. A button missing from that list keeps its hover arrow on when another tab is hovered, so two arrows show.
- Fits all the tab buttons inside `MenuDIV`'s border. Its VerticalLayoutGroup doesn't resize anything, so an extra button would hang under the border. `MenuDIV` stays 350 high, because Save & Exit hangs 110 under it and together they end where the 460-high Options panel does; a taller `MenuDIV` pushes Save & Exit off the screen. So, when the buttons don't fit, the gap between them becomes 5 and they all get the same shorter height (62 for 5 buttons). The numbers are constants at the top of the tool.
- Wires `OptionsMenu.languageTab`, `languageButton` and `language_dropdown`.

**Editor Tools > Localization > Bind Scene Texts** (safe to run again)
- Adds a `LocalizedText` to every fixed text of the Menu scene, from the `SCENE_TEXTS` table (scene path → key).
- Turns on Best Fit (legacy Text) or Auto Size (TMP), from the current size down to 70% of it, so longer translations shrink. A legacy text whose rect is shorter than one line at 70% is left as it is (Best Fit would make it vanish) and listed in the report.
- Gives the world dropdown its option keys and the colour pickers their title keys (`ColorPickerPreview.pickerKey`).
- Reports every path of `SCENE_TEXTS` it didn't find: the object was renamed or moved, so its path must be updated.

The Game scene has no fixed texts: everything there is written by code.

## Checking translations

```
python DevScripts/Localization/localization_check.py    # missing, extra and mismatched keys per language; exit code 1 on problems
python DevScripts/Localization/localization_review.py   # writes DevScripts/Localization/LocalizationReview.html for proofreading
```

The review page has one table per section with a column per language. Missing texts are red, texts whose placeholders differ are orange, and texts over 130% of the English length are yellow. It has a search box and an "Only problems" toggle. Both scripts share the reader in `localization_tables.py`, which works like `LocalizationTable.cs`.

## Fonts of other scripts

Jacquard 24 and Jersey 15 cover the Latin alphabets of Western and Central Europe, which includes Portuguese and Spanish (ã õ ç ñ ¿ ¡). A language in another script needs a font of its own. The planned extension point:
- An optional `"font"` field in `LANGUAGE.json`, naming a TMP font asset and a legacy font for that script.
- `GameFonts.Title()`/`Body()` return the current language's font when it has one, and texts re-apply their font on `LanguageChanged`.
- Chinese, Japanese and Korean need a dynamic TMP font asset (they have too many glyphs for a static atlas) and line breaking without spaces.

This isn't built yet, since no current language needs it.

## Performance

- Per frame: nothing. Texts change only when shown or when the language changes.
- Language change: one dictionary lookup and one text set per enabled `LocalizedText`, about 300, under 1 ms.
- Boot: 3 languages × 2 tables, about 60 KB of text, parsed in a few ms on the Client. The Server skips it.
- `Format` allocates a string each call. Callers only call it when the value changes (the respawn countdown once a second, defragmenting once per region).

## Not translated yet

Biome names (the HUD's location) and voice subtitles. Biomes would follow Content names (`biome.<codename>.name`), with their names cached per language, since the HUD asks every frame. Subtitles would look for a transcript in `Localization/<code>/` before the shared one.
