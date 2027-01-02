# Skills

What the level of a skill does. The 21 skills go from level 1 to 100, and their levels and EXP are in the player's `CharacterSheet`. **Only Mining gives EXP for now**, and it's the only one with a skill tree.

## EXP

`SkillExp` holds the level and the EXP gained in that level, which goes back to 0 at every level up. `SkillExp.Add` levels up as many times as the EXP allows and carries over the rest. Only the Server gives EXP: it saves the sheet and sends `SKILLEXP` to the player. To test a level, use the `Set_Level` command of the [Admin Console](Admin_Console.md#set_level).

## Attributes

Every 10 levels of a skill (10, 20... 100) give its bonuses of `AttributeIncreaseTable` once, the same table of Character Creation. Mining gives +3 Strength, +2 Ice Resistance, +1 Precision and +1 Evasion. Negative bonuses count too.

- `CharacterSheet.RefreshGrowth` calculates it from the levels and the Prodigies, and **it's never saved**: changing the table changes every character. It runs when a sheet is read, on a level up and when a Prodigy is taken, on both the Client and the Server.
- It also recalculates the maximum of health, poise, mana, power and sanity, with the formulas of Character Creation. What the maximum gains, the bar gains too, unless it's at 0.
- `Attribute.GetPermanent` is Character Creation + skills + Prodigies. `GetFinal` adds equipment and effects.

## Skill trees

A skill tree is a straight line of **nodes**: the player has every node up to its level. The only choices are its two [Prodigies](#prodigies). Each tree is a commented JSON in `Resources/Skills/`, registered in `SKILL_LIST.txt` and read by [SkillTreeLoader.cs](../Assets/Scripts/Loading/SkillTreeLoader.cs) on both the Client and the Server, so a change needs both builds. Levels are only written there. To add one, see [add_new_skill_tree.md](../SOPs/add_new_skill_tree.md).

| Node | Look | What it does |
|---|---|---|
| `PASSIVE` | Circle | Always works. With `blocks`, it lets the player extract them |
| `ACTIVE` | Square | Gives an action for the action hotbar. No tree has one yet |
| Prodigy, of either type | 5-point star | Taken by the player, see below |

## Prodigies

Every tree has exactly 2, in the `prodigies` of its JSON ([Prodigy.cs](../Assets/Scripts/Character/Support/Prodigy.cs)). A character has **3 slots** for the Prodigies of all skills (`CharacterSheet.PRODIGY_SLOTS`), and never gets one back.

- **Requirements:** a level of the skill and a value of an attribute, which counts only what is permanent (`Attribute.GetPermanent`).
- **Effects:** points for attributes (`bonuses`), an ability written in code (`ProdigyAbility`), or both.
- **Taking one:** the Client sends `TAKEPRODIGY`. `Server.TakeProdigy` checks it (`CharacterSheet.CanTakeProdigy`) and answers with `PRODIGIES`. A character that comes from Character Creation has none.
- **Saved** as the skill and the `number` of the Prodigy, so a number never changes. One that doesn't exist any more gives its slot back.

| Prodigy of Mining | Needs | Gives |
|---|---|---|
| Deep Armor | Mining 50, Ice Resistance 20 | +50 Ice Resistance |
| Serial Mining | Mining 50, Strength 40 | Breaks up to 20 connected voxels at once |

### Serial Mining

When a player breaks a voxel with the key held (Left Ctrl by default, see [Controls.md](Controls.md)), [SerialMining.cs](../Assets/Scripts/Combat/SerialMining.cs) also breaks the ones of the same type connected to it, diagonals too, nearest first. `maxBlocks` counts the first one.

- Each one breaks with `Server.ApplyBreak`, so it drops its items, gives its EXP and follows the rule of blocks placed by players.
- Each extra voxel takes its maximum HP x `wearMultiplier` of durability. It stops before the one that would leave the tool without any.
- It needs a tool that works (VOXEL_BREAK) and the skill level of the voxel.
- Any block works, except those with a `customBreak`, like logs. Objects, like chests and doors, don't.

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

- **Left page:** the skill's level and EXP, and its nodes, grouped by the level that gives them, in a list that scrolls. Each level has a marker on a straight line, and its nodes are side by side, 5 per row, without names. The groups come from the `level` of the nodes. The line fills up to the player's level and EXP, and the marker of a level fills when the player has it. Nodes the player has are gold, the ones of the next level are brighter, with a faded icon, and the others are gray. It opens at the next level, on its first node. Prodigies are stars in the group of their level: gold when taken, brighter when they can be taken, and gray otherwise. The used slots are under the EXP.
- **Right page:** the last node the cursor was over, with its name and description. A Prodigy also shows its requirements, and the button to take it, which asks for confirmation.
- **Back**, the Skills tab and opening the journal again show the list of skills.

The frames of the nodes are in `Resources/UI/Skills/Nodes/`, the same in every theme, drawn by [skill_nodes.py](../DevScripts/Art/skill_nodes.py).

## Active nodes

Clicking a square the player has puts its action on the cursor (`PlayerInventoryManager.HoldSkillAction`), and clicking a slot of the action hotbar puts it there. Both hotbars show under the book when the tree has active nodes. The action has no item, and `EA_SkillBehaviour` gives it the icon and the name of its node.

**The Server doesn't check the level of active skills yet**, because nothing uses one. The first active skill must do it wherever the Server runs its effect: `SkillTreeLoader.GetActionNode(action)` gives the node, and `CharacterSheet.HasNode(node)` says if the player has it, also for Prodigies.
