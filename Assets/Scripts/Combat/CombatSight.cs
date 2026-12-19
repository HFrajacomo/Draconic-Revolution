using UnityEngine;

/*
Voxel rays of attacks: whether an attack can reach a point without going through a wall
	Uses the voxels players collide with (NavTables.SOLID), like perceptions with blockedBy COLLIDERS. Unloaded chunks block
	The table is made by the first ray, so clients never build it
*/
public static class CombatSight{
	private static bool[] blockers;

	public static bool IsClear(TerrainReader terrain, Vector3 from, Vector3 to){
		return LineOfSight.IsClear(terrain, GetBlockers(), from, to);
	}

	private static bool[] GetBlockers(){
		if(blockers != null)
			return blockers;

		blockers = new bool[NavTables.CODE_COUNT];

		for(int i=0; i < NavTables.CODE_COUNT; i++)
			blockers[i] = (NavTables.flags[i] & NavTables.SOLID) != 0;

		blockers[NavTables.WALL_CODE] = true;
		return blockers;
	}
}
