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
| BLOCK | Placeable building blocks, and ore blocks | "Block", in brown |
| MATERIAL | Crafting materials, like the magic crystals | "Material", in light blue |
| ORE | Ores: the minerals that ore blocks drop | "Ore", in grey-blue |
| WEAPON | Weapons and tools, and the Torch | "Weapon", in red-orange. Weapons and SubWeapons also list their `damage`, `impact` and durability |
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

### Durability (Weapons and SubWeapons)

```json
    "hasDurability": true,
    // Weapon
    "maxDurability": 30000,
```

Each hit takes the damage of the attack from the weapon, before the target's defenses. With 100 damage, 30000 lasts up to 300 hits. At 0 the weapon stays, but adds no damage and isn't a tool. Use `"hasDurability": false` for what never wears out, like the Torch and anything else that stacks: a stack has a single durability. Saves keep what was lost, so `maxDurability` can change at any time. See [Combat.md](../Game%20Details/Combat.md#weapon-durability).

### Throwable Items

A regular item (`memoryType` 1, not Weapons or SubWeapons) can be thrown by the player from the action hotbar: Left Click throws it and holding Right Click raises the arm and shows where it lands. The item is seen in the hand, with its icon, until it flies. It needs two things in its JSON:

```json
    "throwAttack": "BASE_PebbleThrow"           // Attack of Combat/Attacks/ATTACK_LIST.txt made by throwing it, with the action BASE_ThrowItem
```
```json
--->Behaviours
{
    "onCreateAction": "IT_GetItemActionBehaviour"
}
--->IT_GetItemActionBehaviour
{
    "name": "BASE_ThrowItem"
}
```

The attack has the damage, the range and the time between throws. Several items can share one, like the four pebbles. To make a new one, see "Items thrown by players" in `add_new_attack.md`. The game refuses to load an item whose `throwAttack` isn't in the list, or doesn't have a `Projectile` delivery with `thrownItem`.

Actions that throw have a red square behind their item, and the ones that place blocks a blue one: the `symbol` of `EA_ItemUIBehaviour`, in the action's JSON.

An item has one action, so a block that can be thrown is only placed from the normal hotbar (`onUseClient`).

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

**Pickaxes** work like this: they all share the model and the texture `BASE_Pickaxe`, which isn't an item. To add one in another metal:
1. Copy `BASE_Iron_Pickaxe.json`, and change `codename`, `name` and `_Color`. The metal of the texture is light gray, so a vivid color needs values a bit above 1, up to about 1.25, like the ones of `BASE_Copper_Pickaxe`.
2. Copy its icon and multiply the gray pixels (the head) by the same color. Leave the handle as it is, and keep the outline a very dark shade of the metal.
3. Register it, translate its name, and add its recipe (`SOPs/add_new_recipe.md`).

## Registering the Item

Open the *Assets\Resources\Textures\Items\ITEM_LIST.txt* file and append your item's name to the end of the file. This tells Draconic Revolution that this item is registered and ready to be processed in the game. Items that are not registered in this file are considered "work in progress" and will not be imported.

## Ores

An ore has two items:

| Codename | Name | What it is |
|:--:|:--:|:--:|
| `BASE_<Ore>_Ore` | Iron Ore | The mineral. It can't be placed, so its `--->Behaviours` section is `{}`. `tooltipType` is `ORE` |
| `BASE_<Ore>_Ore_Block` | Iron Ore Block | Places the block of the same codename. `tooltipType` is `BLOCK` |

The block drops the mineral, with the `droppedItem` of its `VX_BreakDropItemBehaviour`. Draconium and Iridium only have the mineral for now.

The minerals of gems don't have "Ore" in their names: `BASE_Quartz`, `BASE_Ruby`, `BASE_Emerald` and `BASE_Diamond`. Their blocks do, like `BASE_Ruby_Ore_Block`.

To spawn in the world, the ore needs veins: structures in `Assets/Resources/World Generation/Structures/Standalone/`, registered in `STRUCTURE_LIST.txt` and spawned by a group of `STRUCTUREGROUPS.json` that the biomes list. Their `blockdata_raw` has the voxels in the order height, X, Z, written with the code of each block: its position in `BLOCK_LIST.txt`, from 0, counting only the entries that have a JSON file. Blocks listed in `structureArray` (`Compression.cs`), like air, are followed by how many there are in a row. Any other block, like Mithril, is written once per voxel. If you change `structureArray`, change `STRUCTURE_PALETTE` (`DevScripts/Code Gen/patch_structure_generator.py`) too, and the structures that use the block.

Caves are made of ores too, so also add the block to `naturalBlocks` in `Resources/Audio/AMBIENT_SOUNDS.json`.

## Adding it to a Family

If the item is a form of a rock or of a wood, like its block, planks or pebble, add it to `Assets/Resources/Crafting/FAMILIES.json`, so general crafting recipes include it. See `SOPs/add_new_recipe.md`.

## Translating the Name (Optional)

The item's `"name"` is its English name, and it is shown in every language that has no translation for it. To translate it, add a line `"item.<codename>.name": "<translated name>"` to `Assets/Resources/Localization/<code>/items.json` of each other language (pt-BR, es...), in the section of its tooltip type. A description can be translated the same way with `item.<codename>.description`. Don't add the item to an English table: English comes from the JSON.

`python DevScripts/Localization/localization_check.py` lists every item that a language hasn't translated yet, with its English name. See `SOPs/add_new_language.md`.
