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
}
