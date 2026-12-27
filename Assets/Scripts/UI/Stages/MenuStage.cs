using UnityEngine;

/*
Client only. The built chunk of a stage (see MenuStageProfile and Game Details/Menu_Stages.md). It goes through the same light calculation and
ChunkBuildSlot as the chunks of the world, but all at once in the constructor, so it's complete in the first frame it's shown.

It's the IChunkProvider of that chunk: its 8 neighbors are a single chunk of air under the open sky, which is only ever read
*/
public class MenuStage : IChunkProvider{
	// Stages are in the Surface layer, the only one under the open sky
	private static readonly ChunkPos POSITION = new ChunkPos(0, 0, ChunkDepthID.SURFACE);

	private MenuStageProfile profile;
	private Chunk chunk;
	private Chunk air;


	// ChunkBuildResources must be prepared before
	public MenuStage(MenuStageProfile profile, ChunkRenderer renderer){
		this.profile = profile;
		this.air = new Chunk(POSITION);
		this.chunk = new Chunk(POSITION, renderer, null);
		this.chunk.biome = BiomeLoader.DEFAULT_BIOME;

		PlaceBlocks();
		Build();

		// Nothing in a menu collides with blocks or points at them
		this.chunk.objRaycast.SetActive(false);
		this.chunk.objRain.SetActive(false);
	}

	public MenuStageProfile GetProfile(){return this.profile;}

	// Position of a point of the stage in the scene. Its y counts from the bottom of the chunk
	public static Vector3 ToScene(float[] point){
		return new Vector3(point[0], point[1] + POSITION.y * Chunk.chunkDepth, point[2]);
	}

	public void SetActive(bool active){
		this.chunk.obj.SetActive(active);
		this.chunk.objDecal.SetActive(active);
	}

	public void Destroy(){
		VoxelData.ClearChunkProvider(this);
		this.chunk.Destroy();
		this.air.Destroy();
	}

	// IChunkProvider
	public Chunk Get(ChunkPos pos){return pos.Equals(POSITION) ? this.chunk : this.air;}
	public bool Contains(ChunkPos pos){return pos.y == POSITION.y;}
	public bool CanBeDrawn(ChunkPos pos){return Contains(pos);}
	public SunExitMask GetSkyFromAbove(ChunkPos pos){return SunExitMask.ALL;}

	private void PlaceBlocks(){
		ushort[] voxels = new ushort[Chunk.chunkWidth*Chunk.chunkDepth*Chunk.chunkWidth];

		foreach(MenuStageBox box in this.profile.blocks){
			ushort code = VoxelLoader.GetBlockID(box.voxel);
			int maxX = Mathf.Max(box.from[0], box.to[0]);
			int maxY = Mathf.Max(box.from[1], box.to[1]);
			int maxZ = Mathf.Max(box.from[2], box.to[2]);

			for(int x = Mathf.Min(box.from[0], box.to[0]); x <= maxX; x++){
				for(int y = Mathf.Min(box.from[1], box.to[1]); y <= maxY; y++){
					for(int z = Mathf.Min(box.from[2], box.to[2]); z <= maxZ; z++){
						voxels[x*Chunk.chunkWidth*Chunk.chunkDepth + y*Chunk.chunkWidth + z] = code;
						this.chunk.metadata.SetState(x, y, z, box.state);
					}
				}
			}
		}

		this.chunk.BuildOnVoxelData(VoxelData.FromOwnedArray(voxels, POSITION));
	}

	private void Build(){
		ChunkBuildSlot slot = new ChunkBuildSlot();

		VoxelData.SetChunkProvider(this);
		this.air.data.CalculateLightMap(this.air.metadata);
		this.chunk.data.CalculateLightMap(this.chunk.metadata);

		// Both calls wait for the jobs of the step before them
		slot.Schedule(this.chunk, this, false, 0);
		slot.ApplyMeshes();
		slot.FinishBake();
		slot.Dispose();
	}
}
