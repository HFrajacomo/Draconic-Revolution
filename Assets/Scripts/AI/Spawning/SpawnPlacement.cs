/*
Where a spawn rule puts its MOBs ("placement" of a SpawnRule)
	GROUND: standing on a solid voxel, with room for its body (no solid nor liquid voxels). Can be in caves
	SURFACE: standing on the highest opaque solid voxel of its column, with room for its body: the top of the terrain, never in caves.
		Leaves aren't solid and see-through solids (glass, ice) don't count as ground, so it can be under trees but never on them. SURFACE layer tables only
	AIR: floating, with room for its body and nothing solid right under it
	LIQUID: with its whole body inside a liquid
*/
public enum SpawnPlacement : byte{
	GROUND,
	AIR,
	LIQUID,
	SURFACE
}
