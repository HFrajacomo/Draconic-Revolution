using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;

/*
Client only. The built chunks of a stage (see MenuStageProfile and Game Details/Menu_Stages.md). They go through the same light calculation and
ChunkBuildSlot as the chunks of the world, but all at once in the constructor, so the stage is complete in the first frame it's shown.

It's the IChunkProvider of those chunks: every chunk around them is a single chunk of air, which is only ever read. Stages in the Surface are under
the open sky, and the ones below it get no sky light.

Stages have no light of their own: only the sky, the sun and the light of their blocks, like in a world. Torches have their flame and realtime light too

A stage with grass has its own FoliageRenderer, because all stages use the same chunk positions
*/
public class MenuStage : IChunkProvider{
	// Border codes of VoxelData.PropagateLight
	private static readonly byte BORDER_XP = 1;
	private static readonly byte BORDER_ZP = 3;
	// Light crosses at most this many chunks before it fades. Stops before if nothing changes
	private static readonly int LIGHT_PASSES = 3;
	// Every blade of the stage is drawn, so the "Foliage Distance" option doesn't thin the grass of menus
	private static readonly float FOLIAGE_DISTANCE = 96f;

	private MenuStageProfile profile;
	private ChunkDepthID layer;
	private int sizeX;
	private int sizeZ;
	private Chunk[] chunks; // By x*sizeZ + z
	private Chunk air;
	private FoliageRenderer foliage; // null without grass
	private GameObject flameParent;
	private List<Flame> flames = new List<Flame>();
	private RealtimeLightHandler lightHandler; // The one that has the lights of the flames, or null while they're off


	// ChunkBuildResources must be prepared before. camera, sun and moon are the ones the grass is drawn with
	public MenuStage(string name, MenuStageProfile profile, ChunkRenderer renderer, Camera camera, Light sun, Light moon){
		Stopwatch watch = Stopwatch.StartNew();

		this.profile = profile;
		this.layer = profile.GetLayer();
		this.sizeX = profile.GetSize()[0];
		this.sizeZ = profile.GetSize()[1];
		this.chunks = new Chunk[this.sizeX*this.sizeZ];
		this.air = new Chunk(new ChunkPos(-1, -1, this.layer));
		this.air.biome = profile.GetBiome();

		if(profile.HasGrass())
			this.foliage = new FoliageRenderer(this, () => camera, () => FoliageRenderer.PickShadowLight(sun, moon), FOLIAGE_DISTANCE);

		PlaceBlocks(renderer);
		CalculateLight();
		Build();
		BuildObjects(renderer.transform);
	}

	public MenuStageProfile GetProfile(){return this.profile;}

	// Position of a point of the stage in the scene. Its y counts from the bottom of the chunks
	public Vector3 ToScene(float[] point){
		return new Vector3(point[0], point[1] + (int)this.layer * Chunk.chunkDepth, point[2]);
	}

	public void SetActive(bool active){
		foreach(Chunk chunk in this.chunks){
			chunk.obj.SetActive(active);
			chunk.objDecal.SetActive(active);
		}

		this.flameParent.SetActive(active);

		if(!active)
			TurnOffFlames();
	}

	/*
	Called by the voxels that have a flame (VoxelBehaviour.OnStageBuild)
		fire is an object already in its place, which the stage keeps
		lightProfile is the path of the template of its light (see RealtimeLightHandler)
	*/
	public void AddFlame(ChunkPos pos, int x, int y, int z, GameObject fire, string lightProfile){
		fire.transform.SetParent(this.flameParent.transform, true);
		this.flames.Add(new Flame{pos = pos, x = x, y = y, z = z, fire = fire, lightProfile = lightProfile});
	}

	public bool HasFlames(){return this.flames.Count > 0;}

	// Lights of the flames. They go out when the stage is hidden, as all stages use the same chunk positions
	public void TurnOnFlames(RealtimeLightHandler handler){
		this.lightHandler = handler;

		foreach(Flame flame in this.flames)
			handler.AddStaticLight(flame.pos, flame.x, flame.y, flame.z, flame.fire.transform.position, flame.lightProfile);
	}

	/*
	Voxel light of a character whose feet are at a point of the stage, as EntityVoxelLight takes it from the world: the brightest of the block it's in and
	the one above it
	*/
	public void GetActorLight(float[] feet, out float natural, out float extra){
		int x = Mathf.RoundToInt(feet[0]);
		int y = Mathf.RoundToInt(feet[1] + 0.25f);
		int z = Mathf.RoundToInt(feet[2]);
		Chunk chunk = Get(new ChunkPos(Mathf.FloorToInt((float)x / Chunk.chunkWidth), Mathf.FloorToInt((float)z / Chunk.chunkWidth), this.layer));

		x &= Chunk.chunkWidth - 1;
		z &= Chunk.chunkWidth - 1;
		natural = Mathf.Max(chunk.data.GetLight(x, y, z), chunk.data.GetLight(x, y + 1, z)) / 15f;
		extra = Mathf.Max(0, Mathf.Max(chunk.data.GetLight(x, y, z, isNatural:false), chunk.data.GetLight(x, y + 1, z, isNatural:false)) - 1) / 15f;
	}

	// Draws the grass. Must run every frame the stage is shown, after the camera moved
	public void RenderFoliage(){
		if(this.foliage != null)
			this.foliage.Render();
	}

	// Only when the scene closes, so the lights of its flames are destroyed too
	public void Destroy(){
		VoxelData.ClearChunkProvider(this);

		// Chunks take their grass out of the FoliageRenderer, so it goes last
		foreach(Chunk chunk in this.chunks)
			chunk.Destroy();

		this.air.Destroy();

		if(this.foliage != null)
			this.foliage.Dispose();
		Object.Destroy(this.flameParent);
	}

	// IChunkProvider
	public Chunk Get(ChunkPos pos){
		if(pos.x < 0 || pos.x >= this.sizeX || pos.z < 0 || pos.z >= this.sizeZ)
			return this.air;

		return this.chunks[pos.x*this.sizeZ + pos.z];
	}

	public bool Contains(ChunkPos pos){return pos.y == (byte)this.layer;}
	public bool CanBeDrawn(ChunkPos pos){return Contains(pos);}
	public SunExitMask GetSkyFromAbove(ChunkPos pos){return this.layer == ChunkDepthID.SURFACE ? SunExitMask.ALL : SunExitMask.NONE;}

	private void PlaceBlocks(ChunkRenderer renderer){
		MenuStageBlocks blocks = new MenuStageBlocks(this.profile);
		ChunkPos pos;
		Chunk chunk;

		for(int x=0; x < this.sizeX; x++){
			for(int z=0; z < this.sizeZ; z++){
				pos = new ChunkPos(x, z, this.layer);
				chunk = new Chunk(pos, renderer, null);
				chunk.biome = this.profile.GetBiome();
				chunk.SetStageFoliage(this.foliage);
				chunk.BuildOnVoxelData(VoxelData.FromOwnedArray(blocks.GetChunk(x, z, chunk.metadata), pos));

				// Nothing in a menu collides with blocks or points at them
				chunk.objRaycast.SetActive(false);
				chunk.objRain.SetActive(false);
				this.chunks[x*this.sizeZ + z] = chunk;
			}
		}
	}

	private void CalculateLight(){
		int changes;

		VoxelData.SetChunkProvider(this);
		this.air.data.CalculateLightMap(this.air.metadata);

		foreach(Chunk chunk in this.chunks)
			chunk.data.CalculateLightMap(chunk.metadata);

		for(int i=0; i < LIGHT_PASSES; i++){
			changes = 0;

			for(int x=0; x < this.sizeX; x++){
				for(int z=0; z < this.sizeZ; z++){
					if(x + 1 < this.sizeX)
						changes |= PropagateLight(this.chunks[x*this.sizeZ + z], this.chunks[(x+1)*this.sizeZ + z], BORDER_XP);
					if(z + 1 < this.sizeZ)
						changes |= PropagateLight(this.chunks[x*this.sizeZ + z], this.chunks[x*this.sizeZ + z + 1], BORDER_ZP);
				}
			}

			if(changes == 0)
				return;
		}
	}

	private static int PropagateLight(Chunk a, Chunk b, byte borderCode){
		return VoxelData.PropagateLight(a.data, a.metadata, b.data, b.metadata, borderCode);
	}

	private void Build(){
		ChunkBuildSlot slot = new ChunkBuildSlot();

		// ApplyMeshes and FinishBake wait for the jobs of the step before them
		foreach(Chunk chunk in this.chunks){
			slot.Schedule(chunk, this, false, 0);
			slot.ApplyMeshes();
			slot.FinishBake();
		}

		slot.Dispose();
	}

	// Everything objects have besides their model
	private void BuildObjects(Transform parent){
		ushort code;

		this.flameParent = new GameObject("Menu Stage Flames");
		this.flameParent.transform.SetParent(parent, false);

		foreach(Chunk chunk in this.chunks){
			for(int x=0; x < Chunk.chunkWidth; x++){
				for(int y=0; y < MenuStageBlocks.HEIGHT; y++){
					for(int z=0; z < Chunk.chunkWidth; z++){
						code = chunk.data.GetCell(x, y, z);

						if(!VoxelLoader.IsBlock(code))
							VoxelLoader.GetObject(code).OnStageBuild(chunk.pos, x, y, z, chunk.metadata.GetState(x, y, z), this);
					}
				}
			}
		}
	}

	private void TurnOffFlames(){
		if(this.lightHandler == null)
			return;

		foreach(Flame flame in this.flames)
			this.lightHandler.RemoveStaticLight(flame.pos, flame.x, flame.y, flame.z);

		this.lightHandler = null;
	}


	private struct Flame{
		public ChunkPos pos;
		public int x;
		public int y;
		public int z;
		public GameObject fire;
		public string lightProfile;
	}
}
