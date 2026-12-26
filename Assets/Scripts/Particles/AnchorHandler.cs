using System.Collections.Generic;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

/*
Client only. Keeps the Anchor voxels of every chunk (ChunkAnchors) in sync with the voxels and turns the Anchors near the camera into levels.
Chunks are scanned when received and again when their voxels change, never because the camera moved.
Every ESTIMATE_INTERVAL, if the camera moved or a nearby chunk changed, the amount of Anchor voxels in range of every Anchor is estimated
from the samples of the chunks the range overlaps: total * (samples in range / samples) per chunk.
The same pass gathers the samples particles may spawn from (GetNearby). Those come from a circle of the same radius that moves ahead of the camera
with its speed (LEAD_SECONDS of travel, at most MAX_LEAD_DISTANCE), so a moving player finds new spawn points ahead instead of behind.
The estimate always uses the circle around the camera, so levels don't depend on speed.
That circle also gives how close the Anchor voxels are and where (GetCloseness and GetDirection), used by the AmbientSoundHandler.
Owned by the ChunkLoader
*/
public class AnchorHandler{
	private static readonly float ESTIMATE_INTERVAL = 0.25f;
	private static readonly int MOVE_THRESHOLD_SQR = 4;    // Squared blocks the camera must move to estimate again
	private static readonly int RESCANS_PER_TICK = 4;      // Changed chunks scanned again per frame
	private static readonly float LEAD_SECONDS = 3f;       // Travel time the spawn circle is moved ahead of the camera
	private static readonly int MAX_LEAD_DISTANCE = 32;    // Furthest the spawn circle is moved ahead of the camera, in blocks
	private static readonly float MIN_LEAD_SPEED = 0.5f;   // Below this horizontal speed the spawn circle stays on the camera
	private static readonly float TELEPORT_SPEED = 30f;    // Instant speeds above this are teleports and reset the velocity
	private static readonly float VELOCITY_SMOOTHING = 0.3f;

	// Draws the nearby samples in the Scene view and logs level changes
	public static bool showDebug = false;

	private ChunkLoader cl;
	private int anchorCount;
	private int chunkReach;          // Horizontal chunks around the camera chunk that the largest range can overlap
	private int maxVerticalRange;

	private NativeArray<int> jobTotals;
	private NativeArray<int> jobSamples;

	private HashSet<ChunkPos> dirtySet = new HashSet<ChunkPos>();
	private List<ChunkPos> dirtyList = new List<ChunkPos>();

	private float[] estimates;
	private float[] closeness;
	private Vector3[] directions;
	private int[] levels;
	private List<AnchorSample>[] nearby;

	private float timer = 0f;
	private int3 lastCenter;
	private int3 lastSpawnCenter;

	// Horizontal camera velocity in blocks per second, from absolute positions so floating origin shifts aren't movement
	private Vector2 cameraVelocity;
	private Vector3 lastAbsolutePosition;
	private bool hasPosition = false;
	private bool hasEstimated = false;
	private bool changedNearby = false;
	private bool isDisposed = false;


	public AnchorHandler(ChunkLoader cl){
		int maxRadius = 0;

		this.cl = cl;
		this.anchorCount = AnchorLoader.Count();
		this.estimates = new float[this.anchorCount];
		this.closeness = new float[this.anchorCount];
		this.directions = new Vector3[this.anchorCount];
		this.levels = new int[this.anchorCount];
		this.nearby = new List<AnchorSample>[this.anchorCount];

		for(int i=0; i < this.anchorCount; i++){
			this.nearby[i] = new List<AnchorSample>();
			maxRadius = math.max(maxRadius, AnchorLoader.Get(i).radius);
			this.maxVerticalRange = math.max(this.maxVerticalRange, AnchorLoader.Get(i).verticalRange);
		}

		this.chunkReach = (maxRadius + MAX_LEAD_DISTANCE + Chunk.chunkWidth - 1) / Chunk.chunkWidth + 1;

		if(this.anchorCount > 0){
			this.jobTotals = new NativeArray<int>(this.anchorCount, Allocator.Persistent);
			this.jobSamples = new NativeArray<int>(this.anchorCount * ChunkAnchors.MAX_SAMPLES, Allocator.Persistent);
		}
	}

	public int Count(){return this.anchorCount;}
	public int GetLevel(int anchor){return this.levels[anchor];}
	public float GetEstimate(int anchor){return this.estimates[anchor];}
	// Estimated amount of Anchor voxels in range, where each one counts (1 - distance/radius)^2: 1 at the camera, 0 at the edge of the range
	public float GetCloseness(int anchor){return this.closeness[anchor];}

	/*
	Sum of the directions from the camera to those voxels, each one as long as it counts in GetCloseness. Not normalized:
	its length is close to GetCloseness when they're all on the same side, and close to 0 when they're all around
	*/
	public Vector3 GetDirection(int anchor){return this.directions[anchor];}

	public Vector2 GetCameraVelocity(){return this.cameraVelocity;}

	// Samples of the Anchor within its spawn circle at the last estimate. Must not be modified
	public List<AnchorSample> GetNearby(int anchor){return this.nearby[anchor];}

	// Finds the Anchor voxels of a chunk received from the Server, as soon as its voxels exist
	public void OnChunkLoaded(Chunk chunk){
		if(this.anchorCount == 0 || this.isDisposed)
			return;

		if(this.dirtySet.Remove(chunk.pos))
			this.dirtyList.Remove(chunk.pos);

		Scan(chunk);
	}

	// Must be called whenever a voxel of a loaded chunk is changed by the Server. The chunk is scanned again within a few frames
	public void OnVoxelChanged(Chunk chunk){
		if(this.anchorCount == 0 || this.isDisposed)
			return;

		if(this.dirtySet.Add(chunk.pos))
			this.dirtyList.Add(chunk.pos);
	}

	// Called by Chunk.Destroy
	public void OnChunkRemoved(ChunkPos pos){
		if(this.anchorCount == 0 || this.isDisposed)
			return;

		if(this.dirtySet.Remove(pos))
			this.dirtyList.Remove(pos);

		if(IsNear(pos))
			this.changedNearby = true;
	}

	public void Update(){
		int3 center, spawnCenter, moved, spawnMoved;

		if(this.anchorCount == 0 || this.isDisposed)
			return;

		UpdateVelocity();
		RescanDirty();

		this.timer += Time.deltaTime;

		if(this.timer < ESTIMATE_INTERVAL)
			return;

		this.timer = 0f;
		center = GetCameraBlock();
		spawnCenter = GetSpawnCenter(center);
		moved = center - this.lastCenter;
		spawnMoved = spawnCenter - this.lastSpawnCenter;

		if(this.hasEstimated && !this.changedNearby && math.dot(moved, moved) < MOVE_THRESHOLD_SQR && math.dot(spawnMoved, spawnMoved) < MOVE_THRESHOLD_SQR){
			DrawDebug();
			return;
		}

		Estimate(center, spawnCenter);
		DrawDebug();
	}

	public void Dispose(){
		if(this.isDisposed)
			return;

		if(this.anchorCount > 0){
			this.jobTotals.Dispose();
			this.jobSamples.Dispose();
		}

		for(int i=0; i < this.anchorCount; i++)
			this.nearby[i].Clear();

		this.dirtySet.Clear();
		this.dirtyList.Clear();
		this.isDisposed = true;
	}

	private void RescanDirty(){
		int count = math.min(RESCANS_PER_TICK, this.dirtyList.Count);
		ChunkPos pos;

		if(count == 0)
			return;

		for(int i=0; i < count; i++){
			pos = this.dirtyList[i];
			this.dirtySet.Remove(pos);

			if(this.cl.Contains(pos))
				Scan(this.cl.Get(pos));
		}

		this.dirtyList.RemoveRange(0, count);
	}

	private unsafe void Scan(Chunk chunk){
		ushort[] blocks = chunk.data.GetData();
		ushort[] states;
		bool hasAny = false;

		if(blocks == null){
			chunk.anchors = null;
			return;
		}

		states = chunk.metadata.IsStateUniform() ? null : chunk.metadata.GetStateData();

		fixed(ushort* blockPtr = blocks){
			fixed(ushort* statePtr = states){
				FindAnchorsJob job = new FindAnchorsJob{
					blocks = blockPtr,
					states = statePtr,
					stateUniform = chunk.metadata.GetStateUniform(),
					blockAnchorMask = AnchorLoader.blockAnchorMask,
					anchorFace = AnchorLoader.anchorFace,
					anchorNaturalOnly = AnchorLoader.anchorNaturalOnly,
					blockSolid = BlockEncyclopediaECS.blockSolid,
					maxSamples = ChunkAnchors.MAX_SAMPLES,
					seed = math.hash(new int3(chunk.pos.x, chunk.pos.z, chunk.pos.y)),
					totals = this.jobTotals,
					samples = this.jobSamples
				};

				job.Run();
			}
		}

		for(int i=0; i < this.anchorCount; i++){
			if(this.jobTotals[i] > 0){
				hasAny = true;
				break;
			}
		}

		if(hasAny){
			if(chunk.anchors == null)
				chunk.anchors = new ChunkAnchors(this.anchorCount);

			chunk.anchors.Set(this.jobTotals, this.jobSamples);
		}
		else{
			chunk.anchors = null;
		}

		if(IsNear(chunk.pos))
			this.changedNearby = true;
	}

	private void Estimate(int3 center, int3 spawnCenter){
		AnchorRegistration registration;
		List<AnchorSample> list;
		ChunkPos pos;
		Chunk chunk;
		uint bit;
		int minX, maxX, minZ, maxZ, minLayer, maxLayer;
		int sampleCount, inside, index, x, y, z, radiusSqr;
		int3 block, delta, spawnDelta;
		bool inCount, inSpawn;
		ushort code;
		float estimate, closeSum, distance, weight, chunkWeight, scale;
		float3 directionSum, chunkDirection;
		int previousLevel;

		for(int a=0; a < this.anchorCount; a++){
			registration = AnchorLoader.Get(a);
			list = this.nearby[a];
			list.Clear();
			bit = 1u << a;
			estimate = 0f;
			closeSum = 0f;
			directionSum = float3.zero;
			radiusSqr = registration.radius * registration.radius;

			// Both circles: the one around the camera (estimate) and the one ahead of it (spawn samples)
			minX = FloorDiv(math.min(center.x, spawnCenter.x) - registration.radius, Chunk.chunkWidth);
			maxX = FloorDiv(math.max(center.x, spawnCenter.x) + registration.radius, Chunk.chunkWidth);
			minZ = FloorDiv(math.min(center.z, spawnCenter.z) - registration.radius, Chunk.chunkWidth);
			maxZ = FloorDiv(math.max(center.z, spawnCenter.z) + registration.radius, Chunk.chunkWidth);
			minLayer = math.max(0, FloorDiv(center.y - registration.verticalRange, Chunk.chunkDepth));
			maxLayer = math.min(Chunk.chunkMaxY, FloorDiv(center.y + registration.verticalRange, Chunk.chunkDepth));

			for(int cx=minX; cx <= maxX; cx++){
				for(int cz=minZ; cz <= maxZ; cz++){
					for(int layer=minLayer; layer <= maxLayer; layer++){
						pos = new ChunkPos(cx, cz, layer);

						if(!this.cl.Contains(pos))
							continue;

						chunk = this.cl.Get(pos);

						if(chunk.anchors == null)
							continue;

						sampleCount = chunk.anchors.GetSampleCount(a);

						if(sampleCount == 0)
							continue;

						inside = 0;
						chunkWeight = 0f;
						chunkDirection = float3.zero;

						for(int i=0; i < sampleCount; i++){
							index = chunk.anchors.GetSample(a, i);
							x = index / (Chunk.chunkWidth*Chunk.chunkDepth);
							y = (index / Chunk.chunkWidth) % Chunk.chunkDepth;
							z = index % Chunk.chunkWidth;
							block = new int3(cx*Chunk.chunkWidth + x, layer*Chunk.chunkDepth + y, cz*Chunk.chunkWidth + z);
							delta = block - center;

							if(math.abs(delta.y) > registration.verticalRange)
								continue;

							spawnDelta = block - spawnCenter;
							inCount = delta.x*delta.x + delta.z*delta.z <= radiusSqr;
							inSpawn = spawnDelta.x*spawnDelta.x + spawnDelta.z*spawnDelta.z <= radiusSqr;

							if(inCount){
								inside++;
								distance = math.length(new float3(delta));
								weight = math.max(0f, 1f - distance / registration.radius);
								weight *= weight;
								chunkWeight += weight;

								if(distance > 0f)
									chunkDirection += new float3(delta) * (weight / distance);
							}

							if(!inSpawn)
								continue;

							// The voxel may have changed since the chunk was scanned
							code = chunk.data.GetCell(index);

							if(code < AnchorLoader.blockAnchorMask.Length && (AnchorLoader.blockAnchorMask[code] & bit) != 0)
								list.Add(new AnchorSample(block, code, chunk.biome));
						}

						// Voxels each sample stands for
						scale = (float)chunk.anchors.GetTotal(a) / sampleCount;
						estimate += inside * scale;
						closeSum += chunkWeight * scale;
						directionSum += chunkDirection * scale;
					}
				}
			}

			previousLevel = this.levels[a];
			this.estimates[a] = estimate;
			this.closeness[a] = closeSum;
			this.directions[a] = new Vector3(directionSum.x, directionSum.y, directionSum.z);
			this.levels[a] = registration.GetLevel(estimate, previousLevel);

			if(showDebug && previousLevel != this.levels[a])
				Debug.Log($"[Anchor {registration.name}] level {previousLevel} -> {this.levels[a]} (estimate {estimate:0})");
		}

		this.lastCenter = center;
		this.lastSpawnCenter = spawnCenter;
		this.hasEstimated = true;
		this.changedNearby = false;
	}

	// If a chunk can be inside the range of an Anchor around the last estimated center
	private bool IsNear(ChunkPos pos){
		int centerX, centerZ, minLayer, maxLayer;

		if(!this.hasEstimated)
			return true;

		centerX = FloorDiv(this.lastCenter.x, Chunk.chunkWidth);
		centerZ = FloorDiv(this.lastCenter.z, Chunk.chunkWidth);
		minLayer = FloorDiv(this.lastCenter.y - this.maxVerticalRange, Chunk.chunkDepth);
		maxLayer = FloorDiv(this.lastCenter.y + this.maxVerticalRange, Chunk.chunkDepth);

		return math.abs(pos.x - centerX) <= this.chunkReach && math.abs(pos.z - centerZ) <= this.chunkReach && pos.y >= minLayer && pos.y <= maxLayer;
	}

	private Transform GetReference(){
		return this.cl.cam != null ? this.cl.cam : this.cl.player;
	}

	private int3 GetCameraBlock(){
		CastCoord coord = WorldOrigin.ToCastCoord(GetReference().position);

		return new int3(coord.GetWorldX(), coord.GetWorldY(), coord.GetWorldZ());
	}

	// Smoothed horizontal velocity of the camera. Uses absolute positions, and a jump faster than TELEPORT_SPEED resets it
	private void UpdateVelocity(){
		Transform reference = GetReference();
		float deltaTime = Time.deltaTime;
		Vector3 position;
		Vector2 instant;

		if(reference == null || deltaTime <= 0f)
			return;

		position = reference.position + new Vector3(WorldOrigin.GetOffsetX(), 0f, WorldOrigin.GetOffsetZ());

		if(!this.hasPosition){
			this.lastAbsolutePosition = position;
			this.hasPosition = true;
			return;
		}

		instant = new Vector2(position.x - this.lastAbsolutePosition.x, position.z - this.lastAbsolutePosition.z) / deltaTime;
		this.lastAbsolutePosition = position;

		if(instant.sqrMagnitude > TELEPORT_SPEED*TELEPORT_SPEED){
			this.cameraVelocity = Vector2.zero;
			return;
		}

		this.cameraVelocity = Vector2.Lerp(this.cameraVelocity, instant, 1f - Mathf.Exp(-deltaTime / VELOCITY_SMOOTHING));
	}

	// Center of the spawn circle: LEAD_SECONDS of travel ahead of the camera, at most MAX_LEAD_DISTANCE blocks
	private int3 GetSpawnCenter(int3 center){
		Vector2 lead;

		if(this.cameraVelocity.sqrMagnitude < MIN_LEAD_SPEED*MIN_LEAD_SPEED)
			return center;

		lead = Vector2.ClampMagnitude(this.cameraVelocity * LEAD_SECONDS, MAX_LEAD_DISTANCE);

		return center + new int3(Mathf.RoundToInt(lead.x), 0, Mathf.RoundToInt(lead.y));
	}

	private void DrawDebug(){
		if(!showDebug)
			return;

		for(int a=0; a < this.anchorCount; a++){
			foreach(AnchorSample sample in this.nearby[a])
				Debug.DrawRay(sample.GetUnityCenter(), Vector3.down * 0.6f, Color.yellow, ESTIMATE_INTERVAL);
		}
	}

	private static int FloorDiv(int a, int b){
		int q = a / b;

		if((a % b != 0) && ((a < 0) != (b < 0)))
			q--;

		return q;
	}
}
