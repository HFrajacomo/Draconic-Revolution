# Journal UI

The inventory screen is an open book: the **journal**. It has four sections, picked with the tabs over the book: **Inventory**, **Crafting**, **Character** and **Skills**. Everything is built in code when the player enters the world, inside the inventory's Canvas, so there are no scene objects to edit. It only exists on the Client.

Its look is the player's **UI theme**, picked in Options > Game. Behind the book, the theme's background tints the world, which stays visible because the game doesn't pause.

## What it shows

| Section | Left page | Right page | Under the book |
|---|---|---|---|
| Inventory | **Equipment**: the slots around the figure, then the damage and impact of each hand's weapon and the total armor. An open container (chest) takes its place | **Backpack**: its slots, the used/total counter and **Sort** | Item and action hotbars |
| Crafting | The recipes that can be crafted anywhere | The picked recipe, how many to craft and the progress bar. See [Crafting.md](Crafting.md) | Nothing |
| Character | Portrait, race, gender, religion, alignment and the five bars | Attributes and resistances. Hovering one explains it and lists what its value is made of | Nothing |
| Skills | The first 11 skills, in alphabetical order | Which skills are the main and the secondary one, and the other 10 skills | Nothing |
| Skills, with a skill tree open | The level of the skill and its nodes, grouped by level on a line | The last node the cursor was over | Item and action hotbars, if the tree has active nodes |

Only finished systems get a tab. Map gets its own when it exists.

**Skills:** each line has the icon, name, level and a bar with the EXP gained in the current level. The order follows the names in the game's language. A gold star marks the main skill and a silver star the secondary one. EXP goes back to 0 at every level up. Hovering a skill shows its description, the exact EXP of the level and the total gained since level 1 (`SkillExp`). Clicking a skill opens its skill tree (see [Skills.md](Skills.md)). Skills without one say "Unavailable", and clicking them does nothing.

## Keys

| The journal is... | **I**, **K**, **C** or **L** (Inventory, Crafting, Character, Skills) | **Esc** |
|---|---|---|
| Closed | Opens on its section | Opens the [game menu](Game_Menu.md) |
| On its section | Closes | Closes |
| On another section | Switches to its section | Closes |
| Showing a container | **I** closes both. **K**, **C** and **L** close the container and switch to their section | Closes both |

These are the default keys, which the player can change (see [Controls.md](Controls.md)). They are the actions `OpenInventory`, `OpenCrafting`, `OpenCharacter` and `OpenSkills` of `PlayerControls.inputactions`, received by `MainControllerManager`, and `CloseUI`, which `GameMenu` listens to. While the game menu is open, the journal can't open. The Drop key drops from the slot under the cursor (`PlayerInventoryManager.DropHovered`).

## Code

| File | What it does |
|---|---|
| [JournalUI.cs](../Assets/Scripts/UI/Journal/JournalUI.cs) | Builds the book, tabs, pages and hotbar tray, and switches sections |
| [JournalEquipmentPage.cs](../Assets/Scripts/UI/Journal/JournalEquipmentPage.cs) | The Equipment page: locked slots, figure and footer |
| [JournalCharacterPage.cs](../Assets/Scripts/UI/Journal/JournalCharacterPage.cs) | Both pages of the Character section, read from the player's `CharacterSheet` |
| [JournalCraftingPage.cs](../Assets/Scripts/UI/Journal/JournalCraftingPage.cs) | Both pages of the Crafting section. `JournalItemSlot` is a slot that only shows an item |
| [JournalSkillsPage.cs](../Assets/Scripts/UI/Journal/JournalSkillsPage.cs) | Both pages of the Skills section, read from the player's `CharacterSheet` |
| [JournalSkillTreePage.cs](../Assets/Scripts/UI/Journal/JournalSkillTreePage.cs) | Both pages of a skill tree. `JournalSkillNodeButton` is a node of the left page |
| [SkillUI.cs](../Assets/Scripts/UI/SkillUI.cs) | Name, description, icon and star of a skill, the same for the nodes of its tree, and the skills in alphabetical order. Character Creation and Select World use it too |
| [JournalArt.cs](../Assets/Scripts/UI/Journal/JournalArt.cs) | Names of the pictures, colors, and the functions that create pictures, texts, buttons and slot grids |
| [UITheme.cs](../Assets/Scripts/UI/UITheme.cs) | The current theme: `GetSprite` and `GetColor`, for every UI of the game |
| [JournalHoverText.cs](../Assets/Scripts/UI/Journal/JournalHoverText.cs) | Shows a text in the tooltip for things that aren't item slots |
| [PlayerInventoryManager.cs](../Assets/Scripts/Player/PlayerInventoryManager.cs) | Owns the items, the slots and every rule about moving them |
| [ContainerInventoryManager.cs](../Assets/Scripts/Inventory/ContainerInventoryManager.cs) | The page of an open container |

- **Changing section** always goes through `PlayerInventoryManager.ShowSection`. Before showing Crafting, Character or Skills, which have no slots, it puts the held item back: in the slot it came from, then in an empty one, then on stacks of the same item. If nothing has room, the section doesn't change, so no item is lost.
- **A new theme or language**, saved in Options inside a world, builds the whole journal again (`PlayerInventoryManager.Rebuild`). What `Build` creates must be destroyed there.
- **Slots aren't drawn while the journal is closed** when the Server sends the inventory (`PlayerInventoryManager.LoadFromBytes`). `MainControllerManager.OpenUI` draws all of them, so anything else that shows the journal must call `ReloadInventory`.
- **Refreshing**: pages are written again only after `JournalUI.MarkDirty` (an item slot was drawn, `PLAYERBARS` or a new sheet arrived). Code that changes something a page shows must call `PlayerInventoryManager.RefreshJournal`.
- **Slots** all come from `PlayerInventoryManager.CreateSlot`: a frame that receives the clicks, with the icon and the amount inside. The frame lights up when hovered, and turns red if the held item can't go there. Slots of the action hotbar have their own dark frames with gold borders.
- **Durability**: `DurabilityBar` draws a vertical bar on the left side of the icon of every weapon that wears out, in the journal, containers and both hotbars. It uses the theme's `progress` color, and below 20% it blinks in `alert`. Code that draws a slot calls `DurabilityBar.Show(icon, weapon)`, which makes the bar when it's needed and hides it otherwise. Actions give their weapon in `EntityActionBehaviour.GetShownWeapon`: the Normal Attack gives the equipped one, which is how players see it while playing. The tooltip shows the number. `HUDMessage` says once when a weapon crosses 20% and when it breaks (`Client.WeaponWear`).
- **Strength bonus**: it's what the Normal Attack adds to the main weapon (`EA_EquipmentBehaviour.EstimateNormalAttack`, also used by the action's tooltip). It's written under the hand that holds that weapon, which can be either one.
- **Sort** (`SortBag`) merges stacks, then orders them alphabetically by their name in the current language (its `culture` decides where accented letters go), with the biggest stacks of an item first. Actions linked to an item follow it. It does nothing while an item is held.

## Art

The sprites are in `Resources/UI/Themes/`, in one folder per theme. `wood` has all of them, and the other themes only have the ones that change ([SOP](../SOPs/add_new_ui_theme.md)). They're placeholders: to use final art, **replace a PNG and keep its name and size**, and its `.meta` keeps the import settings.

### The grain of the blocks

The surfaces of the pictures come from the block textures, so the UI matches the world: bark on the wood, Cobblestone on the metal, Limestone on the paper, Hell Marble on the red buttons. [ui_grain.py](../DevScripts/Art/ui_grain.py) paints them:

1. The **shapes** are flat pictures, with one color per surface, in `DevScripts/Art/ui_flat/<theme>/`.
2. In the script, every flat color belongs to a **material** of its theme: a base color, a block texture and how strong its grain is.
3. `python DevScripts/Art/ui_grain.py` writes the result over the theme's folder. With a theme and a folder, it writes there instead, to look at it first.

To change a shape, draw over the flat picture. To change a surface, change the material. Then run the script again. **What is drawn straight over a picture of the theme is lost when the script runs**, so final art drawn by hand must have its flat picture deleted from `ui_flat`.

`background`, `figure`, `figure_guides`, `equip_*`, `hotbar_selected` and the pictures of the action slots have no grain and no flat picture.

Art is drawn at half size. The settings (50 pixels per unit, Point filter, no mipmaps, no compression) show each pixel as 2x2 units of the 1920x1080 design, the same as the 32x32 item icons.

| File | Size (px) | Used for |
|---|---|---|
| `background` | 960x720 | Behind the journal, see-through and darker at the edges. Covers screens from 21:9 to 4:3 |
| `book` | 780x395 | The open book with its cover |
| `tray` | 404x95 | Behind both hotbars |
| `figure` | 96x220 | The painted figure, on the Equipment page and in the portrait |
| `figure_ring`, `figure_guides` | 238x250 | The circle behind the figure, and the lines from the slots to it |
| `portrait_frame` | 112x228 | Frame of the portrait |
| `slot`, `slot_hover`, `slot_locked`, `slot_refused` | 40x40 | Slot frames. The icon covers the 32x32 in the middle |
| `slot_action`, `slot_action_hover`, `slot_action_refused` | 40x40 | The same, for the action hotbar |
| `hotbar`, `hotbar_action` | 480x48 | The hotbars shown while playing: nine 48x48 slots, 54 px apart |
| `hotbar_selected`, `hotbar_action_selected` | 48x48 | Frame of the selected slot of each one, empty inside |
| `equip_helmet`, `equip_cape`, `equip_armor`, `equip_legs`, `equip_boots`, `equip_amulet`, `equip_ring` | 32x32 | Pictures of the locked slots |
| `tab`, `tab_hover`, `tab_open` | 44x44 | Section tabs. Any size: 6 px borders around a 32x32 middle that repeats |
| `button`, `button_hover`, `button_pressed` | 44x44 | Page buttons. The same borders and middle |
| `tooltip` | 44x44 | Tooltip box, and the box of the clock while playing (`TimerUpdate`). The same borders and middle |
| `bookmark`, `bookmark_hover` | 280x46 | Options of the [Main Menu](Main_Menu.md), in the colors of the tabs. 45 px of the right end are past the edge of the screen |

Tabs, buttons and boxes must be drawn with `JournalArt.Stretch`, which repeats their middle (`Image.Type.Tiled`). `Sliced` would smear their grain. Their left and right sides, and their top and bottom, must meet without a visible line. Their flat pictures are 18x18, and the script makes them grow.

The pictures of the empty hands are `Resources/Inventory/right_hand_slot.png` and `left_hand_slot.png` (32x32).

**Style rules**, taken from the item icons:

- Use the colors of the icons: Chest and Wood Planks for wood, Stone for metal, Torch and Hell Marble for reds.
- Faces lit from the top left, with the grain of a block of the game. Weak behind texts, and almost none in item slots, so icons stay clear. No gradients, dithering or glow.
- Muted colors, about as bright as the blocks. Paper is old and dark, with calm pages and rougher edges. Texts on it need a contrast of at least 4.5.
- Thin outlines in a dark tint of the piece's own color.
- Each theme has its own slot color. It can be dark, but never black or gray: on near-black slots, the edges of 42 of the 83 item icons disappear.
- Action slots are dark with a gold frame in every theme, and item slots never have a gold frame.

| Theme | Slot color | Item icons whose edges blend in, of 83 |
|---|---|---|
| Wood | Sand `#ddbe88` | 0 |
| Leather | Olive `#66522a` | 2 |
| Steel | Ice blue `#a3bcd1` | 1 |
| Gold | Green `#264e3f` | 2 |
| Crimson | Wine `#7d1628` | 5 |
| Ink | Deep blue `#1b3865` | 2 |

## Skill logos

Every skill has two pictures in `Resources/UI/Skills/`, named like its `SkillType`. The Skills section shows the icons. **Nothing shows the logos**: skill trees have the same plain pages for every skill.

- `Logos/<SKILL>` (320x320) was made to go faded behind the whole open book, with the texts over it.
- `Icons/<SKILL>` (32x32) is the skill's icon. It's drawn on its own, with fewer details.
- `Nodes/` (44x44, and 50x50 for the stars of Prodigies) has the frames of the nodes of skill trees, and `Prodigies/` (20x20) the icons of Prodigies. Both are drawn by [skill_nodes.py](../DevScripts/Art/skill_nodes.py).
- `Marks/main` and `Marks/secondary` (11x11) are the stars of the main and secondary skills. They're drawn by hand, not by the script.

They're the same in every theme, so they don't go through `UITheme`. They have the same import settings as the rest of the journal's art.

[skill_logos.py](../DevScripts/Art/skill_logos/skill_logos.py) draws them. To change one, change its function in the `designs_*.py` files and run `python DevScripts/Art/skill_logos/skill_logos.py <SKILL>`. **What is drawn straight over a picture is lost when the script runs.**

Over a logo, only the theme's `text` color stays easy to read: `label` and `value` don't. This is the strongest opacity (%) that keeps a contrast of 4.5 with `text`, up to 35:

| Skill | Wood, Leather, Gold and Crimson | Steel | Ink |
|---|---|---|---|
| `ALCHEMY` | 28 | 26 | 32 |
| `ARTIFICING` | 24 | 21 | 35 |
| `BLOODMANCY` | 23 | 20 | 35 |
| `CRAFTING` | 25 | 22 | 34 |
| `COMBAT` | 35 | 31 | 35 |
| `CONSTRUCTION` | 35 | 34 | 35 |
| `COOKING` | 22 | 20 | 35 |
| `ENCHANTING` | 27 | 24 | 34 |
| `FARMING` | 34 | 31 | 34 |
| `FISHING` | 30 | 27 | 35 |
| `LEADERSHIP` | 33 | 31 | 35 |
| `MINING` | 29 | 26 | 34 |
| `MOUNTING` | 25 | 23 | 35 |
| `MUSICALITY` | 29 | 26 | 35 |
| `NATURALISM` | 26 | 23 | 35 |
| `SMITHING` | 25 | 23 | 35 |
| `SORCERY` | 29 | 26 | 31 |
| `THIEVERY` | 30 | 28 | 34 |
| `TECHNOLOGY` | 22 | 19 | 35 |
| `TRANSMUTING` | 35 | 35 | 33 |
| `WITCHCRAFT` | 18 | 16 | 35 |

## The hotbars while playing

[PlayerHotbarHandler.cs](../Assets/Scripts/Player/PlayerHotbarHandler.cs) gives them the theme's pictures in `InitiateHotbar`, and centers the icons on the slots. Slots are 108 units apart. Icons are 80x80, bigger than the journal's 64x64, to fill the slot up to its frame. That's 2.5x their size, so at 1080p some of their pixels are wider than others.

## Adding things

- **An equipment slot that works**: add it to the `EQUIPMENT` inventory ([SOP](../SOPs/add_new_inventory.md)), its name to `EQUIPMENT_SLOT_KEYS` in `PlayerInventoryManager`, its place to `JournalEquipmentPage`, and remove its locked picture there.
- **A section**: add it to `JournalSection`, then its tab and pages in `JournalUI` (`Build`, `BuildTabs`, `LateUpdate` and `SetSection`). For a key, see [Controls.md](Controls.md).
- **A skill tree**: it only needs its file, see the [SOP](../SOPs/add_new_skill_tree.md).
- **A text**: every text is a `journal.*` key in `ui.json`, needed in every language. Tabs grow with their word, and other texts shrink to 60% before they're cut.

## Screen sizes

The Canvas is always 1920 units wide, so ultrawide screens have less than 1080 units of height. The journal shrinks to fit them, and the held item shrinks with it. Pixels are perfectly even at 1080p and 4K.

## Cost

Nothing while closed. While open: one draw per item shown, since each icon has its own material, plus about 10 to 20 for the book, frames and texts, which share sprites, and the see-through background, which covers the screen once. The textures take about 6 MB, for the current theme only.
