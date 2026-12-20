using System;
using UnityEngine;

/*
Sees a box of voxels around the voxel it's in (type "Box")
	radiusHorizontal and radiusVertical are in blocks, counted from that voxel
	Walking bodies decide jumps and edges with it, so it must reach past the hitbox by the Jump height (up) and the Fall maxHeight (down).
	Too small a box is an error when loading
*/
[AIDoc("Knows the voxels in a box around it. Walking bodies decide jumps and edges with it")]
[Serializable]
public class BoxTerrainVision : TerrainVision{
	[AIDoc("Blocks to each side. Must reach past the hitbox")]
	public int radiusHorizontal;
	[AIDoc("Blocks up and down. Must cover the height plus the Jump height, and the Fall maxHeight")]
	public int radiusVertical;

	public override void PostDeserialize(EntityDefinition definition){
		int neededHorizontal = Mathf.CeilToInt(Mathf.Max(definition.hitbox.x, definition.hitbox.z) * 0.5f) + 1;
		int neededUp = Mathf.CeilToInt(definition.hitbox.y) + (definition.jump != null ? definition.jump.height : 0);
		int neededDown = (definition.fall != null ? definition.fall.maxHeight : 0) + 1;
		int neededVertical = Mathf.Max(neededUp, neededDown);

		if(this.radiusHorizontal < 0 || this.radiusVertical < 0)
			throw new DeserializationErrorException($"[BoxTerrainVision] Entity {definition.name}: the radii can't be negative");

		if(definition.walk != null && (this.radiusHorizontal < neededHorizontal || this.radiusVertical < neededVertical))
			throw new DeserializationErrorException($"[BoxTerrainVision] Entity {definition.name}: its walking body needs a terrainVision of at least {neededHorizontal} horizontally and {neededVertical} vertically (hitbox, Jump height and Fall maxHeight)");

		this.visionHorizontal = this.radiusHorizontal;
		this.visionVertical = this.radiusVertical;
	}
}
