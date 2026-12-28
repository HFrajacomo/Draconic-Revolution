# [SOP] Adding a New UI Theme

## Overview

A **UI theme** is the look of the game's UI: its pictures and its colors. Players pick it in **Options > Graphics > UI Theme**, and it's used the next time they enter a world. Today it dresses the journal, its tooltip and containers, the two hotbars, and Character Creation (which uses it as soon as it's opened). Every new UI should use it too. Themes only exist on the Client.

```
Assets/Resources/UI/Themes/
  THEME_LIST.txt     one theme code per line, in the order of the dropdown
  wood/              the default theme: it has every picture and every color
  ink/               another theme: only what is different from wood
    THEME.json       its colors
    slot.png ...     its pictures
```

A picture or color that a theme doesn't have comes from `wood`, so a small theme can be just a few files.

---

## Adding a theme

### Step 1: Create its folder

Make `Assets/Resources/UI/Themes/<code>/`. The code is lowercase, with no spaces. It's saved in the player's `config.cfg`, so don't rename it later.

### Step 2: Choose its colors

Copy `wood/THEME.json` to the new folder and change the colors. Each one has a comment saying where it's used. Colors are `#RRGGBB`, or `#RRGGBBAA` with an opacity.

### Step 3: Draw its pictures

Copy the pictures you want to change from `wood/` and draw over them. **Keep the name and the size.** The sizes and the drawing rules are in [Journal_UI.md](../Game%20Details/Journal_UI.md#art).

Most themes change `background`, `book`, `tray`, `tab*`, `tooltip`, `portrait_frame`, `slot*` and `hotbar`.

- **Slots:** give the theme its own slot color, and check it with many items. The edges of dark icons disappear on dark, colorless slots. `slot` and `hotbar` must have the same color, and `slot_locked`, `slot_hover` and `slot_refused` must go with it.
- **Action slots** (`slot_action*`, `hotbar_action*`) are dark with a gold frame in every theme, so players always tell the two hotbars apart. Don't change them, and don't use a gold frame on item slots.
- **Dark pages** also need light text in `THEME.json`, and their own `equip_*`, `figure_ring` and `figure_guides`.

### Step 4: Check the import settings

Select the new pictures in Unity and give them the settings of the same picture in `wood`: Sprite, 50 pixels per unit, Point filter, no mipmaps, no compression, and the same borders. Don't copy the `.meta` files, or two pictures will have the same GUID.

### Step 5: Register it

Add the code to `THEME_LIST.txt`, and its name to `ui.json` in every language:

```
"ui_theme.<code>": "Name",
```

Then run `python DevScripts/Localization/localization_check.py`.

### Step 6: Test it

You need a new Client build. In the game, check:

1. The Inventory and Character sections, with every text readable
2. A chest and the item tooltip
3. A slot under the cursor, and an action slot refusing an item
4. Both hotbars while playing
5. The three steps of Character Creation, with the color picker open too. Click Next with something missing, to see the `alert` border

---

## Using the theme in a new UI

| Call | Gives |
|---|---|
| `UITheme.GetSprite("slot")` | A picture of the player's theme |
| `UITheme.GetColor("text")` | A color of the player's theme |
| `JournalArt.Create...` | Ready pieces that already use it: pictures, texts, buttons and slot grids |

- Ask for them when the UI is built. Never write a color or load a picture of the UI by yourself.
- A new picture or color must be added to `wood`. The other themes only need it if theirs is different.
- The Menu scene stays open while the theme changes, so a themed UI there must check `UITheme.GetCurrent()` when it's opened, and build itself again if it changed. `CharacterCreationStep.Enable` does it.
