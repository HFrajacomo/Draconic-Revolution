/*
State rules of the liquids (see the state list in VX_LiquidBehaviour). Shared by the liquid simulation (VX_LiquidBehaviour) and the world generation,
which pre-places the flow the simulation would make around the steps of rivers (see CarveRiversJob), so both can never disagree.
Directions: 0 = North (+Z), 1 = NE, 2 = East (+X), 3 = SE, 4 = South (-Z), 5 = SW, 6 = West (-X), 7 = NW.
Static, allocation free and made of constant arrays, so Burst jobs can read it
*/
public static class LiquidStateRules{
	public const int STATE_COUNT = 24;
	public const ushort NONE = ushort.MaxValue;			// No state (GetNewState of a state that doesn't spread that way)

	public const ushort STILL3 = 0;
	public const ushort STILL2 = 1;
	public const ushort FALLING3 = 19;
	public const ushort LANDED2 = 22;

	// Directions every flowing state spreads into, 3 per state (-1 when it has fewer). States not listed (still, falling, diagonal Level 1) use their own rules
	public static readonly int[] SPAWN_DIRECTIONS = new int[]{
		-1,-1,-1,	// 0: Still 3 (spreads into the 4 straight directions, see SpreadsTo)
		-1,-1,-1,	// 1: Still 2
		-1,-1,-1,	// 2: Still 1
		 6, 0, 2,	// 3: North2
		 0, 2,-1,	// 4: NorthEast2
		 0, 2, 4,	// 5: East2
		 2, 4,-1,	// 6: SouthEast2
		 2, 4, 6,	// 7: South2
		 4, 6,-1,	// 8: SouthWest2
		 4, 6, 0,	// 9: West2
		 6, 0,-1,	// 10: NorthWest2
		 2, 6,-1,	// 11: North1
		-1,-1,-1,	// 12: NorthEast1
		 4, 0,-1,	// 13: East1
		-1,-1,-1,	// 14: SouthEast1
		 6, 2,-1,	// 15: South1
		-1,-1,-1,	// 16: SouthWest1
		 0, 4,-1,	// 17: West1
		-1,-1,-1,	// 18: NorthWest1
		-1,-1,-1,	// 19: Falling3
		-1,-1,-1,	// 20: Falling2
		-1,-1,-1,	// 21: Falling1
		-1,-1,-1,	// 22: Landed2
		-1,-1,-1	// 23: Landed1
	};

	// How strong every state is. A spreading liquid only replaces liquid of a strictly weaker state (see Overpowers)
	public static readonly byte[] PRIORITY = new byte[]{
		9, 3, 0,				// Still 3, 2, 1
		5, 4, 5, 4, 5, 4, 5, 4,	// Level 2: straight 5, diagonal 4
		2, 1, 2, 1, 2, 1, 2, 1,	// Level 1: straight 2, diagonal 1
		8, 7, 6,				// Falling 3, 2, 1
		7, 6					// Landed 2, 1
	};

	// Neighbours (x, y, z: up to 3 directions, -1 when unused) of which at least one must feed a flowing state, or it dies. Only states 3 to 18 have them
	public static readonly int[] CAME_FROM_DIRECTIONS = new int[]{
		-1,-1,-1,	-1,-1,-1,	-1,-1,-1,	// 0 to 2
		 4, 5, 3,	// 3
		 4, 6,-1,	// 4
		 6, 5, 7,	// 5
		 0, 6,-1,	// 6
		 0, 7, 1,	// 7
		 0, 2,-1,	// 8
		 2, 1, 3,	// 9
		 2, 4,-1,	// 10
		 4, 5, 3,	// 11
		 4, 6,-1,	// 12
		 6, 5, 7,	// 13
		 0, 6,-1,	// 14
		 0, 7, 1,	// 15
		 0, 2,-1,	// 16
		 2, 1, 3,	// 17
		 2, 4,-1,	// 18
		-1,-1,-1,	-1,-1,-1,	-1,-1,-1,	-1,-1,-1,	-1,-1,-1	// 19 to 23
	};

	// States that can feed each flowing state from its CAME_FROM_DIRECTIONS: offset and count in CAME_FROM_STATES, per state
	public static readonly int[] CAME_FROM_RANGES = new int[]{
		0,0,	0,0,	0,0,		// 0 to 2
		0,2,	2,4,	6,2,	8,4,	12,2,	14,4,	18,2,	20,4,	// 3 to 10
		24,5,	29,4,	33,5,	38,4,	42,5,	47,4,	51,5,	56,4,	// 11 to 18
		0,0,	0,0,	0,0,	0,0,	0,0							// 19 to 23
	};

	public static readonly ushort[] CAME_FROM_STATES = new ushort[]{
		0,19,			// 3
		0,19,3,5,		// 4
		0,19,			// 5
		0,19,5,7,		// 6
		0,19,			// 7
		0,19,7,9,		// 8
		0,19,			// 9
		0,19,9,3,		// 10
		10,3,4,22,1,	// 11
		22,1,11,13,		// 12
		4,5,6,22,1,		// 13
		22,1,13,15,		// 14
		6,7,8,22,1,		// 15
		22,1,15,17,		// 16
		8,9,10,22,1,	// 17
		22,1,11,17		// 18
	};

	// X and Z offsets of every direction
	public static readonly int[] DIRECTION_X = new int[]{0, 1, 1, 1, 0, -1, -1, -1};
	public static readonly int[] DIRECTION_Z = new int[]{1, 1, 0, -1, -1, -1, 0, 1};


	// State a liquid of the given state creates when it spreads in a direction, or NONE if it doesn't spread that way
	public static ushort GetNewState(ushort state, int dir){
		if(state == STILL3 || state == FALLING3)
			return (ushort)(3 + dir);
		if(state == STILL2 || state == LANDED2)
			return (ushort)(11 + dir);

		switch(state){
			case 3:
				if(dir == 6) return 10;
				if(dir == 0) return 11;
				if(dir == 2) return 4;
				break;
			case 5:
				if(dir == 0) return 4;
				if(dir == 2) return 13;
				if(dir == 4) return 6;
				break;
			case 7:
				if(dir == 2) return 6;
				if(dir == 4) return 15;
				if(dir == 6) return 8;
				break;
			case 9:
				if(dir == 4) return 8;
				if(dir == 6) return 17;
				if(dir == 0) return 10;
				break;
			case 4:
				if(dir == 0) return 11;
				if(dir == 2) return 13;
				break;
			case 6:
				if(dir == 2) return 13;
				if(dir == 4) return 15;
				break;
			case 8:
				if(dir == 4) return 15;
				if(dir == 6) return 17;
				break;
			case 10:
				if(dir == 6) return 17;
				if(dir == 0) return 11;
				break;
			case 11:
				if(dir == 2) return 12;
				if(dir == 6) return 18;
				break;
			case 13:
				if(dir == 4) return 14;
				if(dir == 0) return 12;
				break;
			case 15:
				if(dir == 2) return 14;
				if(dir == 6) return 16;
				break;
			case 17:
				if(dir == 4) return 16;
				if(dir == 0) return 18;
				break;
		}

		return NONE;
	}

	// Whether a liquid of the given state spreads sideways in a direction. Still 3, Falling 3, Still 2 and Landed 2 spread into the 4 straight directions
	public static bool SpreadsTo(ushort state, int dir){
		if(state == STILL3 || state == FALLING3 || state == STILL2 || state == LANDED2)
			return dir % 2 == 0;
		if(state >= STATE_COUNT)
			return false;

		for(int i=0; i < 3; i++){
			if(SPAWN_DIRECTIONS[state*3 + i] == dir)
				return true;
		}

		return false;
	}

	// Whether a liquid of state "current" replaces liquid of state "target" when it spreads into it
	public static bool Overpowers(ushort current, ushort target){
		if(current >= STATE_COUNT || target >= STATE_COUNT)
			return false;

		return PRIORITY[current] > PRIORITY[target];
	}

	// Straight state of Level 2 flowing in a straight direction (0, 2, 4 or 6)
	public static ushort StraightLevel2(int dir){
		return (ushort)(3 + dir);
	}
}
