using System;

// Sees only its own voxel and the ones right above and below it. Enough for small bodies like dropped items
[AIDoc("Only reads the voxel it's in, the one above and the one below")]
[Serializable]
public class PointTerrainVision : TerrainVision{
	public override void PostDeserialize(EntityDefinition definition){
		this.visionHorizontal = 0;
		this.visionVertical = 1;
	}
}
