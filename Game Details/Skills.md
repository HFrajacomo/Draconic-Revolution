# Skills

What the level of a skill does. The 21 skills go from level 1 to 100, and their levels and EXP are in the player's `CharacterSheet`. **Only Mining does something for now**, and it's the only one with a skill tree.

## EXP

`SkillExp` holds the level and the EXP gained in that level, which goes back to 0 at every level up. `SkillExp.Add` levels up as many times as the EXP allows and carries over the rest. Only the Server gives EXP: it saves the sheet and sends `SKILLEXP` to the player.

Leveling a skill doesn't raise attributes yet: those are only set in Character Creation.

## Skill trees

A skill tree is a straight line of **nodes** without choices: the player has every node up to its level. Each tree is a commented JSON in `Resources/Skills/`, registered in `SKILL_LIST.txt` and read by [SkillTreeLoader.cs](../Assets/Scripts/Loading/SkillTreeLoader.cs) on both the Client and the Server, so a change needs both builds. Levels are only written there. To add one, see [add_new_skill_tree.md](../SOPs/add_new_skill_tree.md).

| Node | Look | What it does |
|---|---|---|
| `PASSIVE` | Circle | Always works. With `blocks`, it lets the player extract them |
| `ACTIVE` | Square | Gives an action for the action hotbar. No tree has one yet |

## Extracting blocks

When a voxel breaks, `Server.TryExtract` looks for its node:

| Who broke it | Items | EXP |
|---|---|---|
| A player with the node | Drop | The node's `exp`, only if the voxel is natural |
| A player without the node | Nothing | None |
| Anything else, like a monster | Drop only if the node is level 1 | None |
| Anyone, when the voxel is in no node | Drop | None |

**Players without the node deal 10% of their damage to the block** (`voxelMissingLevelMultiplier` in `COMBAT.json`), at least 1 per hit. With a weapon that isn't a pickaxe, it's 10% of the 10% that those already deal.

The block still breaks in the end, so the player is warned before that: every hit that damages a voxel whose node they don't have sends them `EXTRACTDENIED` (`Server.WarnExtract`, called by `VoxelDamageApplier`), with any weapon. The Client shows which level is missing in a short line right above the inactive hotbar (`HUDMessage`).

**Blocks placed by players give no EXP.** Stone, Sandstone, Hell Marble, Moonstone, Gabbro, Limestone, Basalt, Sunstone and Obsidian drop themselves, so placing and breaking the same one would give EXP without end. They still need the node to drop.

- `Server.ApplyPlace` turns on the [PlacedFlag](../Assets/Scripts/Blocks/Util/PlacedFlag.cs), bit 0 of the state, of every block that is in a skill tree. It's the same bit that logs and leaves use to stay out of tree felling, and it's saved with the chunk.
- Blocks placed before 2027-01-01 don't have it, so they give EXP once.
- Structures saved from the game (`PlayerRaycast.PrefabRead`) leave it out, so a vein built by hand is natural when it's generated.

## On the HUD

Earning EXP in any skill shows its panel in the top right corner ([SkillExpHUD.cs](../Assets/Scripts/UI/HUD/SkillExpHUD.cs)): the icon of the skill, its level, the bar towards the next one and the EXP earned.

- It stays for 3 seconds and fades for 1. Earning more EXP starts the time over, and the number adds up until the panel is gone.
- Two skills at once have a panel each, one below the other.
- `Client.ReceiveSkillExp` opens it with the EXP from before and after the `SKILLEXP`, so a new skill that gives EXP needs nothing else. Reaching level 100 only counts the EXP that fit in the last level.

## In the journal

Clicking a skill with a tree, in the Skills section, opens it in place of the list of skills ([JournalSkillTreePage.cs](../Assets/Scripts/UI/Journal/JournalSkillTreePage.cs)). Every skill looks the same, on the plain pages of the theme.

- **Left page:** the skill's level and EXP, and its nodes, grouped by the level that gives them, in a list that scrolls. Each level has a marker on a straight line, and its nodes are side by side, 5 per row, without names. The groups come from the `level` of the nodes. The line fills up to the player's level and EXP, and the marker of a level fills when the player has it. Nodes the player has are gold, the ones of the next level are brighter, with a faded icon, and the others are gray. It opens at the next level, on its first node.
- **Right page:** the last node the cursor was over, with its name and description.
- **Back**, the Skills tab and opening the journal again show the list of skills.

The frames of the nodes are in `Resources/UI/Skills/Nodes/`, the same in every theme, drawn by [skill_nodes.py](../DevScripts/Art/skill_nodes.py).

## Active nodes

Clicking a square the player has puts its action on the cursor (`PlayerInventoryManager.HoldSkillAction`), and clicking a slot of the action hotbar puts it there. Both hotbars show under the book when the tree has active nodes. The action has no item, and `EA_SkillBehaviour` gives it the icon and the name of its node.

**The Server doesn't check the level of active skills yet**, because nothing uses one. The first active skill must do it wherever the Server runs its effect: `SkillTreeLoader.GetActionNode(action)` gives the node, and `node.IsReached(level)` says if the player has it.
