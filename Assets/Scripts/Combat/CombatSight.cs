using Unity.Mathematics;
using UnityEngine;

/*
Voxel rays of attacks: whether an attack can reach a point without going through a wall, and which voxel an attack reaches
	Uses the voxels players collide with (NavTables.SOLID), like perceptions with blockedBy COLLIDERS. Unloaded chunks block
	The table is made by the first ray, so clients never build it
	Coordinates are absolute world coordinates (voxels are centered on integers)
*/
public static class CombatSight{
	private static bool[] blockers;

	// Moves points on the box of a voxel this far inside it, so the ray ends in that voxel
	private static readonly float INSIDE_NUDGE = 0.01f;
	// CanReachVoxel: points tested on a face, from its center toward its corners (in units of FACE_SAMPLE_OFFSET along the face's two axes)
	private static readonly Vector2[] FACE_SAMPLES = new Vector2[]{
		new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(1f, -1f), new Vector2(-1f, 1f), new Vector2(-1f, -1f)
	};
	// Blocks from a face's center to its corner samples. Under 0.5, so the samples stay off the face's edges, where rays graze neighbors
	private static readonly float FACE_SAMPLE_OFFSET = 0.35f;
	private static readonly Vector3[] AXES = new Vector3[]{Vector3.right, Vector3.up, Vector3.forward};

	public static bool IsClear(TerrainReader terrain, Vector3 from, Vector3 to){
		return LineOfSight.IsClear(terrain, GetBlockers(), from, to);
	}

	// Whether a solid voxel blocks the way (projectiles stop on them)
	public static bool IsBlocker(ushort block){
		return GetBlockers()[block];
	}

	// The point of a voxel's box closest to a point (a voxel spans its integer coordinate +-0.5)
	public static Vector3 ClosestPointOfVoxel(int x, int y, int z, Vector3 point){
		return new Vector3(
			Mathf.Clamp(point.x, x - 0.5f, x + 0.5f),
			Mathf.Clamp(point.y, y - 0.5f, y + 0.5f),
			Mathf.Clamp(point.z, z - 0.5f, z + 0.5f));
	}

	/*
	Whether an attack from 'from' can reach a voxel: some point of the faces of the voxel that face 'from' is within reach and
	nothing solid lies between it and 'from'. The whole visible side of the voxel counts, not a single point of it, so a voxel at the
	back of a hole is reached even when the ray to its nearest corner grazes the hole's side
		Points tested on each facing face (at most 3): its center and FACE_SAMPLE_OFFSET toward each of its 4 corners
		Each ray ends just inside the voxel, so the voxel itself never blocks. point: the nearest reachable one
	*/
	public static bool CanReachVoxel(TerrainReader terrain, Vector3 from, int x, int y, int z, float reach, out Vector3 point){
		Vector3 center = new Vector3(x, y, z);
		Vector3 normal, axisU, axisV, faceCenter, sample;
		float reachSqr = reach * reach;
		float bestSqr = float.PositiveInfinity;
		float sqr;
		bool[] blocks = GetBlockers();

		point = center;

		for(int axis=0; axis < 3; axis++){
			// Only the face on the side of 'from' can be seen, and none when 'from' is between the two faces of this axis
			if(from[axis] > center[axis] + 0.5f)
				normal = AXES[axis];
			else if(from[axis] < center[axis] - 0.5f)
				normal = -AXES[axis];
			else
				continue;

			axisU = AXES[(axis + 1) % 3];
			axisV = AXES[(axis + 2) % 3];
			faceCenter = center + normal * (0.5f - INSIDE_NUDGE);

			for(int s=0; s < FACE_SAMPLES.Length; s++){
				sample = faceCenter + (axisU * FACE_SAMPLES[s].x + axisV * FACE_SAMPLES[s].y) * FACE_SAMPLE_OFFSET;
				sqr = (sample - from).sqrMagnitude;

				if(sqr > reachSqr || sqr >= bestSqr)
					continue;
				if(!LineOfSight.IsClear(terrain, blocks, from, sample))
					continue;

				bestSqr = sqr;
				point = sample;
			}
		}

		return bestSqr < float.PositiveInfinity;
	}

	/*
	The first voxel a ray from origin along direction (normalized) reaches within maxDistance, like the player's crosshair (PlayerRaycast):
	anything but air and liquids. Blocks with a hitbox (VoxelShape) must be hit by one of their boxes. Objects count as their whole voxel,
	since the Server has no object meshes. Unloaded chunks and the bottom of the world stop the ray without a hit
	*/
	public static bool FindVoxel(TerrainReader terrain, Vector3 origin, Vector3 direction, float maxDistance, out int3 voxel, out Vector3 hitPoint){
		float3 start = new float3(origin.x + 0.5f, origin.y + 0.5f, origin.z + 0.5f);
		float3 dir = new float3(direction.x, direction.y, direction.z);
		int3 cell = (int3)math.floor(start);
		int3 step = new int3(dir.x > 0f ? 1 : -1, dir.y > 0f ? 1 : -1, dir.z > 0f ? 1 : -1);
		float3 tDelta = new float3(GetDelta(dir.x), GetDelta(dir.y), GetDelta(dir.z));
		float3 tMax = new float3(GetFirstBoundary(start.x, cell.x, dir.x), GetFirstBoundary(start.y, cell.y, dir.y), GetFirstBoundary(start.z, cell.z, dir.z));
		float t = 0f;
		float boxDistance;
		int3 boxNormal;
		ushort block;

		voxel = int3.zero;
		hitPoint = origin;

		while(t <= maxDistance){
			if(!terrain.TryGetBlock(cell.x, cell.y, cell.z, out block))
				return false;

			if(block != 0 && !VoxelLoader.CheckLiquid(block)){
				if(block > ushort.MaxValue/2 || VoxelShape.IsFullBlock(block)){
					voxel = cell;
					hitPoint = origin + direction * t;
					return true;
				}

				if(VoxelShape.Raycast(block, start - (float3)cell, dir, maxDistance, out boxDistance, out boxNormal)){
					voxel = cell;
					hitPoint = origin + direction * boxDistance;
					return true;
				}
			}

			if(tMax.x < tMax.y && tMax.x < tMax.z){
				t = tMax.x;
				cell.x += step.x;
				tMax.x += tDelta.x;
			}
			else if(tMax.y < tMax.z){
				t = tMax.y;
				cell.y += step.y;
				tMax.y += tDelta.y;
			}
			else{
				t = tMax.z;
				cell.z += step.z;
				tMax.z += tDelta.z;
			}
		}

		return false;
	}

	// Distance along the ray between two boundaries of an axis
	private static float GetDelta(float dir){
		return dir == 0f ? float.PositiveInfinity : math.abs(1f / dir);
	}

	// Distance along the ray to the first boundary of an axis
	private static float GetFirstBoundary(float origin, int cell, float dir){
		if(dir > 0f)
			return (cell + 1 - origin) / dir;
		if(dir < 0f)
			return (cell - origin) / dir;
		return float.PositiveInfinity;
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
