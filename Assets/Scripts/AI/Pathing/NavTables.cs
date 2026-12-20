using Unity.Collections;

/*
What every voxel code means to the entity simulation, as flags in a table indexed by the voxel code (65536 entries)
	Built once by the EntityLoader, after the VoxelLoader. Bodies and line of sight read the managed table.
	The Burst pathfinder (FindPathJob) reads a NativeArray copy, made the first time a path is searched (so only where entities are simulated).
	Every PathingProfile that avoids blocks makes its own copy with them marked

	SOLID: takes part in the chunk collider, which is what players collide with (VoxelLoader.CheckAddsToCollider)
	LIQUID: a liquid. Bodies float in it, and the pathfinder only goes into it for profiles with enterLiquids
	OPAQUE: not transparent. Blocks the view of perceptions with blockedBy OPAQUE
	VISIBLE: anything drawn (not air nor invisible voxels). Blocks the view of perceptions with blockedBy ANY
	AVOID: added by a PathingProfile to its avoidBlocks. Never walked into, and walking next to them costs more

	WALL_CODE is a voxel code no voxel uses, marked SOLID. Snapshots write it where chunks aren't loaded and below the world
*/
public static class NavTables{
	public static readonly byte SOLID = 1;
	public static readonly byte LIQUID = 2;
	public static readonly byte OPAQUE = 4;
	public static readonly byte VISIBLE = 8;
	public static readonly byte AVOID = 16;

	public static readonly int CODE_COUNT = 65536;
	public static readonly ushort WALL_CODE = (ushort)(ushort.MaxValue / 2);

	public static byte[] flags = new byte[CODE_COUNT];
	private static NativeArray<byte> nativeFlags;
	private static bool hasNative = false;


	/*
	Reads every voxel of the VoxelLoader
		Uses the loaded voxels, not GetAmountOfBlocks: BLOCK_LIST also lists texture-only entries (BASE_Grass_Side) that have no JSON and no code
	*/
	public static void Build(){
		int blocks = VoxelLoader.GetLoadedBlockCount();
		int objects = VoxelLoader.GetLoadedObjectCount();

		System.Array.Clear(flags, 0, CODE_COUNT);

		if(blocks >= WALL_CODE)
			throw new DeserializationErrorException("[NavTables] There are too many blocks: the code " + WALL_CODE + " is needed to mark unloaded chunks as walls");

		for(int i=0; i < blocks; i++)
			flags[i] = Classify((ushort)i);

		for(int i=0; i < objects; i++)
			flags[ushort.MaxValue - i] = Classify((ushort)(ushort.MaxValue - i));

		flags[WALL_CODE] = (byte)(SOLID | OPAQUE | VISIBLE);
		Dispose();
	}

	// The Burst copy of the table, made on the first call
	public static NativeArray<byte> GetNativeFlags(){
		if(!hasNative){
			nativeFlags = new NativeArray<byte>(flags, Allocator.Persistent);
			hasNative = true;
		}

		return nativeFlags;
	}

	public static void Dispose(){
		if(!hasNative)
			return;

		nativeFlags.Dispose();
		hasNative = false;
	}

	public static bool IsSolid(ushort code){return (flags[code] & SOLID) != 0;}
	public static bool IsLiquid(ushort code){return (flags[code] & LIQUID) != 0;}
	public static bool IsOpaque(ushort code){return (flags[code] & OPAQUE) != 0;}

	private static byte Classify(ushort code){
		byte value = 0;
		bool invisible;

		if(code <= ushort.MaxValue/2)
			invisible = VoxelLoader.GetBlock(code).invisible;
		else
			invisible = VoxelLoader.GetObject(code).invisible;

		if(VoxelLoader.CheckAddsToCollider(code))
			value |= SOLID;
		if(VoxelLoader.CheckLiquid(code))
			value |= LIQUID;
		if(code != 0 && !invisible && !VoxelLoader.CheckTransparent(code))
			value |= OPAQUE;
		if(code != 0 && !invisible)
			value |= VISIBLE;

		return value;
	}
}
