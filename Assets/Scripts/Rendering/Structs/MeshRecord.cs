using Unity.Mathematics;

/*
A visible face, decal, Object or Foliage block found by BuildChunkJob, turned into mesh data by MergeChunkMeshJob
*/
public struct MeshRecord{
	public const byte FACE = 0;
	public const byte DECAL = 1;
	public const byte OBJECT = 2;
	public const byte FOLIAGE = 3; // A block of ShaderIndex.FOLIAGE or GROUND_COVER (which one is in material), drawn by the FoliageRenderer. natural and extra hold the light of its own voxel (not packed per corner)

	public byte kind;
	public byte dir;
	public byte material; // ShaderIndex of faces
	public byte dampness;
	public byte decal; // Decal stage of decals
	public bool isObject; // Records of the same Object are only used once
	public bool inset; // Liquid face touching a non-liquid transparent block, pulled into the liquid so both faces don't share a plane
	public byte pinned; // Leaf faces: bit i is set if vertex i touches a block drawn as cube faces, so the wind keeps it still (see BuildChunkJob.PinnedCorners)
	public byte floor; // Liquid side faces touching the same liquid: the neighbor's surface height under top corners 0 (low nibble) and 1 (high nibble), in quarters of a block. 0 = not clipped (see BuildChunkJob.LiquidFaceFloor)
	public ushort block;
	public ushort natural; // Natural light of the 4 face corners, 4 bits each
	public ushort extra; // Extra light of the 4 face corners, 4 bits each
	public short x;
	public short y;
	public short z;

	// Packs 4 light levels (0 to 15)
	public static ushort Pack(int4 light){
		return (ushort)(light.x | (light.y << 4) | (light.z << 8) | (light.w << 12));
	}

	public static int Unpack(ushort packed, int corner){
		return (packed >> (corner*4)) & 0x0F;
	}
}
