
# [SOP] Adding New Blocks

## Overview

In order to add new blocks to Draconic Revolution, there are a few things to keep in mind.
Let's go through some of those.

## Block Types

The first thing you should realize is that blocks are assigned categories depending on the material property.
The properties (at the moment) are:

1. Fully Opaque
2. Transparent
3. Special

To give a few examples, let's say you made a new Stone block. That block is opaque, therefore, falls under category 1. If you made some new Leaves, that's a transparent block and falls under category 2.
Now, blocks complex enough to require a shader of their own fall under the special category. Some special blocks include Water and Ice.

If you are dealing with category 1 and 2, then skip to their very own sections below. If you are dealing with a special block, then I'm sorry, but this SOP is not for you. Ask your Shader Artist for some help!

## Storing the Texture

If the block you are creating is fully opaque, then create the 32x32 texture for it and put it in the *Assets\Resources\Textures\Voxels\Blocks* folder. The name must match the naming convention of the other files.

## Assign Block Behaviour and Information

Along with the texture, you must create a JSON file with the same name as the texture. This file will contain all data for that specific block and its behaviour. Ask help from a Programmer to help you create the block behaviour.

## Registering the Block

Open the *Assets\Resources\Textures\Voxels\Blocks\BLOCK_LIST.txt* file and append your block's name to the end of the file. This tells Draconic Revolution that this block is registered and ready to be processed in the game. Blocks that are not registered in this file are considered "work in progress" and will not be imported.

## Registering Normal Map (Optional)

In this version of Draconic Revolution, normal maps are generated from the texture. But you can adjust the normal intensity in the *Assets\Resources\Textures\Voxels\Blocks\NORMAL_INTENSITY.txt*. In this file, you can reference the block id, followed by a tab and the normal intensity. It is recommended to keep values in-between 0 and 2. If a block has no entry in the normal intensity, that means its intensity is 1.

## Making the Block Rotatable (Optional)

Blocks like logs can point along the Y, X or Z axis. To do that, in the block's JSON:

1. Set `"needsRotation": true`.
2. Add `"onPlayerPlace": "VX_PlaceAxisBehaviour"` to its behaviours, with its section:

```
--->VX_PlaceAxisBehaviour
{
    "uprightPitch": 45
}
```

When placed, the block points up if the player is looking at least `uprightPitch` degrees up or down. Otherwise, it lies along their view (X or Z). The clicked face doesn't matter.

The axis is kept in bits 1 and 2 of the state (0 = Y, 1 = X, 2 = Z), so `state = axis*2 + first bit`. The first bit is free for other behaviours of the block, like the placed flag of logs. Leaves use the first bit the same way: on, they opt out of tree felling and leaf decay (leaves placed by a player, and the leaves of bushes). The Server also turns it on for every block of a skill tree that a player places (`PlacedFlag`, see [Skills.md](../Game%20Details/Skills.md#extracting-blocks)). Other behaviours must not use the rest of the state. Structures can use these states in `statedata_raw`, and they are turned along with the structure.

## Light (Optional)

`luminosity` in the block's JSON has two numbers in one: `light + 16 * last state`.

- **Light**, from 0 to 15: how strong it is.
- **Last state**, from 0 to 15: the block only gives light in states from 0 to this one.

Lava has 15: full light, only in state 0. Sunstone has 31 (15 + 16 * 1): full light in states 0 and 1, because state 1 is a Sunstone placed by a player. Any block of a skill tree that gives light needs this, and the game doesn't open without it.

## Natural Rotation (Optional)

A big flat area of one block shows its top texture repeating on every voxel. To hide that, set `"naturallyRotated": true` in the block's JSON. The top face of each voxel is then turned by 0, 90, 180 or 270 degrees, picked from its world X and Z. Sides and bottom don't change.

- Only for blocks with `"shaderIndex": 0` (OPAQUE) and without `needsRotation`. On any other block, the flag is ignored with an error in the console.
- The turn doesn't depend on the World Seed: the same X and Z look the same in every world. Every block of a vertical column turns the same way.
- Use it only for top textures with no direction, like grass, sand, dirt or natural stone. Textures with a pattern that must line up, like bricks, tiles or planks, would point every way.
- Item icons, held and dropped blocks and damage cracks aren't turned.

## Ground Cover

Ground Cover is a texture lying on the ground with a little thickness, like the sticks under trees. Players walk through it. Copy `BASE_Wood_Stick.json` and change:

```
"shaderIndex": 9,
"tileVariations": ["BASE_Wood_Stick_1", "BASE_Wood_Stick_2"]
```

- `tileVariations` needs at least one texture. Each voxel picks one from its world X and Z, and is also turned by 0, 90, 180 or 270 degrees. There's no `tileTop`, `tileSide` or `tileBottom`.
- Each texture is a 32x32 PNG seen from above, with its `-PBR` version. Pixels are either opaque or transparent, with no soft edges. The game makes the side walls from the outline, so keep it simple: stray pixels and noisy edges make it more expensive to draw.
- Keep `"solid": false`, `"transparent": true` and `"affectLight": false`.
- Keep `VX_GroundSupportBehaviour` in `placementRule` and `onBlockUpdate`, or it can float.
- Keep the hitbox low (0.05), so the player can aim over it.
- To place it in the world, add a foliage rule to the biomes (see `SOPs/add_new_biome.md`).

See Ground Cover in `Game Details/Chunk_Renderer.md`.

## Custom Hitbox (Optional)

By default, a block is hit by the player's aim (breaking, placing, interacting) as a full 1x1x1 block. **A block without `"hitbox"` in its JSON is always a full block.**

Blocks that don't fill their voxel, like grass blades, slabs or stairs, can list the boxes that are hit instead. Each box goes from `"min"` to `"max"`, in voxel units from 0 to 1, where `[0, 0, 0]` is the corner of the voxel with the lowest X, Y and Z:

```
"hitbox": [{"min": [0.1, 0, 0.1], "max": [0.9, 0.45, 0.9]}]
```

A slab would be `[{"min": [0, 0, 0], "max": [1, 0.5, 1]}]`, and a block can list several boxes. Aiming at the empty part of the voxel goes through it, to whatever is behind. Boxes outside 0 to 1, or with a min not smaller than its max, are ignored with an error in the console. The hitbox only changes the aim for now: it doesn't rotate with `needsRotation` and doesn't change the collision. Objects don't use it, since their hitbox is the `Hitbox` mesh of their model.
## Movement Effects (Optional)

A block can change how things move through it. The same numbers move the player (on the client) and monsters (`WalkerBody`, on the Server), so a block is tuned once for both. See `Assets/Scripts/AI/Pathing/VoxelMoveEffects.cs`.

| Behaviour | Applies while | Example |
|---|---|---|
| `VX_PlayerMovementStepMultiplyBehaviour` in `onPlayerStepEnter` and `onPlayerStepExit` | Standing on the block. It lasts while airborne, until landing on another block or entering a liquid | `BASE_Ice` |
| `VX_PlayerMovementEnterMultiplyBehaviour` in `onPlayerBodyEnter`/`onPlayerHeadEnter`, with `VX_PlayerMovementExitMultiplyBehaviour` in `onPlayerBodyExit`/`onPlayerHeadExit` | The body or head is inside the block (it must not be collidable). `"onlyApplyOnce": true` counts it once when both are in it | `BASE_Leaves` |
| `VX_LiquidBehaviour` in `onPlayerBodyEnter` | Inside the liquid | `BASE_Water`, `BASE_Lava` |

Every value is a multiplier (1 changes nothing). Monsters use these ones:
- **Player movement behaviours:** `maxSpeed` (top speed), `momentumGrowth` (how fast they speed up), `drag` (how fast they slow down: a low value makes them slide), `minimumMomentumToStop` (when they stop dead) and `gravityAcceleration` (gravity and the fastest fall).
- **Liquids:** `onBodyMovementMultiplierMaxSpeed` and `onBodyMovementMultiplierDrag`.

The other values only change the player. Slow or slippery blocks also cost more to walk through for the monster pathfinder, so monsters go around them when the detour is short. Every multiplier must be bigger than 0 (`minimumMomentumToStop` can be 0), or loading stops with a clear message.


## Voxel Defenses (Optional)

Attacks damage a voxel when they hit no entity, and players mine through their swings. A block or object can resist that damage with these optional fields, all 0 by default:

- `physicalDefense`: lowers SLASH, PIERCE and BLUNT damage (× 100 / (100 + defense)).
- `magicalDefense`: lowers MAGIC damage the same way. TRUE damage ignores both.
- `fireResistance`, `coldResistance`, `lightningResistance`, `poisonResistance`, `curseResistance`, `voxelBreakResistance`: percentages taken off the damage of that element (negative values make it take more).

Damage that isn't `VOXEL_BREAK` (the pickaxe's element) is already cut to 10% before these apply (`voxelNonBreakMultiplier` in `COMBAT.json`), and so is the damage of players without the skill level the block needs (`voxelMissingLevelMultiplier`). Indestructible blocks, air and liquids never take damage. See `Game Details/Combat.md`, Voxel damage.

## Sounds

`"soundProfile"` in the block's or object's JSON picks the sounds it makes when entities walk on it and when it's hit, broken or placed:

```
"soundProfile": "Stone"
```

Use the name of a profile of `Assets/Resources/Audio/VOXEL_SOUND_PROFILES.json` (Grass, Grass Blades, Leaves, Sand, Snow, Ice, Wood, Water or Stone). Without it, the voxel is silent. To make a new profile, see `SOPs/add_new_audio.md`.

## Translating the Name (Optional)

Blocks only show their name in the title of an opened container (a chest). A block uses the translation of the item with the same codename (`item.<codename>.name` in `Assets/Resources/Localization/<code>/items.json`), so it usually needs nothing. Only a block whose name differs from its item's needs its own `block.<codename>.name` line in `items.json`. See `SOPs/add_new_item.md`.
