# [SOP] Adding a New Language, or a New Text

## Overview

Every text the player reads has a **key** (like `menu.main.singleplayer`), and every language has a text for that key in its translation tables. The game shows the text of the language chosen in **Options > Game > Language**. A key missing in a language is shown in English. Translation happens only on the Client: the Server sends codes, never text. See [Localization.md](../Game%20Details/Localization.md).

```
Assets/Resources/Localization/
  LANGUAGE_LIST.txt      one language code per line, in the order of the list in Options
  en/                    English: required, the last fallback of every key
    LANGUAGE.json        the language's name, number culture and fallback
    ui.json              menus, Options, HUD, death screen, inventory, tooltips
    character.json       character creation: races, skills, attributes, religions, alignments
  pt-BR/  es/            the same files, translated, plus:
    items.json           item names (English is each item JSON's "name")
    models.json          clothing, hair and face names (English is the Name column of CharacterModels/*_db.txt)
```

Every language has the same keys, in the same order and under the same `// section` comments, so the files can be read side by side.

---

## Adding a language

### Step 1: Create its folder

Copy `Assets/Resources/Localization/en/` and the `items.json` and `models.json` of `pt-BR/` to a new folder named after the language's code, for example `fr` or `de` (use `xx-YY` only when the region matters, like `pt-BR`). Don't copy the `.meta` files: Unity makes new ones.

### Step 2: Describe it in LANGUAGE.json

```
{
	// The language's name written in itself, shown in Options > Game > Language. Never translated
	"name": "Français",
	// The language asked first when a text is missing here. English is always asked last
	"fallback": "en",
	// How numbers are written (decimal point or comma) and items are sorted by name: a .NET culture name
	"culture": "fr-FR"
}
```

`fallback` can name a close language instead of English (for example `pt-PT` could fall back to `pt-BR`).

### Step 3: Translate the tables

Translate the text after each `:`, never the key before it. Rules, also written at the top of every table:
- `{0}` `{1}`... are values the game fills in (a number, a name). Keep every one; their place in the sentence can change. `{0:0.00}` is the value with 2 decimals.
- `\n` is a line break and `\"` is a quote mark. `<b>`, `<i>` and `<color=...>` are text styles: keep them around the same words.
- "Draconic Revolution" and the names of gods are never translated. Other lore names (races, religions, places) are translated or adapted.
- Keep texts about as long as the English ones: buttons shrink their text to at most 70% of its size, and then it overflows.

### Step 4: Register it

Add the code as a new line of `Assets/Resources/Localization/LANGUAGE_LIST.txt`, where it should appear in the list.

### Step 5: Check it

```
python DevScripts/Localization/localization_check.py
python DevScripts/Localization/localization_review.py
```

The check must end with `No problems`. The review writes `DevScripts/Localization/LocalizationReview.html`, a page with every text side by side, where missing, mismatched and long texts are coloured. Then open the game, choose the language and visit every menu.

### Fonts

Jacquard 24 and Jersey 15 (see [GameFonts.cs](../Assets/Scripts/UI/GameFonts.cs)) cover the Latin alphabets of Western and Central Europe only. A language written in another script (Cyrillic, Greek, Chinese, Japanese, Korean...) needs a font for it first: see "Fonts of other scripts" in [Localization.md](../Game%20Details/Localization.md).

---

## Adding a new text

When a change adds a text the player reads (a button, a label, a message):

1. **Pick a key**: `<area>.<screen or thing>.<what>`, lowercase with underscores, such as `menu.create_world.seed` or `death.respawn_in`. Look at the tables for the existing areas.
2. **Add it to `en/`**, in the table and section where it appears (`ui.json` for menus and the HUD, `character.json` for character creation), with a `// note` above it if a value fills `{0}`.
3. **Add it to every other language** at the same place. If you can't translate it, leave it out: the game shows the English one, and `localization_check.py` lists it as MISSING.
4. **Show it**:
   - Text fixed in a scene: add a **LocalizedText** component next to the Text (or TMP text) and write the key in it. Turn on Best Fit (legacy Text) or Auto Size (TMP) so longer translations shrink.
   - Text written by code: `Localization.Get("the.key")`, or `Localization.Format("the.key", value)` when it has `{0}`. Never compare a label's text in code: compare the object's name or an index, since the text changes with the language.
   - Options of a legacy Dropdown: a **LocalizedDropdown** with one key per option. Code must read the option's index (`value`), not its text.
5. **Run** `localization_check.py`.

Never rename a key that is already used: add a new key and delete the old one from every language.
