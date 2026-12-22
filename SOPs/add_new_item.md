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

## Registering the Item

Open the *Assets\Resources\Textures\Items\ITEM_LIST.txt* file and append your item's name to the end of the file. This tells Draconic Revolution that this item is registered and ready to be processed in the game. Items that are not registered in this file are considered "work in progress" and will not be imported.

## Translating the Name (Optional)

The item's `"name"` is its English name, and it is shown in every language that has no translation for it. To translate it, add a line `"item.<codename>.name": "<translated name>"` to `Assets/Resources/Localization/<code>/items.json` of each other language (pt-BR, es...), in the section of its tooltip type. A description can be translated the same way with `item.<codename>.description`. Don't add the item to an English table: English comes from the JSON.

`python DevScripts/Localization/localization_check.py` lists every item that a language hasn't translated yet, with its English name. See `SOPs/add_new_language.md`.
