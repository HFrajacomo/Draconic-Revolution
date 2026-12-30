// What happened when a craft tried to end (CraftingInventory.Craft)
public enum CraftingResult : byte {
	DONE, // The materials were spent and the items are in the player's inventories
	NO_MATERIALS, // Nothing was spent: materials are missing
	NO_ROOM // Nothing was spent: the items don't fit
}
