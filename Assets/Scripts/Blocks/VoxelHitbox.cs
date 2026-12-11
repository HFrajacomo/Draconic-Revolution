using System;

/*
A box of a block's "hitbox" (see Blocks.hitbox), in voxel units from 0 to 1, where (0, 0, 0) is the corner of the voxel with the lowest coordinates.
In JSON: "hitbox": [{"min": [0.1, 0, 0.1], "max": [0.9, 0.45, 0.9]}]. A block without "hitbox" (or with an empty one) is a full 1x1x1 block
*/
[Serializable]
public class VoxelHitbox{
	public float[] min;
	public float[] max;
}
