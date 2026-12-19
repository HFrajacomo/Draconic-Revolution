using UnityEngine;

/*
Voxel rays for perceptions with lineOfSight RAY (see PerceptionProfile)
	Walks every voxel the segment crosses (Amanatides & Woo), reading the loaded chunks through the TerrainReader
	The voxels of both ends are skipped: the eyes may be inside a voxel the entity is touching, and the target is inside its own
	A voxel blocks when its code is true in the profile's table. Voxels of unloaded chunks and below the world always block
*/
public static class LineOfSight{
	public static bool IsClear(TerrainReader terrain, bool[] blocks, Vector3 from, Vector3 to){
		// Voxels are centered on integers: shifted, voxel n spans [n, n+1)
		float ox = from.x + 0.5f, oy = from.y + 0.5f, oz = from.z + 0.5f;
		float ex = to.x + 0.5f, ey = to.y + 0.5f, ez = to.z + 0.5f;
		float dx = ex - ox, dy = ey - oy, dz = ez - oz;
		int x = Mathf.FloorToInt(ox), y = Mathf.FloorToInt(oy), z = Mathf.FloorToInt(oz);
		int endX = Mathf.FloorToInt(ex), endY = Mathf.FloorToInt(ey), endZ = Mathf.FloorToInt(ez);
		int stepX = dx > 0f ? 1 : -1, stepY = dy > 0f ? 1 : -1, stepZ = dz > 0f ? 1 : -1;
		float deltaX = dx != 0f ? Mathf.Abs(1f / dx) : float.PositiveInfinity;
		float deltaY = dy != 0f ? Mathf.Abs(1f / dy) : float.PositiveInfinity;
		float deltaZ = dz != 0f ? Mathf.Abs(1f / dz) : float.PositiveInfinity;
		float maxX = dx != 0f ? (dx > 0f ? (x + 1 - ox) : (ox - x)) * deltaX : float.PositiveInfinity;
		float maxY = dy != 0f ? (dy > 0f ? (y + 1 - oy) : (oy - y)) * deltaY : float.PositiveInfinity;
		float maxZ = dz != 0f ? (dz > 0f ? (z + 1 - oz) : (oz - z)) * deltaZ : float.PositiveInfinity;
		int maxSteps = Mathf.CeilToInt(Mathf.Abs(dx) + Mathf.Abs(dy) + Mathf.Abs(dz)) + 3;
		ushort block;

		for(int i=0; i < maxSteps; i++){
			if(x == endX && y == endY && z == endZ)
				return true;

			if(maxX < maxY && maxX < maxZ){
				if(maxX > 1f)
					return true;

				x += stepX;
				maxX += deltaX;
			}
			else if(maxY < maxZ){
				if(maxY > 1f)
					return true;

				y += stepY;
				maxY += deltaY;
			}
			else{
				if(maxZ > 1f)
					return true;

				z += stepZ;
				maxZ += deltaZ;
			}

			if(x == endX && y == endY && z == endZ)
				return true;

			if(!terrain.TryGetBlock(x, y, z, out block))
				return false;
			if(blocks[block])
				return false;
		}

		return false;
	}
}
