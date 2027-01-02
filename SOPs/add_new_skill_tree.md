# Add a new skill tree, or a node

How skill trees work: [Skills.md](../Game%20Details/Skills.md).

## A tree

1. Create `Assets/Resources/Skills/<SKILL>.json`, named like the skill in `SkillType`. Copy the header comment and the comments of the first node from `MINING.json`.
2. Write the nodes in the order of their levels.
3. Add `<SKILL>` to `Assets/Resources/Skills/SKILL_LIST.txt`.

The skill stops saying "Unavailable" in the journal, and clicking it opens the tree.

## A node

| Field | What it is |
|---|---|
| `id` | Its name in the code and in its texts. Never repeated in the tree |
| `level` | The level of the skill that gives it, from 1 to 100 |
| `type` | `PASSIVE` or `ACTIVE` |
| `icon` | The item whose picture it shows |
| `blocks` | The blocks that only drop for players with the node. A block can only be in one node of the game, and can't have a `customBreak` or a `customPlace` |
| `exp` | The EXP for breaking one of those blocks. The ones placed by players give none |
| `action` | `ACTIVE` only: the action that goes to the action hotbar |

**A new ore** needs a node in `MINING.json`. Without it, anyone can extract the ore, and it gives no EXP.

**A block that gives light** needs 16 added to its `luminosity`, like the 31 of Sunstone, or it goes dark when a player places it. See Light in [add_new_block.md](add_new_block.md#light-optional).

## Texts

A node that only lets the player extract something needs no texts: it uses the name of its `icon` and a description that is the same for all of them. Any other node needs these keys in the `ui.json` of every language:

```
"skill_tree.<skill>.<id>.name": "...",
"skill_tree.<skill>.<id>.description": "...",
```

Then run `python DevScripts/Localization/localization_check.py`.

## An active node

1. Create its action in `Assets/Resources/Actions/` and add it to `ACTION_LIST.txt`. It needs `"connectedToStack": false`, and `EA_SkillBehaviour` in `onIconDraw` and `onTooltip`.
2. Put the name of the action in the node's `action`.
3. Make the Server refuse the action when the player doesn't have the node: see [Active nodes](../Game%20Details/Skills.md#active-nodes).

## Test

The game closes when a tree has a mistake, and the Console says which one. **Make a new Client build and a new Server build**: both read these files.
