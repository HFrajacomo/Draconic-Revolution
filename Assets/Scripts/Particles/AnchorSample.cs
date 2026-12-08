using Unity.Mathematics;
using UnityEngine;

/*
A sampled Anchor voxel near the camera (see AnchorHandler.GetNearby). Its position is in absolute block coordinates,
so it stays valid when the floating origin moves (see WorldOrigin)
*/
public struct AnchorSample{
	public int3 block;
	public ushort code;
	public byte biome;

	public AnchorSample(int3 block, ushort code, byte biome){
		this.block = block;
		this.code = code;
		this.biome = biome;
	}

	// Center of the voxel in Unity coordinates
	public Vector3 GetUnityCenter(){
		return new Vector3(this.block.x - WorldOrigin.GetOffsetX(), this.block.y, this.block.z - WorldOrigin.GetOffsetZ());
	}
}
