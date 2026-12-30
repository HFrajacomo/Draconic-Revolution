# Localization

The game can be shown in several languages: English, Português (Brasil), Español, Deutsch and Polski for now. The player picks one in **Options > Game > Language**, the menus change at once, and the choice is saved in `config.cfg` as `language:<code>`. The first launch is always in English.

- Every text the player reads has a **key** (`menu.main.singleplayer`), and each language has a text for every key in its **translation tables**.
- A key missing in a language is shown in that language's fallback, then in English. A key missing everywhere shows as `[key]` and is logged once, so it can't go unnoticed in a test.
- Translation runs on the **Client only**. The Server sends codes (an item's ID, a death's cause), never display text, so it doesn't load the tables, and two players in different languages can share a server.
- Not translated: the Admin Console, logs, the world-rule files and the game's name.

To add a language or a text, follow [SOPs/add_new_language.md](../SOPs/add_new_language.md).

## Files

```
Assets/Resources/Localization/
  LANGUAGE_LIST.txt      one language code per line, in the order of the list in Options
  <code>/LANGUAGE.json   name (in the language itself), fallback, culture
  <code>/ui.json         menus, Options, HUD, death screen, inventory, tooltips
  <code>/character.json  character creation: races, skills, attributes, religions, alignments and their descriptions
  <code>/items.json      item names (not in en/: see Content names)
  <code>/models.json     clothing, hair and face names (not in en/)
  <code>/biomes.json     names of the biomes where a world can start (not in en/)
  <code>/recipes.json    names of the crafting recipes that have one of their own (not in en/). None has one yet, so the file doesn't exist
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

The language is saved by [Configurations](../Assets/Scripts/Configs/Configurations.cs) (`language`, `SetLanguage`), and picked in [OptionsMenu](../Assets/Scripts/UI/Menus/OptionsMenu.cs) (`BuildGame`).

## Flow

1. **Boot** (Loader scene): `LocalizationLoader` reads `LANGUAGE_LIST.txt` and each language folder, then `Localization.Register` starts in English.
2. **Menu**: `MenuManager` calls `Configurations.LoadConfigFile()`, which applies the saved `language` with `Configurations.SetLanguage`. An unknown code falls back to `en`.
3. **Showing texts**:
   - A fixed text in a scene has a `LocalizedText`. None does today: every text of the Menu and Game scenes is written by code. It sets its text in `OnEnable` and listens to `LanguageChanged` while enabled. Disabled menus refresh when they open.
   - Code-written texts call `Localization.Get` or `Format` when they write: the death screen, the journal (inventory screen), the item tooltip, the container buttons, the world menus' questions, the defragment progress.
   - Character creation finds its texts in `character.json` by the **enum value** they are about (`SkillType.ALCHEMY` → `skill.alchemy.description`), with `CreationArt.GetKey`. Its pages are built again if the language changed.
4. **Changing language** (Options > Game > Language): `OptionsMenu` → `Configurations.SetLanguage` → `Localization.SetLanguage` fires `LanguageChanged`, and every enabled `LocalizedText` re-reads its key. Menus built in code are built again: Options at once, the others when they open. Inside a world, saving builds the journal again and refreshes the death screen (`GameSettingsApplier`). **Save** writes it to `config.cfg`, and **Cancel** goes back to the saved one.

## Content names

Items, character models, biomes and some recipes already have an English name in their own files, so English needs no table for them and a translation is optional:

| Content | English text | Key | Shown by |
|---|---|---|---|
| Item | `"name"` of `Resources/Items/<codename>.json` | `item.<codename>.name` (and `.description`) | `Item.GetDisplayName()`: the tooltip and the journal. `GetDisplayDescription()` isn't shown anywhere yet |
| Block | its item's translation | `block.<codename>.name` only when it differs from its item | `ContainerInventoryManager.GetVoxelName`: an opened chest's title |
| Character model | first column of `Resources/CharacterModels/*_db.txt` | `model.<type>.<name>.name`, like `model.clothes.no_top.name` | `ModelInfo.GetDisplayName()`: the character creation lists |
| Biome | `"name"` of `Resources/World Generation/Biomes/<codename>.json` | `biome.<codename>.name` | `BiomeLoader.GetDisplayName()`: the Starting Biome list of Create New World, so only the biomes with `"startingBiome": true` need it. The name itself also finds the biome's music, so it's never translated |
| Recipe | `"name"` of `Resources/Crafting/<codename>.json`, only when it has one | `recipe.<codename>.name` | `CraftingRecipe.GetDisplayName()`: the Crafting tab. Recipes without a name show the one of the item they make |

They use `Localization.GetOr(key, englishName)`, so a missing translation shows the English name instead of `[key]`. A model's name is also its ID, so code always uses the name and only the label is translated. `<name>` is made by `Localization.KeyName`: lowercase words joined by `_`, other characters dropped.

The check and review scripts read the English content names from those files, so a new item, model or starting biome shows up as MISSING in every other language until it is translated.

### Rule: code never reads a label

A label's text changes with the language, so code must identify things by a GameObject name, an index or an enum, never by the displayed text. For example, the worlds of Select World are found by their index in the list, and the options of character creation by their enum value.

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
- Language change: one dictionary lookup and one text set per enabled `LocalizedText`, and Options is built again, once.
- Boot: 3 languages × 2 tables, about 60 KB of text, parsed in a few ms on the Client. The Server skips it.
- `Format` allocates a string each call. Callers only call it when the value changes (the respawn countdown once a second, defragmenting once per region, a progress bar once per percent).

## Not translated yet

Biome names (the HUD's location) and voice subtitles. Biomes would follow Content names (`biome.<codename>.name`), with their names cached per language, since the HUD asks every frame. Subtitles would look for a transcript in `Localization/<code>/` before the shared one.
