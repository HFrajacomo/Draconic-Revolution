/*
The candidate spot a spawn attempt is testing, read by the SpawnConditions of a rule
	One instance is reused by the SpawnScheduler for every candidate, so testing allocates nothing
	The light is only estimated when a Light condition asks for it (see SpawnLight), since it's the most expensive part
*/
public class SpawnContext{
	// Voxel the feet of the MOB are in, in world block coordinates
	public int x;
	public int y;
	public int z;
	// Height of the feet inside the layer: 0 is the bottom voxel of the layer's chunk
	public int layerY;
	public ChunkDepthID layer;
	public Chunk chunk;
	public byte biome;
	// Voxel under the feet (0 when the placement isn't GROUND nor SURFACE)
	public ushort groundBlock;
	public SpawnPlacement placement;
	// Minutes since midnight of the Server's clock
	public int minuteOfDay;

	private SpawnLight light;
	private bool hasLight;
	private int naturalLight;
	private int extraLight;


	public SpawnContext(SpawnLight light){
		this.light = light;
	}

	// Sets a new candidate. Its light is estimated again when a condition asks for it
	public void Set(int x, int y, int z, Chunk chunk, ushort groundBlock, SpawnPlacement placement, int minuteOfDay){
		this.x = x;
		this.y = y;
		this.z = z;
		this.layer = (ChunkDepthID)(y / Chunk.chunkDepth);
		this.layerY = y - (int)this.layer * Chunk.chunkDepth;
		this.chunk = chunk;
		this.biome = chunk.biome;
		this.groundBlock = groundBlock;
		this.placement = placement;
		this.minuteOfDay = minuteOfDay;
		this.hasLight = false;
	}

	public int GetNaturalLight(){
		EnsureLight();
		return this.naturalLight;
	}

	public int GetExtraLight(){
		EnsureLight();
		return this.extraLight;
	}

	private void EnsureLight(){
		if(this.hasLight)
			return;

		this.light.Estimate(this.x, this.y, this.z, out this.naturalLight, out this.extraLight);
		this.hasLight = true;
	}
}
