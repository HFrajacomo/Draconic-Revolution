using System.Collections.Generic;
using Unity.Mathematics;

/*
Terrain of a chunk before structures: terrain, decoration and caves (see WorldGenerator.ScheduleTerrain).
Used to decide the structures of a chunk and as the base of its final voxels. Pooled by the StructurePlanner
*/
public class ProtoChunk{
	public ushort[] voxels = new ushort[Chunk.chunkWidth*Chunk.chunkDepth*Chunk.chunkWidth];
	public float[] heightMap = new float[(Chunk.chunkWidth+1)*(Chunk.chunkWidth+1)];
	// Surface only: height map of the terrain before outcrops and caves. Holds the auxiliary map of the other layers, so read it with GetGroundMap
	public float[] groundMap = new float[(Chunk.chunkWidth+1)*(Chunk.chunkWidth+1)];
	/*
	Per column (x*Chunk.chunkWidth + z, not the stride of the height map): the row right over the top voxel of the open river or lake water
	of the column, 0 for none. Set by CarveRiversJob.CarveOpen, so the sea isn't in it. Used by onWater structures (see StructureSpawnEntry)
	*/
	public int[] waterMap = new int[Chunk.chunkWidth*Chunk.chunkWidth];
	public ChunkPos pos;
	public byte biome;
	public BiomeNeighborhood neighborhood;
	// Voxel index and liquid state of the flowing voxels of the rivers, the only voxels whose state isn't 0 before structures (see CarveRiversJob)
	public List<int2> fluidStates = new List<int2>();

	// Ground that belowGround structures can't go above (see Structure.belowGround). Null outside of the Surface, which has no open ground to protect
	public float[] GetGroundMap(){
		return this.pos.y == (byte)ChunkDepthID.SURFACE ? this.groundMap : null;
	}
}
