/*
One loss of durability of a player's weapon, as the Server sends it to its owner (WEAPONWEAR)
	The weapon is known by its item and the wear it had before, wherever it was moved to. Two weapons with the same item and wear are the same for the player
	counter grows with each change of a player
*/
public struct WeaponWearChange{
	public uint counter;
	public ushort itemID;
	public uint before;
	public uint after;
}
