using System.Collections.Generic;

/*
Estimates voxel light on the Server, which has no LightingSystem (only clients compute light)
	Light can't travel more than 15 voxels, so only the chunks within 15 blocks are read, through cached SpawnChunkHints
	natural: light from the sky, Surface layer only. 15 above the highest opaque voxel of the column. Below it, the best of every
	column within 15 blocks of 15 - (horizontal distance + depth under that column's top): sky light spreading sideways and down
	extra: the best of every light emitter within 15 blocks of its level - (manhattan distance)
	It's an approximation: walls don't stop the spread, so light can reach around corners where clients would see darkness,
	and state-dependent emitters (a lit or unlit furnace) always count as lit
*/
public class SpawnLight{
	private ChunkLoader_Server cl;
	private Dictionary<ChunkPos, SpawnChunkHints> hints = new Dictionary<ChunkPos, SpawnChunkHints>();
	private Stack<SpawnChunkHints> pool = new Stack<SpawnChunkHints>();

	// Light level of every voxel code (low nibble of luminosity), built at load
	private static byte[] luminosity = new byte[NavTables.CODE_COUNT];

	public static readonly int MAX_LEVEL = 15;
	private static readonly int REACH = MAX_LEVEL - 1;


	public SpawnLight(ChunkLoader_Server cl){
		this.cl = cl;
	}

	// Reads the luminosity of every voxel. Called by the SpawnLoader after the VoxelLoader
	public static void BuildTable(){
		int blocks = VoxelLoader.GetLoadedBlockCount();
		int objects = VoxelLoader.GetLoadedObjectCount();

		System.Array.Clear(luminosity, 0, luminosity.Length);

		for(int i=0; i < blocks; i++)
			luminosity[i] = (byte)(VoxelLoader.GetBlock((ushort)i).luminosity & 0x0F);

		for(int i=0; i < objects; i++)
			luminosity[ushort.MaxValue - i] = (byte)(VoxelLoader.GetObject((ushort)(ushort.MaxValue - i)).luminosity & 0x0F);
	}

	// Drops the hints of a chunk that left the Server
	public void ForgetChunk(ChunkPos pos){
		SpawnChunkHints chunkHints;

		if(!this.hints.TryGetValue(pos, out chunkHints))
			return;

		chunkHints.chunk = null;
		chunkHints.emitters.Clear();
		this.pool.Push(chunkHints);
		this.hints.Remove(pos);
	}

	public int CachedChunks(){return this.hints.Count;}

	// Light at a voxel, in world block coordinates
	public void Estimate(int x, int y, int z, out int natural, out int extra){
		int layer = y / Chunk.chunkDepth;
		int layerY = y - layer * Chunk.chunkDepth;
		int minChunkX = TerrainReader.FloorDiv(x - REACH, Chunk.chunkWidth);
		int maxChunkX = TerrainReader.FloorDiv(x + REACH, Chunk.chunkWidth);
		int minChunkZ = TerrainReader.FloorDiv(z - REACH, Chunk.chunkWidth);
		int maxChunkZ = TerrainReader.FloorDiv(z + REACH, Chunk.chunkWidth);
		bool surface = layer == (int)ChunkDepthID.SURFACE;
		SpawnChunkHints chunkHints;

		natural = 0;
		extra = 0;

		// Own column first: open sky is the most common answer, and it can't be beaten
		if(surface && TryGetHints(new ChunkPos(TerrainReader.FloorDiv(x, Chunk.chunkWidth), TerrainReader.FloorDiv(z, Chunk.chunkWidth), layer), out chunkHints)){
			if(layerY > chunkHints.top[Local(x)*Chunk.chunkWidth + Local(z)])
				natural = MAX_LEVEL;
		}

		for(int cx=minChunkX; cx <= maxChunkX; cx++){
			for(int cz=minChunkZ; cz <= maxChunkZ; cz++){
				if(!TryGetHints(new ChunkPos(cx, cz, layer), out chunkHints))
					continue;

				if(surface && natural < MAX_LEVEL)
					natural = System.Math.Max(natural, NaturalFrom(chunkHints, cx, cz, x, layerY, z));
				if(extra < MAX_LEVEL)
					extra = System.Math.Max(extra, ExtraFrom(chunkHints, cx, cz, x, layerY, z));
			}
		}
	}

	private static int NaturalFrom(SpawnChunkHints chunkHints, int chunkX, int chunkZ, int x, int layerY, int z){
		int startX = System.Math.Max(0, x - REACH - chunkX*Chunk.chunkWidth);
		int endX = System.Math.Min(Chunk.chunkWidth - 1, x + REACH - chunkX*Chunk.chunkWidth);
		int startZ = System.Math.Max(0, z - REACH - chunkZ*Chunk.chunkWidth);
		int endZ = System.Math.Min(Chunk.chunkWidth - 1, z + REACH - chunkZ*Chunk.chunkWidth);
		int best = 0;
		int distance, depth, value;

		for(int lx=startX; lx <= endX; lx++){
			for(int lz=startZ; lz <= endZ; lz++){
				distance = System.Math.Abs(chunkX*Chunk.chunkWidth + lx - x) + System.Math.Abs(chunkZ*Chunk.chunkWidth + lz - z);

				if(distance > REACH)
					continue;

				depth = chunkHints.top[lx*Chunk.chunkWidth + lz] + 1 - layerY;
				value = MAX_LEVEL - distance - (depth > 0 ? depth : 0);

				if(value > best)
					best = value;
			}
		}

		return best;
	}

	private static int ExtraFrom(SpawnChunkHints chunkHints, int chunkX, int chunkZ, int x, int layerY, int z){
		List<SpawnLightEmitter> emitters = chunkHints.emitters;
		int best = 0;
		int value;
		SpawnLightEmitter emitter;

		for(int i=chunkHints.FirstEmitterAt(layerY - REACH); i < emitters.Count; i++){
			emitter = emitters[i];

			if(emitter.y > layerY + REACH)
				break;

			value = emitter.level - System.Math.Abs(chunkX*Chunk.chunkWidth + emitter.x - x) - System.Math.Abs(emitter.y - layerY) - System.Math.Abs(chunkZ*Chunk.chunkWidth + emitter.z - z);

			if(value > best){
				best = value;

				if(best >= MAX_LEVEL)
					break;
			}
		}

		return best;
	}

	private bool TryGetHints(ChunkPos pos, out SpawnChunkHints chunkHints){
		Chunk chunk;

		if(!this.cl.TryGetChunk(pos, out chunk)){
			chunkHints = null;
			return false;
		}

		if(!this.hints.TryGetValue(pos, out chunkHints)){
			chunkHints = this.pool.Count > 0 ? this.pool.Pop() : new SpawnChunkHints();
			chunkHints.Build(chunk, luminosity);
			this.hints.Add(pos, chunkHints);
		}
		else if(!chunkHints.IsCurrent(chunk))
			chunkHints.Build(chunk, luminosity);

		return true;
	}

	private static int Local(int value){
		return value - TerrainReader.FloorDiv(value, Chunk.chunkWidth) * Chunk.chunkWidth;
	}
}
