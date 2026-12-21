/*
What an item is shown as in its tooltip (ItemTooltip), from the required "tooltipType" of its JSON in Resources/Items.
	It only changes the tooltip: the type line, its colour, and whether weapon stats are listed.
*/
public enum ItemTooltipType : byte {
	BLOCK, // Placeable building blocks
	MATERIAL, // Crafting materials, like the magic crystals
	ORE, // Ores mined from rocks
	WEAPON, // Weapons and tools: also lists their damage and impact
	CARRY, // Items carried in the hands
	CONTAINER // Placeable containers that store items, like chests
}
