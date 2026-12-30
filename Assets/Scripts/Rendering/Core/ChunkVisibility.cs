using System;
using System.Collections.Generic;
using UnityEngine;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

/*
Client only, owned by the ChunkLoader. Finds which chunks could be seen from the camera through open space, and stops drawing the others,
like the caves under the ground or the ground over a cave (see "Chunk Visibility" in Game Details/Chunk_Renderer.md)
	Every build tells which sides of the cells of its chunk are connected (ChunkSightJob). ChunkSightSweepJob then walks the cells from the camera
	It may show chunks that can't be seen, but must never hide one that can
	It doesn't depend on where the camera looks, so it only runs again when the camera enters another cell or the cells of a chunk change
*/
public class ChunkVisibility{
	// Changed by the ChunkCulling console command. Lasts until the game is closed
	public static bool cullingOn = true;
	private static ChunkVisibility current;

	// Blocks around the camera whose cells also count as the camera's, for cameras that move after the sweep of the frame
	private static readonly float CAMERA_MARGIN = 2f;

	private readonly Func<Camera> getCamera;
	private readonly Func<Light> getShadowLight;

	// Chunks and cells of the StreamWindow. Chunks that aren't built yet are null and their cells are open
	private Chunk[] chunks = new Chunk[0];
	private NativeArray<ushort> cells;
	private NativeArray<byte> seen;
	private int side = 0;
	private int layers = 0;
	private int minX, minY, minZ;

	// What the last sweep was made for
	private int3 startMin;
	private int3 startMax;
	private bool cameraInside = false;
	private bool cellsChanged = true;
	private bool wasOn = true;
	private bool hadShadows = false;
	private bool hadLightFromAbove = false;

	private readonly System.Diagnostics.Stopwatch stopwatch = new System.Diagnostics.Stopwatch();
	private double lastSweepTime = 0d;
	private bool isDisposed = false;


	public ChunkVisibility(Func<Camera> getCamera, Func<Light> getShadowLight){
		this.getCamera = getCamera;
		this.getShadowLight = getShadowLight;
		ChunkVisibility.current = this;
	}

	// The StreamWindow moved: what is known of its chunks is placed again
	public void SetWindow(StreamWindow window, Dictionary<ChunkPos, Chunk> loadedChunks){
		int count;

		this.side = window.GetSide();
		this.layers = window.GetLayerCount();
		this.minX = window.center.x - window.radius;
		this.minZ = window.center.z - window.radius;
		this.minY = window.HasSecondLayer() ? Mathf.Min(window.center.y, window.GetSecondLayer()) : window.center.y;
		count = this.side*this.side*this.layers;

		if(this.chunks.Length != count){
			DisposeArrays();
			this.chunks = new Chunk[count];
			this.cells = new NativeArray<ushort>(count*SightCells.COUNT, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
			this.seen = new NativeArray<byte>(count, Allocator.Persistent);
		}
		else{
			Array.Clear(this.chunks, 0, count);
		}

		for(int i=0; i < this.cells.Length; i++)
			this.cells[i] = SightCells.OPEN;

		foreach(Chunk chunk in loadedChunks.Values){
			int index = GetIndex(chunk.pos);

			if(index < 0 || chunk.GetSightCells() == null)
				continue;

			this.chunks[index] = chunk;
			NativeArray<ushort>.Copy(chunk.GetSightCells(), 0, this.cells, index*SightCells.COUNT, SightCells.COUNT);
		}

		this.cellsChanged = true;
	}

	// A build was applied to a chunk
	public void OnChunkBuilt(Chunk chunk){
		int index = GetIndex(chunk.pos);
		ushort[] chunkCells = chunk.GetSightCells();

		if(index < 0 || chunkCells == null)
			return;

		if(this.chunks[index] != chunk){
			this.chunks[index] = chunk;
			this.cellsChanged = true;
		}

		index *= SightCells.COUNT;

		for(int i=0; i < SightCells.COUNT; i++){
			if(this.cells[index+i] == chunkCells[i])
				continue;

			this.cells[index+i] = chunkCells[i];
			this.cellsChanged = true;
		}
	}

	// Must be called before the chunk is destroyed
	public void OnChunkRemoved(Chunk chunk){
		int index = GetIndex(chunk.pos);

		if(index < 0 || this.chunks[index] != chunk)
			return;

		this.chunks[index] = null;
		index *= SightCells.COUNT;

		for(int i=0; i < SightCells.COUNT; i++)
			this.cells[index+i] = SightCells.OPEN;

		this.cellsChanged = true;
	}

	/*
	Runs once per frame, after the builds of the frame were applied and the camera moved. The sweep starts and ends here,
	so a broken wall or a new cell of the camera never shows a frame with missing chunks
	*/
	public void Update(){
		Camera camera = this.getCamera();
		Light light;
		bool hasShadows, lightFromAbove;

		if(this.isDisposed || this.chunks.Length == 0 || camera == null)
			return;

		light = this.getShadowLight();
		hasShadows = light != null;
		lightFromAbove = hasShadows && light.transform.forward.y < 0f;

		if(!FindStart(camera.transform.position) && !this.cellsChanged && cullingOn == this.wasOn && hasShadows == this.hadShadows && lightFromAbove == this.hadLightFromAbove)
			return;

		this.cellsChanged = false;
		this.wasOn = cullingOn;
		this.hadShadows = hasShadows;
		this.hadLightFromAbove = lightFromAbove;

		if(!cullingOn || !this.cameraInside){
			ShowAll();
			return;
		}

		Sweep();
		Apply();
	}

	// Finds the cells the camera is in. Returns whether they changed
	private bool FindStart(Vector3 camera){
		double x = (double)camera.x + WorldOrigin.GetOffsetX();
		double z = (double)camera.z + WorldOrigin.GetOffsetZ();
		int3 size = GetSize();
		int3 cell = new int3(ToCell(x) - this.minX, ToCell(camera.y) - this.minY*SightCells.COUNT, ToCell(z) - this.minZ);
		int3 min = new int3(ToCell(x - CAMERA_MARGIN) - this.minX, ToCell(camera.y - CAMERA_MARGIN) - this.minY*SightCells.COUNT, ToCell(z - CAMERA_MARGIN) - this.minZ);
		int3 max = new int3(ToCell(x + CAMERA_MARGIN) - this.minX, ToCell(camera.y + CAMERA_MARGIN) - this.minY*SightCells.COUNT, ToCell(z + CAMERA_MARGIN) - this.minZ);
		bool inside = math.all(cell >= 0) && math.all(cell < size);
		bool changed;

		min = math.clamp(min, 0, size - 1);
		max = math.clamp(max, 0, size - 1);
		changed = inside != this.cameraInside || math.any(min != this.startMin) || math.any(max != this.startMax);

		this.startMin = min;
		this.startMax = max;
		this.cameraInside = inside;

		return changed;
	}

	private void Sweep(){
		this.stopwatch.Restart();

		for(int i=0; i < this.seen.Length; i++)
			this.seen[i] = 0;

		ChunkSightSweepJob job = new ChunkSightSweepJob{
			size = GetSize(),
			startMin = this.startMin,
			startMax = this.startMax,
			cells = this.cells,
			seen = this.seen
		};

		job.Schedule(ChunkSightSweepJob.OCTANTS, 1).Complete();

		this.lastSweepTime = this.stopwatch.Elapsed.TotalMilliseconds;
	}

	/*
	Chunks that can't be seen still cast the shadows of the sun and the moon, or their light would get into the caves under them.
	The light only comes from above, so a layer under the camera's of which nothing is seen has no shadow to give
	*/
	private void Apply(){
		int layerSize = this.side*this.side;
		int cameraLayer = this.startMax.y / SightCells.COUNT;

		for(int layer=0; layer < this.layers; layer++){
			int start = layer*layerSize;
			bool needsShadows = this.hadShadows;

			if(needsShadows && this.hadLightFromAbove && layer < cameraLayer)
				needsShadows = IsLayerSeen(start, layerSize);

			for(int i=start; i < start+layerSize; i++){
				if(this.chunks[i] == null)
					continue;

				if(this.seen[i] != 0 || IsNextToCamera(i - start, layer))
					this.chunks[i].SetSight(ChunkSight.SHOWN);
				else
					this.chunks[i].SetSight(needsShadows ? ChunkSight.SHADOW_ONLY : ChunkSight.HIDDEN);
			}
		}
	}

	private bool IsLayerSeen(int start, int layerSize){
		for(int i=start; i < start+layerSize; i++){
			if(this.seen[i] != 0)
				return true;
		}

		return false;
	}

	// The cells around the camera's are always drawn
	private bool IsNextToCamera(int indexInLayer, int layer){
		int x = indexInLayer / this.side;
		int z = indexInLayer % this.side;

		if(x < this.startMin.x-1 || x > this.startMax.x+1 || z < this.startMin.z-1 || z > this.startMax.z+1)
			return false;

		return layer >= (this.startMin.y-1) / SightCells.COUNT && layer <= (this.startMax.y+1) / SightCells.COUNT;
	}

	private void ShowAll(){
		for(int i=0; i < this.chunks.Length; i++){
			if(this.chunks[i] != null)
				this.chunks[i].SetSight(ChunkSight.SHOWN);
		}
	}

	// Position of a chunk in the window, or -1 if it's outside
	private int GetIndex(ChunkPos pos){
		int x = pos.x - this.minX;
		int y = pos.y - this.minY;
		int z = pos.z - this.minZ;

		if(x < 0 || x >= this.side || z < 0 || z >= this.side || y < 0 || y >= this.layers)
			return -1;

		return (y*this.side + x)*this.side + z;
	}

	private int3 GetSize(){return new int3(this.side, this.layers*SightCells.COUNT, this.side);}

	// Voxels are centered on whole coordinates
	private static int ToCell(double position){return (int)Math.Floor((position + 0.5d) / SightCells.SIZE);}

	// Turns the culling on or off right away and describes the result. For the ChunkCulling console command
	public static string SetCulling(bool on){
		int shown = 0;
		int shadowOnly = 0;
		int hidden = 0;

		cullingOn = on;

		if(current == null || current.chunks.Length == 0)
			return "Chunk culling is " + (on ? "on" : "off");

		current.Update();

		for(int i=0; i < current.chunks.Length; i++){
			if(current.chunks[i] == null)
				continue;

			switch(current.chunks[i].GetSight()){
				case ChunkSight.SHOWN:
					shown++;
					break;
				case ChunkSight.SHADOW_ONLY:
					shadowOnly++;
					break;
				default:
					hidden++;
					break;
			}
		}

		return "Chunk culling is " + (on ? "on" : "off") + ". Chunks: " + shown + " shown, " + shadowOnly + " only casting shadows, " + hidden + " hidden. Last sweep: " + current.lastSweepTime.ToString("0.00") + " ms";
	}

	public void Dispose(){
		if(this.isDisposed)
			return;

		this.isDisposed = true;
		this.chunks = new Chunk[0];
		DisposeArrays();

		if(ChunkVisibility.current == this)
			ChunkVisibility.current = null;
	}

	private void DisposeArrays(){
		if(this.cells.IsCreated)
			this.cells.Dispose();
		if(this.seen.IsCreated)
			this.seen.Dispose();
	}
}
