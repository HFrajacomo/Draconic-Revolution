using System;

/*
Anchor profile: one JSON per Anchor in "Resources/Particles/Anchors/", registered in ANCHOR_LIST.
An Anchor counts the exposed voxels of some blocks around the camera and turns that count into a level (0 = inactive).
Emitters (see EmitterProfile) listen to an Anchor and react to its level
*/
[Serializable]
public class AnchorProfile{
	public string[] blocks;             // Block codenames watched by this Anchor. Objects can't be Anchors
	public string exposedFace = "NONE"; // AnchorFace that must be open for a voxel to count
	public bool naturalOnly;            // Ignores voxels whose state has bit 0 set (bush and player-placed leaves, see VX_TreeBehaviour.IsNaturalLeaf)
	public int radius;                  // Horizontal range around the camera, in blocks
	public int verticalRange;           // Vertical half-height of the range, in blocks
	public int[] levels;                // Ascending thresholds: an estimate of at least levels[i] voxels is level i+1
	public float hysteresis = 0.8f;     // A level is only lost when the estimate drops below its threshold * hysteresis
}
