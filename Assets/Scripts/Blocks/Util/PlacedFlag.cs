/*
Bit 0 of the state of a block: on when a player placed it, off when it's natural (generated with the world)
	The Server sets it on every block of a skill tree (Server.ApplyPlace), so placing and breaking the same block doesn't give EXP without end
	Logs and leaves set it in their own JSON (VX_PlaceSetStateBehaviour), and use it to stay out of tree felling (see VX_TreeBehaviour)
The other bits belong to other behaviours of the block (like BlockAxis), and are kept. Only for blocks: the state of objects has other meanings
*/
public static class PlacedFlag{
	private const int MASK = 1;

	// A voxel without metadata (ushort.MaxValue) is natural
	public static bool IsPlaced(ushort state){return state != ushort.MaxValue && (state & MASK) != 0;}

	public static ushort Set(ushort state){return state == ushort.MaxValue ? (ushort)MASK : (ushort)(state | MASK);}

	public static ushort Clear(ushort state){return state == ushort.MaxValue ? (ushort)0 : (ushort)(state & ~MASK);}
}
