using UnityEngine;

/*
Reads voxels of the Server's loaded chunks for the entity simulation, in absolute world block coordinates
	Consecutive reads usually hit the same chunk, so the last chunk found is kept and the chunk dictionary is skipped
	Chunks can be unloaded or replaced between ticks, so EntityHandler_Server invalidates the cache before every tick
	Unloaded chunks and positions outside the world read as air (0)
*/
public class TerrainReader{
	private ChunkLoader_Server cl;
	private Chunk cachedChunk;
	private ChunkPos cachedPos;
	private bool hasCache;

	private static readonly int WORLD_HEIGHT = Chunk.chunkDepth * (Chunk.chunkMaxY + 1);


	public TerrainReader(ChunkLoader_Server cl){
		this.cl = cl;
	}

	public void SetChunkLoader(ChunkLoader_Server cl){
		this.cl = cl;
		Invalidate();
	}

	public void Invalidate(){
		this.hasCache = false;
		this.cachedChunk = null;
	}

	public ushort GetBlock(int x, int y, int z){
		Chunk chunk;

		if(!TryGetChunk(x, y, z, out chunk))
			return 0;

		return chunk.data.GetCell(x - this.cachedPos.x*Chunk.chunkWidth, y - this.cachedPos.y*Chunk.chunkDepth, z - this.cachedPos.z*Chunk.chunkWidth);
	}

	public ushort GetState(int x, int y, int z){
		Chunk chunk;

		if(!TryGetChunk(x, y, z, out chunk))
			return 0;

		return chunk.metadata.GetState(x - this.cachedPos.x*Chunk.chunkWidth, y - this.cachedPos.y*Chunk.chunkDepth, z - this.cachedPos.z*Chunk.chunkWidth);
	}

	private bool TryGetChunk(int x, int y, int z, out Chunk chunk){
		if(y < 0 || y >= WORLD_HEIGHT || this.cl == null){
			chunk = null;
			return false;
		}

		ChunkPos pos = new ChunkPos(FloorDiv(x, Chunk.chunkWidth), FloorDiv(z, Chunk.chunkWidth), y / Chunk.chunkDepth);

		if(this.hasCache && this.cachedPos == pos){
			chunk = this.cachedChunk;
			return true;
		}

		if(!this.cl.TryGetChunk(pos, out chunk))
			return false;

		this.cachedChunk = chunk;
		this.cachedPos = pos;
		this.hasCache = true;
		return true;
	}

	private static int FloorDiv(int a, int b){
		return a >= 0 ? a / b : ((a + 1) / b) - 1;
	}
}
