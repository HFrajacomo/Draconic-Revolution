/*
Neighbour of a voxel that must be open for the voxel to count as an Anchor (see AnchorRegistration).
A neighbour is open when it's a block that isn't solid and isn't watched by the same Anchor, so leaves under leaves or water under water never count.
Neighbours in other chunks are never open: Anchors only look inside their own chunk
*/
public enum AnchorFace : byte{
	DOWN,   // Underside, like the bottom of a tree canopy
	UP,     // Top, like the surface of a lake
	SIDES,  // Any of the four horizontal neighbours
	ANY,    // Any of the six neighbours
	NONE    // Every watched voxel counts
}
