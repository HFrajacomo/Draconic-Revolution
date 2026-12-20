using System.Collections.Generic;

/*
What SpawnLight needs to know about one loaded chunk, made in one pass over its voxels
	top: highest opaque voxel of each column (x*16 + z), as a height inside the layer. -1 when the column has none
	emitters: every voxel that emits light (luminosity), sorted by height so a light estimate only reads the heights near it
	A chunk whose version changed (a voxel was placed or broken) or that was replaced by another is read again
*/
public class SpawnChunkHints{
	public Chunk chunk;
	public int version;
	public short[] top = new short[Chunk.chunkWidth * Chunk.chunkWidth];
	public List<SpawnLightEmitter> emitters = new List<SpawnLightEmitter>();

	private static readonly EmitterHeightComparer HEIGHT_ORDER = new EmitterHeightComparer();


	public bool IsCurrent(Chunk chunk){
		return this.chunk == chunk && this.version == GetVersion(chunk);
	}

	public void Build(Chunk chunk, byte[] luminosity){
		ushort[] data = chunk.data.GetData();
		int index;
		ushort code;
		short highest;

		this.chunk = chunk;
		this.version = GetVersion(chunk);
		this.emitters.Clear();

		for(int x=0; x < Chunk.chunkWidth; x++){
			for(int z=0; z < Chunk.chunkWidth; z++){
				highest = -1;

				for(int y=0; y < Chunk.chunkDepth; y++){
					index = x*Chunk.chunkWidth*Chunk.chunkDepth + y*Chunk.chunkWidth + z;
					code = data[index];

					if(code == 0)
						continue;
					if((NavTables.flags[code] & NavTables.OPAQUE) != 0)
						highest = (short)y;
					if(luminosity[code] > 0)
						this.emitters.Add(new SpawnLightEmitter((byte)x, (byte)y, (byte)z, luminosity[code]));
				}

				this.top[x*Chunk.chunkWidth + z] = highest;
			}
		}

		this.emitters.Sort(HEIGHT_ORDER);
	}

	// First emitter at or above a height (binary search)
	public int FirstEmitterAt(int y){
		int low = 0;
		int high = this.emitters.Count;
		int middle;

		while(low < high){
			middle = (low + high) >> 1;

			if(this.emitters[middle].y < y)
				low = middle + 1;
			else
				high = middle;
		}

		return low;
	}

	private static int GetVersion(Chunk chunk){
		return chunk.changeSet == null ? 0 : chunk.changeSet.GetVersion();
	}

	private class EmitterHeightComparer : IComparer<SpawnLightEmitter>{
		public int Compare(SpawnLightEmitter a, SpawnLightEmitter b){return a.y.CompareTo(b.y);}
	}
}
