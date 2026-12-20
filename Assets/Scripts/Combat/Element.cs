/*
Element of an attack's damage. Each one is reduced by the resistance of the same name in the target's CreatureSheet
	NONE is never resisted. COLD is the sheet's cold resistance (AttributeName.ICE_RESISTANCE)
	VOXEL_BREAK: the element of tools that break voxels (pickaxes). Creatures have no resistance to it, so they take it like NONE.
	Voxels will resist or take more of it once attacks can damage voxels (Combat Phase C3, resistances in each voxel JSON)
	Only append new elements: their names are written in attack files, never their numbers, but keep the order stable anyway
*/
public enum Element : byte{
	NONE,
	FIRE,
	COLD,
	LIGHTNING,
	POISON,
	CURSE,
	VOXEL_BREAK
}
