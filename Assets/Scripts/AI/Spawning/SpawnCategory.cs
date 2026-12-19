/*
Kinds of naturally spawned MOBs. Each has its own cap per spawn cell, its own spawn rate and its own spawn tables
	A MOB definition declares its category with "spawnCategory". Tables of a category only hold MOBs of that category
*/
public enum SpawnCategory : byte{
	HOSTILE,
	PASSIVE,
	AMBIENT,
	AQUATIC
}
