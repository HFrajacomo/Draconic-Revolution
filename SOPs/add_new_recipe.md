# [SOP] Adding a New Recipe

A recipe turns items into another item, in the Crafting tab of the journal or in a crafting station. How crafting works is in [Game Details/Crafting.md](../Game%20Details/Crafting.md). The Server refuses to craft recipes that it doesn't have.

## Step 1: Create its JSON

Copy `Assets/Resources/Crafting/BASE_Torch.json` to `<codename>.json` in the same folder. Its material accepts any stick (see [General recipes](#general-recipes)): for an exact item, replace its `family` and `form` with `"item": "<codename of the item>"`. Name the file after what it makes, like `BASE_Torch`. If an item has two recipes, give the second one a longer name, like `BASE_Torch_From_Pine`.

| Field | What it is |
|---|---|
| `name` | Optional. Leave it `""` to use the name of the item it makes, already translated. Give it one only to tell apart two recipes of the same item. Required if the output has a family |
| `stations` | Where it can be crafted: tags of `STATION_LIST.txt`, written exactly like there. `Free Crafting` is the journal. It can have several |
| `craftingTime` | Seconds that one craft takes, at least 0.1 |
| `materials` | From 1 to 4 different items that one craft spends, each with its `item` (codename of `ITEM_LIST.txt`) and `amount` |
| `output` | The item that one craft makes, and its `amount`. More than a stack is split into several |

Keep the comments of the file: every field has one.

### General recipes

To make a recipe work with every rock or every wood, copy `BASE_Pebbles.json` instead. A material or the output then has a `family` and a `form` of `Assets/Resources/Crafting/FAMILIES.json` in the place of `item`:

| To make | Write | What the player gets |
|---|---|---|
| Something of the same kind as the material, like 3 pebbles from any rock | A family in the material **and** in the output | A line of slots to pick the rock. Rocks never mix |
| Always the same item, like a Chest from any planks | A family in the material, and an `item` in the output | One material called "Any planks". Planks mix freely |

A Chest from 8 of any planks:

```json
"name": "",
"stations": ["Free Crafting"],
"craftingTime": 2.0,
"materials": [
	{"family": "Wood", "form": "planks", "amount": 8}
],
"output": {"item": "BASE_Chest", "amount": 1}
```

- A recipe whose output has a family needs a `name`, can have up to 3 materials, and up to 9 kinds to pick from.
- Kinds without one of the forms that the recipe uses (`""` in the table) are left out.

### Adding to a family

- **A new rock or wood:** add a line to its family in `FAMILIES.json`, with an item for each form, in the order of `forms`. Write `""` for a form that it doesn't have. Every general recipe includes it.
- **A new form or family:** add it to `forms`, with an item in every line. Then add its name for mixed materials, like "Any planks", to `ui.json` in every language: `crafting.any.<family>.<form>`, in lowercase.

## Step 2: Register it

Add `<codename>` on its own line in `Assets/Resources/Crafting/RECIPE_LIST.txt`. The order doesn't matter, since the game sorts recipes.

## Step 3: Translate its name, only if it has one

Add `"recipe.<codename>.name"` to `Assets/Resources/Localization/<code>/recipes.json` in every language other than English. If the file doesn't exist yet, create it like `biomes.json`. Then run:

```
python DevScripts/Localization/localization_check.py
```

## Step 4: Test it

1. Play from the `Loader` scene. A mistake in a recipe is written in the Console as `[RecipeLoader] <codename> ...`.
2. Enter a world and press **K**.
3. Craft one, then several, and check the amounts that are spent and made.

It needs a new **Client build and Server build**, singleplayer included. Until both are made, new and changed recipes are refused with "The server doesn't have this recipe".
