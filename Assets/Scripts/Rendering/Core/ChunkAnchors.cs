using Unity.Collections;

/*
Client only. Anchor voxels of a chunk, found by FindAnchorsJob when the chunk is received and again whenever one of its voxels changes.
For every Anchor: the exact amount of its voxels in the chunk and a uniform random sample of their voxel indices.
Owned by the chunk (Chunk.anchors) and kept by the AnchorHandler
*/
public class ChunkAnchors{
	public static readonly int MAX_SAMPLES = 64;

	private int[] totals;
	private int[] sampleCounts;
	private int[] samples;


	public ChunkAnchors(int anchorCount){
		this.totals = new int[anchorCount];
		this.sampleCounts = new int[anchorCount];
		this.samples = new int[anchorCount * MAX_SAMPLES];
	}

	// Copies the result of a FindAnchorsJob. Returns false if the chunk has no Anchor voxels at all
	public bool Set(NativeArray<int> jobTotals, NativeArray<int> jobSamples){
		bool hasAny = false;
		int count;

		for(int a=0; a < this.totals.Length; a++){
			this.totals[a] = jobTotals[a];
			count = jobTotals[a] < MAX_SAMPLES ? jobTotals[a] : MAX_SAMPLES;
			this.sampleCounts[a] = count;

			for(int i=0; i < count; i++)
				this.samples[a*MAX_SAMPLES + i] = jobSamples[a*MAX_SAMPLES + i];

			if(count > 0)
				hasAny = true;
		}

		return hasAny;
	}

	public int GetTotal(int anchor){return this.totals[anchor];}
	public int GetSampleCount(int anchor){return this.sampleCounts[anchor];}
	public int GetSample(int anchor, int i){return this.samples[anchor*MAX_SAMPLES + i];}
}
