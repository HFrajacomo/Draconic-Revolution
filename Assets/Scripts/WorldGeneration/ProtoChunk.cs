/*
Terrain of a chunk before structures: terrain, decoration and caves (see WorldGenerator.ScheduleTerrain).
Used to decide the structures of a chunk and as the base of its final voxels. Pooled by the StructurePlanner
*/
public class ProtoChunk{
	public ushort[] voxels = new ushort[Chunk.chunkWidth*Chunk.chunkDepth*Chunk.chunkWidth];
	public float[] heightMap = new float[(Chunk.chunkWidth+1)*(Chunk.chunkWidth+1)];
	public ChunkPos pos;
	public byte biome;
	public BiomeNeighborhood neighborhood;
}
