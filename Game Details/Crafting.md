# Crafting

Players craft in the **Crafting** tab of the [journal](Journal_UI.md) (key **K**). Recipes say where they can be crafted, so stations added later reuse the same page and rules. The Client does the crafts, and the Server confirms each recipe first (see [The Server](#the-server)).

## What the player sees

| Left page | Right page |
|---|---|
| Every recipe of the station: name, time, materials and what it makes. The ones that can be crafted now come first, and each group is in the alphabetical order of the player's language | The picked recipe in large, what the player has and needs of each material, how many to craft, **Craft** and the progress bar |

The **search** at the top of the left page shows only the recipes with the typed text in their name, in the name of what they make or in the name of a material. So "planks" finds both how to make them and what they're used for.

A **general recipe** has one row for a whole family of items, like Pebbles for every rock. The right page then has a line of slots, **Made from**, to pick the kind (see [General recipes](#general-recipes)).

Slots of recipes only show items. Nothing can be taken from them.

## Rules

- **Materials** come from the backpack, then other storages, and the hotbar last. Equipped items are never used.
- **How many** goes from 1 to what the materials are enough for, up to 999. It counts crafts, not items: 3 crafts of a recipe that makes 4 give 12.
- **The bar fills once per craft.** Each time it fills, the materials of that craft are spent and its items arrive.
- **The Server is asked first.** Nothing starts, and nothing is spent, if it doesn't have the same recipe.
- **While crafting**, or while the Server is asked, no other recipe or amount can be picked, rows don't move, and Craft becomes Stop.
- **Leaving stops it**: closing the journal, another tab, a container or dying. The crafts that ended stay, and the current one costs nothing.
- **Searching** ignores case and accents (`SearchText`). It only hides rows: the picked recipe stays on the right page and an order keeps going. Leaving the tab empties it.
- **While typing** in the search or in the amount, the keys of the game are off, so letters don't walk, drop items or close the journal. Esc still closes it.
- **What is seen and heard**: while an order runs, the player's third-person model plays the `Crafting` state and `crafting_in_progress` in loop. `crafting_done` plays once, when the whole order ends, and never when it's stopped. Other players see and hear it too, up to 16 blocks away.
- **No room**: Craft is off when the items of the whole order don't fit, counting the room that the materials leave. It's checked again when each craft ends, so nothing is ever lost.

## General recipes

A material or an output can be a form of a **family** (`FAMILIES.json`) instead of an item. Families are tables: the family Rock has a line for each rock, with its block, bricks and pebble. What the recipe makes decides how it works:

| The output is | Example | What happens |
|---|---|---|
| A form of a family | Rock block → 3 Rock pebbles | The player picks the kind, and only that kind is spent. Kinds without one of the forms that the recipe uses are left out |
| An item | 8 of any planks → Chest | Every kind counts, and they mix freely. They're spent in the order of the slots, like any material. There's nothing to pick, and the material is called "Any planks" |

- `RecipeLoader` turns the first kind into a normal `CraftingRecipe` for each kind, together in a `RecipeGroup`, which is what a row shows. So everything after it (`CraftingInventory`, `CraftingProcess`) works with one exact recipe.
- In the second kind, the `RecipeItem` accepts several items (`GetIDs`, `Accepts`), and its slot shows the first one that the player has.
- A recipe can have both: materials of the family of the output follow the picked kind, and materials of other families mix.
- The row shows the first kind that can be crafted until the player picks one, changes the amount or starts an order. Then it stays on that kind until the page is hidden, even when its materials run out. It counts as craftable if any of its kinds is.
- The line of kinds takes the room of a material: up to 9 kinds (`RecipeLoader.MAX_KINDS`) and 3 materials (`MAX_KIND_MATERIALS`).

## Files

| File | What it does |
|---|---|
| `Resources/Crafting/RECIPE_LIST.txt` and `<codename>.json` | The recipes ([SOP](../SOPs/add_new_recipe.md)) |
| `Resources/Crafting/STATION_LIST.txt` | The tags of the places where recipes are crafted. A recipe with any other tag is an error at boot |
| `Resources/Crafting/FAMILIES.json` | The families of items that general recipes use |
| [RecipeLoader.cs](../Assets/Scripts/Loading/RecipeLoader.cs) | Reads and checks them all. `GetRecipes(tag)` |
| [RecipeGroup.cs](../Assets/Scripts/Crafting/RecipeGroup.cs), [ItemFamily.cs](../Assets/Scripts/Crafting/ItemFamily.cs) | What a row shows: a recipe, or one for each kind of a family. And the table of a family |
| [CraftingInventory.cs](../Assets/Scripts/Crafting/CraftingInventory.cs) | Counts materials, tells if an order fits (`Fits`), and does one craft (`Craft`) |
| [CraftingProcess.cs](../Assets/Scripts/Crafting/CraftingProcess.cs) | An order: the recipe, how many, and the time. It knows nothing about the UI |
| [CraftingPermission.cs](../Assets/Scripts/Crafting/CraftingPermission.cs) | Asks the Server if it has the recipe. Used by the page that shows |
| [CraftingEffects.cs](../Assets/Scripts/Crafting/CraftingEffects.cs) | The animation and sounds of an order, for the player and for everyone who sees them |
| [JournalCraftingPage.cs](../Assets/Scripts/UI/Journal/JournalCraftingPage.cs) | Both pages, with the line of kinds (`KindPicker`). Its `OnDisable` is what stops an order when the player leaves |
| [JournalRecipeRow.cs](../Assets/Scripts/UI/Journal/JournalRecipeRow.cs), [JournalItemSlot.cs](../Assets/Scripts/UI/Journal/JournalItemSlot.cs) | A row of the list, and a slot that only shows an item |
| [SearchText.cs](../Assets/Scripts/UI/Util/SearchText.cs) | Texts without case and accents, to be compared by a search |

- `Fits` does the crafts over a copy of the slots. It must use the slots in the same order as `PlayerInventoryManager.StoreInPlayer`, so **change both together**.
- Any text field shown inside a world must say when it's being typed in with `MainControllerManager.SetTyping`, every frame while its page is visible, and `SetTyping(false)` when the page is hidden, as `JournalCraftingPage` does. The input is given back only after the Admin Console or the death screen are gone.
- The page is written again only when the inventories change (`JournalUI.MarkDirty`). While crafting, only the bar and the time left change every frame.

## Animation and sounds

- **Animation**: the action `Action - Crafting` of `Characters.blend`, played by the state `Crafting` of `Resources/Animations/BASE_Character/`. After changing it, export the FBX with `DevScripts/Characters/export_characters.py` and run *Editor Tools > Animations > Build Controllers*. `PlayerActionController.SetCrafting` starts and stops it. It uses the base layer, so a player who walks while crafting moves the legs and keeps working with the hands. Attacks, sheathing and style changes beat it, and it plays again after them.
- **Sounds**: `StreamingAssets/Audio/sfx_3d/`, registered in `SOUNDS_LIST.json`. They're attached to the player with `SFXLoader`, and `ENTITYSFX` takes them to the other clients. The Server remembers the one in loop, so a player who arrives in the middle of an order hears it.
- They follow the page, not the station, so future stations have them without extra work.

## The Server

**It confirms recipes.** The Server loads the same recipes as the Client. Before an order starts, the Client sends the recipe in a `CRAFTREQUEST`, and the Server answers with a `CRAFTANSWER`. It only says no when a fake recipe was injected into the Client, or when the two are different versions. Then nothing is crafted, the page says so, and the Server logs the player and the recipe.

- The recipe is sent as its **signature** (`CraftingRecipe.GetSignature`), a text with everything that matters: codename, stations, time, materials, output and amounts. So a real name with other amounts is refused too. It has codenames and not IDs, since those can change between versions. The Server looks it up among the signatures of all its recipes (`RecipeLoader.IsRecipe`). Every kind of a general recipe has its own.
- **A new field of recipes that changes what is crafted must be in the signature**, or the Server won't notice when it's different.
- It's asked once per order, not per craft: recipes can't change while the Server runs. The materials and the room are checked again when the answer arrives.
- The page only says that it's waiting after half a second. After 5 seconds without an answer the order is cancelled, which is what happens with Servers older than this.
- Hiding the page cancels the question, and a late answer is ignored.

**It doesn't do the crafts.** The Client spends the materials and sends its inventory (`SENDINVENTORY`), as with every other change to it. The Server stores what it receives and doesn't check it, so a Client with modified code could skip the question and cheat, as it already can when moving items. If inventories move to the Server one day, `CraftingInventory.Craft` is the only method to change.

If the Server sends a pickup in the same instant a craft ends, one of the two can overwrite the other. Every change to the inventory has this problem today.

## Adding a crafting station

1. Add its tag to `STATION_LIST.txt`, and its name to `ui.json` in every language: `crafting.station.<tag in lowercase, joined by _>`.
2. Add the tag to the `stations` of its recipes.
3. Create its pages with `JournalCraftingPage.Create`, giving it the tag, and call its `Refresh` when the inventories change, as `JournalUI` does for Free Crafting.
4. Put away what the cursor holds before showing it, as `PlayerInventoryManager.ShowSection` does: the page has no slots to put items in.

## Cost

Nothing while the tab is closed, and one small message and its answer per order. While open, about one draw per different icon that is visible. Every change to the inventory counts the items once and checks every recipe of the station, and every kind of the general ones.
