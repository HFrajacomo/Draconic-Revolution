using UnityEngine;
using Unity.Mathematics;

// Size of an entity's collision box, in voxels. Built from the "hitbox" and "skinWidth" of its EntityDefinition
public struct EntityHitbox
{
	public float3 hitboxDiameter;
	public float skinWidth;

	public EntityHitbox(float3 hitbox, float skin){
		this.hitboxDiameter = hitbox;
		this.skinWidth = skin;
	}

	public float3 GetDiameter(){
		return this.hitboxDiameter;
	}

	public float GetSkin(){
		return this.skinWidth;
	}

	// Gap ignored on every face, so a box only touching a voxel doesn't overlap it (same as PlayerHitbox)
	private static readonly float OVERLAP_EPSILON = 0.02f;

	/*
	Whether a hitbox overlaps a voxel (absolute world coordinates). feet is the middle of the bottom of the box and size its
	diameter in voxels (EntityDefinition.hitbox). The voxel at v spans v-0.5 to v+0.5
	*/
	public static bool OverlapsVoxel(Vector3 feet, Vector3 size, int x, int y, int z){
		float halfX = size.x * 0.5f;
		float halfZ = size.z * 0.5f;

		if(feet.x + halfX <= x - 0.5f + OVERLAP_EPSILON || feet.x - halfX >= x + 0.5f - OVERLAP_EPSILON)
			return false;
		if(feet.z + halfZ <= z - 0.5f + OVERLAP_EPSILON || feet.z - halfZ >= z + 0.5f - OVERLAP_EPSILON)
			return false;
		if(feet.y + size.y <= y - 0.5f + OVERLAP_EPSILON || feet.y >= y + 0.5f - OVERLAP_EPSILON)
			return false;

		return true;
	}
}
