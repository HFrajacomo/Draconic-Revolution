# [SOP] Adding New Items

## Overview

To add new items to the game, the process can be quite simple now. Let's go through some of those.

## Storing the Texture

Create the 32x32 texture for it and put it in the *Assets\Resources\Textures\Items\\* folder. The name must match the naming convention of the other files.

## Assign Item Behaviour and Information

Along with the texture, you must create a JSON file with the same name as the texture. This file will contain all data for that specific block and its behaviour. Ask help from a Programmer to help you create the block behaviour.

### Item Types

The `--->Type` section at the end of the item JSON defines which class the item is deserialized as:

| Type | Description |
|:--:|:--:|
| Item | A regular item |
| Weapon | An item that can be equipped. Requires `weaponType`, which decides its BattleStyle |
| SubWeapon | A weapon that can also be carried in the off-hand (Torch, Book, Lantern...). Unlike Weapons, SubWeapons can stack but can't be refined or enchanted, so they don't have `refineLevel` or `extraEffect` |

### Tooltip Type

Every item must have a `tooltipType`, written after `name`. It decides how the item is shown in the tooltip that appears when the mouse hovers it in an inventory, a hotbar, the equipment slots or a container. The game refuses to load an item without one, or with a value that isn't in the list below:

```json
    "name":  "Dirt",
    "tooltipType": "BLOCK",                     // Tooltip type shown when hovering it in inventories: BLOCK, MATERIAL, ORE, WEAPON, CARRY or CONTAINER
```

| tooltipType | Use it for | Shown as |
|:--:|:--:|:--:|
| BLOCK | Placeable building blocks | "Block", in brown |
| MATERIAL | Crafting materials, like the magic crystals | "Material", in light blue |
| ORE | Ores | "Ore", in grey-blue |
| WEAPON | Weapons and tools, and the Torch | "Weapon", in red-orange. Weapons and SubWeapons also list their `damage` and `impact` |
| CARRY | Items carried in the hands | "Carry", in yellow |
| CONTAINER | Placeable containers that store items, like the Chest | "Container", in teal |

The tooltip only shows information: the type doesn't change how the item behaves. The item's `name` is always shown above its type.

### Memory Type and Stacking

The `memoryType` field defines how the item is saved and sent over the network, so it must match the item type. The game refuses to load an item whose `memoryType` doesn't match:

| Type | memoryType | Stacking |
|:--:|:--:|:--:|
| Item | 1 | `stacksize` can be any value |
| Weapon | 2 | `stacksize` must be 1, since Weapons don't save a quantity |
| SubWeapon | 5 | `stacksize` can be any value (e.g. Torches stack up to 50) |

### SubWeapons (Carry Items)

SubWeapons have two extra rules:

```json
    // Weapon
    "weaponType": "TORCH",
    // SubWeapon
    "carryStyle": "BASE_Torch",
```

| Field | Type | Description |
|:--:|:--:|:--:|
| weaponType | str | (Optional) If set and mapped to a BattleStyle in `BattleStyleDeterminator`, that style is used when the SubWeapon is the only equipped weapon. If empty, the SubWeapon is carry-only and is carried by the Unarmed style when equipped alone |
| carryStyle | str | (Optional) Name of the Third Person Carry Style in *Assets\Resources\CarryStyles\\* used when this item is carried in the off-hand. See the Battle Style SOP |

At least one of the two fields must be set. Two SubWeapons can never be equipped at the same time, and a SubWeapon can only be carried together with a Weapon whose BattleStyle has `allowsCarry` set.

## Held Model (Weapons and SubWeapons)

The model shown in the hand and on the belt comes from the item's BattleStyle or Carry Style (`fbxName`, see the Battle Style SOP). The item chooses its texture and metal colour, so several items can share one model.

**Model:** the Blender files are in *Assets\BlenderFiles\Items*, and the FBX files in *Assets\Resources\ItemModels*.
- Build it from chunky, tapered blocks, like the 3.0 characters, with the shape of the item's icon.
- Put the origin where the hand grips it, with the handle and the blade along Z. Keep the length along Z the longest side, or the automatic slash trail follows the wrong axis.
- Apply the object's scale before exporting: the game ignores it.
- Use a single mesh and a single material slot, and export with Z Forward, Y Up and Apply Transform on.
- In Unity, keep the FBX's **Tangents** (Model tab) on *Calculate Mikktspace*, the default. With *None*, the ambient light of some faces is wrong and flickers as the item moves.

**Texture:** save it in *Assets\Resources\ItemModels\Textures*, named after the item. Its import settings are applied automatically.
- Paint it at **28.8 pixels per Blender unit** (64 per block in game), the characters' pixel size. Start from the icon's colours, with flat colours and few of them.
- Then give it the grain of the blocks, or it looks too flat and bright next to them. Save the flat texture in *DevScripts\Art\item_flat\ItemModels*, add its materials to `ITEMS` in *DevScripts\Art\item_grain.py* (which colours are metal, wood or leather, their new colour, and the block their grain comes from) and run `python DevScripts/Art/item_grain.py`. It writes the texture of the game.
- Keep metal almost gray and its edges the lightest part, and make wood no more saturated than the wood blocks.
- **The script overwrites the textures of the game.** To change one of them, draw over its flat version and run the script again. To paint one by hand instead, remove it from `ITEMS`.
- **Alpha is a mask, not transparency:** 0 marks the metal that the item can colour, and 255 everything else, like wood and leather.

Then add the texture and the colour to the item's file:

```json
--->Attachment
{
    "materials": [
        {
            "material": "BasicTextureWithColor",
            "properties": [
                {"name": "_Color", "type": "color", "colorValue": {"r": 1.0, "g": 1.0, "b": 1.0, "a": 1}},
                {"name": "_Texture", "type": "texture", "textureValue": "BASE_Bastard_Sword"}
            ]
        }
    ]
}
```

`_Color` multiplies the metal, so white shows it as painted. For the same sword in another metal, create another item with the same texture and another `_Color`. If the metal needs its own details, give it its own texture and keep `_Color` white.

## Registering the Item

Open the *Assets\Resources\Textures\Items\ITEM_LIST.txt* file and append your item's name to the end of the file. This tells Draconic Revolution that this item is registered and ready to be processed in the game. Items that are not registered in this file are considered "work in progress" and will not be imported.

## Adding it to a Family

If the item is a form of a rock or of a wood, like its block, planks or pebble, add it to `Assets/Resources/Crafting/FAMILIES.json`, so general crafting recipes include it. See `SOPs/add_new_recipe.md`.

## Translating the Name (Optional)

The item's `"name"` is its English name, and it is shown in every language that has no translation for it. To translate it, add a line `"item.<codename>.name": "<translated name>"` to `Assets/Resources/Localization/<code>/items.json` of each other language (pt-BR, es...), in the section of its tooltip type. A description can be translated the same way with `item.<codename>.description`. Don't add the item to an English table: English comes from the JSON.

`python DevScripts/Localization/localization_check.py` lists every item that a language hasn't translated yet, with its English name. See `SOPs/add_new_language.md`.
