using System.Collections.Generic;

/*
An active spawn cell of the SpawnScheduler: cellChunks × cellChunks chunks of one layer, and the ones of them some client has loaded
	Populations and caps are counted per cell, so players standing together share the cells around them
*/
public class SpawnCell{
	public ChunkDepthID layer;
	public int cellX;
	public int cellZ;
	public List<ChunkPos> chunks = new List<ChunkPos>();
	// Rebuild of the SpawnScheduler that last found it active
	public int version;


	public void Set(ChunkDepthID layer, int cellX, int cellZ){
		this.layer = layer;
		this.cellX = cellX;
		this.cellZ = cellZ;
		this.chunks.Clear();
	}

	public static long Key(ChunkDepthID layer, int cellX, int cellZ){
		return ((long)(uint)cellX << 32) | ((long)(ushort)cellZ << 8) | (long)(byte)layer;
	}
}
