using Unity.Mathematics;

/*
Packed Foliage block written by MergeChunkMeshJob and uploaded to the GPU by the FoliageRenderer. 8 bytes (uint2):
	x: bits 0-3 = x in the chunk, bits 4-7 = z in the chunk, bits 8-15 = y in the chunk, bits 16-31 = texture layer in the FOLIAGE texture array
	y: bits 0-3 = natural light, bits 4-7 = extra light, bit 8 = dampness, bit 9 = Ground Cover (sticks), bits 10-11 = quarter turns of Ground Cover

The texture layer of Ground Cover is in the GROUND_COVER texture array

Must follow FoliageCull.compute
*/
public static class FoliageInstance{
	public static uint2 Pack(int x, int y, int z, int layer, int natural, int extra, int dampness){
		uint position = (uint)(x & 0x0F) | ((uint)(z & 0x0F) << 4) | ((uint)(y & 0xFF) << 8) | ((uint)(layer & 0xFFFF) << 16);
		uint lighting = (uint)(natural & 0x0F) | ((uint)(extra & 0x0F) << 4) | ((uint)(dampness & 0x01) << 8);

		return new uint2(position, lighting);
	}

	// A Ground Cover block (ShaderIndex.GROUND_COVER), turned by 0 to 3 quarter turns
	public static uint2 PackGroundCover(int x, int y, int z, int layer, int natural, int extra, int dampness, int turn){
		uint2 instance = Pack(x, y, z, layer, natural, extra, dampness);

		instance.y |= (1u << 9) | ((uint)(turn & 0x03) << 10);
		return instance;
	}

	public static bool IsGroundCover(uint2 instance){
		return ((instance.y >> 9) & 0x01) != 0;
	}

	public static int GetY(uint2 instance){
		return (int)((instance.x >> 8) & 0xFF);
	}
}
