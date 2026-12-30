# [SOP] Adding a New UI Theme

## Overview

A **UI theme** is the look of the game's UI: its pictures and its colors. Players pick it in **Options > Game > UI Theme**, the menus change at once, and the journal, the hotbars and the clock when it's saved. Today it dresses the journal, its tooltip and containers, the two hotbars, and the Main Menu, Character Creation, Options, Select World, Multiplayer and the Create, Rename, Reset, Defragment and Delete World menus (which use it as soon as they're opened). Every new UI should use it too. Themes only exist on the Client.

```
Assets/Resources/UI/Themes/
  THEME_LIST.txt     one theme code per line, in the order of the arrows of UI Theme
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

The surfaces of the pictures (wood grain, stains of the paper...) are painted by a script, so you only draw flat shapes:

1. Copy the flat pictures you want to change from `DevScripts/Art/ui_flat/wood/` to `DevScripts/Art/ui_flat/<code>/` and draw over them, with one color per surface. **Keep the name and the size.**
2. Add the theme to `MATERIALS`, in [ui_grain.py](../DevScripts/Art/ui_grain.py). Each material has the flat color it replaces, its new color, the block its grain comes from, how strong the grain is, and every flat color made of it.
3. Run `python DevScripts/Art/ui_grain.py <code> <any folder>` and look at the result. It also names the colors that have no material.
4. Run it without the folder to write the pictures into `Assets/Resources/UI/Themes/<code>/`.

`background`, `figure_guides` and `equip_*` have no flat picture: copy them from the `wood/` theme and draw over them. The sizes and the drawing rules are in [Journal_UI.md](../Game%20Details/Journal_UI.md#art).

Most themes change `background`, `book`, `tray`, `tab*`, `bookmark*`, `tooltip`, `portrait_frame`, `slot*` and `hotbar`.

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
2. A chest, the item tooltip, and the clock at the top left while playing, which uses the same `tooltip` picture
3. A slot under the cursor, and an action slot refusing an item
4. Both hotbars while playing
5. The Main Menu, with the cursor over its bookmarks
6. The three steps of Character Creation, with the color picker open too. Click Next with something missing, to see the `alert` border
7. Select World, with a world under the cursor, Multiplayer, and the Create, Rename, Reset, Defragment (with its progress bar) and Delete World menus
8. The bookmarks of Esc inside a world, and Settings over the world
9. The six tabs of Options, with a setting under the cursor and the Resolution list open. Its sliders, checks and usage bars use `bar_frame`, `bar_background` and `progress`

---

## Using the theme in a new UI

| Call | Gives |
|---|---|
| `UITheme.GetSprite("slot")` | A picture of the player's theme |
| `UITheme.GetColor("text")` | A color of the player's theme |
| `JournalArt.Create...` | Ready pieces that already use it: pictures, texts, buttons and slot grids |

- Ask for them when the UI is built. Never write a color or load a picture of the UI by yourself.
- A new picture or color must be added to `wood`. The other themes only need it if theirs is different.
- The Menu scene stays open while the theme changes, so a themed UI there must check `UITheme.GetCurrent()` when it's opened, and build itself again if it changed. `CharacterCreationStep.Enable`, `JournalMenu.Enable` and `InitialMenu.Build` do it.
