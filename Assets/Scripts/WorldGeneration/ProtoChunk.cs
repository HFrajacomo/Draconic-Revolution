/*
Terrain of a chunk before structures: terrain, decoration and caves (see WorldGenerator.ScheduleTerrain).
Used to decide the structures of a chunk and as the base of its final voxels. Pooled by the StructurePlanner
*/
public class ProtoChunk{
	public ushort[] voxels = new ushort[Chunk.chunkWidth*Chunk.chunkDepth*Chunk.chunkWidth];
	public float[] heightMap = new float[(Chunk.chunkWidth+1)*(Chunk.chunkWidth+1)];
	// Surface only: height map of the terrain before outcrops and caves. Holds the auxiliary map of the other layers, so read it with GetGroundMap
	public float[] groundMap = new float[(Chunk.chunkWidth+1)*(Chunk.chunkWidth+1)];
	public ChunkPos pos;
	public byte biome;
	public BiomeNeighborhood neighborhood;

	// Ground that belowGround structures can't go above (see Structure.belowGround). Null outside of the Surface, which has no open ground to protect
	public float[] GetGroundMap(){
		return this.pos.y == (byte)ChunkDepthID.SURFACE ? this.groundMap : null;
	}
}
