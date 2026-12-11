using System.Collections.Generic;
using UnityEngine;
using Unity.Collections;
using Unity.Mathematics;

/*
Hitbox shapes of blocks: the boxes the player's raycast hits (see PlayerRaycast).
	A block lists its boxes in the "hitbox" of its JSON (see VoxelHitbox), in voxel units from 0 to 1 from the voxel corner with the lowest coordinates.
	A block without "hitbox", or with an empty one, is a full 1x1x1 block, so only blocks that declare boxes behave differently.
	Boxes are stored in BlockEncyclopediaECS (blockShapeRange and blockShapeBoxes), loaded by Clients and Servers alike.
Objects don't use it: their hitboxes are the meshes of their models, in the RaycastCollider of each chunk
*/
public static class VoxelShape{
	// Smallest size of a box on each axis
	private static readonly float MIN_SIZE = 0.001f;

	// Validates the hitboxes of every block and writes them in BlockEncyclopediaECS
	public static void Build(Blocks[] blockBook){
		List<float3x2> boxes = new List<float3x2>();
		VoxelHitbox[] hitbox;
		float3 min, max;
		int first;

		for(int i=0; i < blockBook.Length; i++){
			hitbox = blockBook[i].hitbox;
			first = boxes.Count;

			if(hitbox != null){
				for(int j=0; j < hitbox.Length; j++){
					if(!TryRead(hitbox[j], out min, out max)){
						Debug.LogError($"[VoxelShape] {blockBook[i].codename}: hitbox[{j}] needs \"min\" and \"max\" with 3 values each, from 0 to 1, with min smaller than max. The box was ignored");
						continue;
					}

					boxes.Add(new float3x2(min, max));
				}
			}

			BlockEncyclopediaECS.blockShapeRange[i] = new int2(first, boxes.Count - first);
		}

		if(BlockEncyclopediaECS.blockShapeBoxes.IsCreated)
			BlockEncyclopediaECS.blockShapeBoxes.Dispose();

		// Native arrays can't be empty when given to jobs, so there is always at least one box
		if(boxes.Count == 0)
			boxes.Add(new float3x2(float3.zero, new float3(1f)));

		BlockEncyclopediaECS.blockShapeBoxes = new NativeArray<float3x2>(boxes.ToArray(), Allocator.Persistent);
	}

	// Whether a block is a full 1x1x1 block (declares no hitbox)
	public static bool IsFullBlock(ushort block){
		return BlockEncyclopediaECS.blockShapeRange[block].y == 0;
	}

	/*
	Intersects a ray with the boxes of a shaped block.
		origin is the ray origin in the voxel space of the block (0 to 1 inside the voxel) and direction is normalized.
		Returns the distance to the closest box along the ray, from 0 up to maxDistance, and the outward normal of the box face that was hit.
		A ray that starts inside a box hits it at 0, with the normal facing against the ray
	*/
	public static bool Raycast(ushort block, float3 origin, float3 direction, float maxDistance, out float distance, out int3 normal){
		int2 range = BlockEncyclopediaECS.blockShapeRange[block];
		float3x2 box;
		float boxDistance;
		int3 boxNormal;
		bool found = false;

		distance = maxDistance;
		normal = int3.zero;

		for(int i=range.x; i < range.x + range.y; i++){
			box = BlockEncyclopediaECS.blockShapeBoxes[i];

			if(RayBox(box.c0, box.c1, origin, direction, out boxDistance, out boxNormal) && boxDistance <= distance){
				distance = boxDistance;
				normal = boxNormal;
				found = true;
			}
		}

		return found;
	}

	// Slab test of a ray against an axis aligned box
	private static bool RayBox(float3 min, float3 max, float3 origin, float3 direction, out float distance, out int3 normal){
		float near = float.NegativeInfinity;
		float far = float.PositiveInfinity;
		int nearAxis = -1;
		float inverse, t1, t2;

		distance = 0f;
		normal = int3.zero;

		for(int axis=0; axis < 3; axis++){
			// Parallel to the slab: misses unless the origin is between its planes
			if(math.abs(direction[axis]) < 1e-8f){
				if(origin[axis] < min[axis] || origin[axis] > max[axis])
					return false;
				continue;
			}

			inverse = 1f / direction[axis];
			t1 = (min[axis] - origin[axis]) * inverse;
			t2 = (max[axis] - origin[axis]) * inverse;

			if(t1 > t2){
				float swap = t1;
				t1 = t2;
				t2 = swap;
			}

			if(t1 > near){
				near = t1;
				nearAxis = axis;
			}

			far = math.min(far, t2);

			if(near > far || far < 0f)
				return false;
		}

		// Starts inside the box
		if(near < 0f || nearAxis < 0){
			distance = 0f;
			normal = DominantAxis(-direction);
			return true;
		}

		distance = near;
		normal[nearAxis] = direction[nearAxis] > 0f ? -1 : 1;
		return true;
	}

	// Axis unit vector closest to a direction
	public static int3 DominantAxis(float3 direction){
		float3 a = math.abs(direction);

		if(a.x >= a.y && a.x >= a.z)
			return new int3(direction.x >= 0f ? 1 : -1, 0, 0);
		if(a.y >= a.z)
			return new int3(0, direction.y >= 0f ? 1 : -1, 0);
		return new int3(0, 0, direction.z >= 0f ? 1 : -1);
	}

	private static bool TryRead(VoxelHitbox box, out float3 min, out float3 max){
		min = float3.zero;
		max = float3.zero;

		if(box == null || box.min == null || box.max == null || box.min.Length != 3 || box.max.Length != 3)
			return false;

		min = new float3(box.min[0], box.min[1], box.min[2]);
		max = new float3(box.max[0], box.max[1], box.max[2]);

		if(math.any(min < 0f) || math.any(max > 1f) || math.any(max - min < MIN_SIZE))
			return false;

		return true;
	}
}
