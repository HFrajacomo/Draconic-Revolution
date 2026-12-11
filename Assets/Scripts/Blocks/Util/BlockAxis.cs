/*
Axis the top of a rotatable block points along, kept in bits 1 and 2 of its state. Only for blocks with needsRotation on
Bit 0 belongs to other behaviours of the block (like the placed flag of logs)
Used by Burst jobs
*/
public static class BlockAxis{
	public const int Y = 0;
	public const int X = 1;
	public const int Z = 2;

	private const int SHIFT = 1;
	private const int MASK = 3;

	// States without a valid axis point up
	public static int GetAxis(ushort state){
		int axis = (state >> SHIFT) & MASK;

		return axis == MASK ? Y : axis;
	}

	// Changes the axis and keeps the rest of the state
	public static ushort SetAxis(ushort state, int axis){
		return (ushort)((state & ~(MASK << SHIFT)) | (axis << SHIFT));
	}

	// Turns a state 90 degrees around the Y axis
	public static ushort Turn(ushort state){
		switch(GetAxis(state)){
			case X:
				return SetAxis(state, Z);
			case Z:
				return SetAxis(state, X);
			default:
				return state;
		}
	}
}
