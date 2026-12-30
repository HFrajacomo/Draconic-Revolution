// The sections of the journal (JournalUI). Each one has a tab
public enum JournalSection : byte {
	INVENTORY, // Equipment (or the open container) and the backpack, with both hotbars under the book
	CRAFTING, // The recipes that can be crafted anywhere, and the picked one
	CHARACTER, // Who the player's character is: information, bars, attributes and resistances
	SKILLS // Level and EXP of every skill
}
