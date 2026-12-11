using UnityEngine;

/*
Client only. Runs every particle emitter (see ParticleEmitter) from the levels and nearby voxels of their Anchors (see AnchorHandler),
and gives them what they share: wind, rain, the camera and the ground below an Anchor voxel.
Ticked by the ChunkLoader after the AnchorHandler
*/
public class ParticleEmissionHandler{
	private static readonly ushort ERROR_CODE = (ushort)(ushort.MaxValue/2);
	private static readonly float DEFAULT_HALF_FOV = 60f * Mathf.Deg2Rad;  // Horizontal half-FOV when the camera can't be found
	private static readonly float MAX_LEAD = 4f;           // Seconds ahead a spawn point is judged at, at most
	private static readonly float NEAR_DISTANCE = 4f;      // Spawn points closer than this to the predicted camera fall out of view
	private static readonly float FAR_DISTANCE = 14f;      // Spawn points further than this become too small to notice
	private static readonly float FADE_DISTANCE = 32f;     // Distance at which a spawn point stops being worth anything
	private static readonly float ANGLE_WEIGHT = 0.7f;
	private static readonly float DISTANCE_WEIGHT = 0.3f;

	private ChunkLoader cl;
	private AnchorHandler anchors;
	private GameObject root;
	private ParticleEmitter[] emitters;
	private bool isDisposed = false;

	// Read once per frame
	private Vector2 wind;
	private float windStrength;
	private float rain;
	private Vector3 cameraPosition;
	private Vector2 cameraForward;   // Horizontal and normalized. Zero while looking straight up or down
	private Vector2 cameraVelocity;  // Horizontal, in blocks per second
	private float halfFov;           // Horizontal, in radians
	private Camera viewCamera;
	private bool searchedCamera = false;

	// Last chunk read by GetBlockCode
	private ChunkPos cachedPos;
	private Chunk cachedChunk;


	public ParticleEmissionHandler(ChunkLoader cl, AnchorHandler anchors){
		this.cl = cl;
		this.anchors = anchors;
		this.emitters = new ParticleEmitter[ParticleEmissionLoader.Count()];

		if(this.emitters.Length == 0)
			return;

		this.root = new GameObject("----- ParticleEmitters -----");

		for(int i=0; i < this.emitters.Length; i++)
			this.emitters[i] = new ParticleEmitter(ParticleEmissionLoader.Get(i), this.root.transform);
	}

	public void Update(){
		ParticleEmitterDefinition definition;
		Transform reference;
		float deltaTime = Time.deltaTime;
		byte biome;

		if(this.emitters.Length == 0 || this.isDisposed)
			return;

		reference = this.cl.cam != null ? this.cl.cam : this.cl.player;
		this.cameraPosition = reference.position;
		this.cameraForward = new Vector2(reference.forward.x, reference.forward.z);
		this.cameraForward = this.cameraForward.sqrMagnitude > 0.0001f ? this.cameraForward.normalized : Vector2.zero;
		this.cameraVelocity = this.anchors.GetCameraVelocity();
		this.halfFov = GetHalfFov();
		this.wind = this.cl.ambientHandler != null ? this.cl.ambientHandler.GetNormalizedWind() : Vector2.zero;
		this.windStrength = this.wind.magnitude;
		this.rain = this.cl.ambientHandler != null ? this.cl.ambientHandler.GetSurfaceRainStrength() : 0f;
		this.cachedChunk = null;
		biome = this.cl.playerPositionHandler.GetCurrentBiomeCode();

		for(int i=0; i < this.emitters.Length; i++){
			definition = this.emitters[i].GetDefinition();
			this.emitters[i].Update(this.anchors.GetLevel(definition.anchor), definition.TriggersIn(biome), this.anchors.GetNearby(definition.anchor), this, deltaTime);
		}
	}

	public void Dispose(){
		if(this.isDisposed)
			return;

		for(int i=0; i < this.emitters.Length; i++)
			this.emitters[i].Dispose();

		if(this.root != null)
			Object.Destroy(this.root);

		this.root = null;
		this.cachedChunk = null;
		this.isDisposed = true;
	}

	// Global wind: its direction, with a length from 0 to 1
	public Vector2 GetWind(){return this.wind;}
	public float GetWindStrength(){return this.windStrength;}
	public float GetRain(){return this.rain;}
	public Vector3 GetCameraPosition(){return this.cameraPosition;}
	public Vector2 GetCameraForward(){return this.cameraForward;}

	/*
	Preference of a voxel as the spawn point of a particle falling at fallSpeed: how well the player will see it.
	It's judged at the moment the particle reaches about eye level (at most MAX_LEAD or lifetimeCap seconds ahead), against where the camera
	will be by then. Being inside the horizontal view counts the most, then being at a comfortable distance from the camera
	*/
	public float Score(AnchorSample sample, float fallSpeed, float lifetimeCap){
		Vector3 center = sample.GetUnityCenter();
		float lead = Mathf.Clamp((center.y - this.cameraPosition.y) / fallSpeed, 0f, Mathf.Min(lifetimeCap, MAX_LEAD));
		Vector2 direction = new Vector2(center.x - this.cameraPosition.x - this.cameraVelocity.x * lead, center.z - this.cameraPosition.z - this.cameraVelocity.y * lead);
		float distance = direction.magnitude;
		float angle, angleScore, distanceScore;

		// Looking straight up or down, or right on top of it: any direction is as good
		if(this.cameraForward == Vector2.zero || distance < 0.001f){
			angleScore = 0f;
		}
		else{
			angle = Mathf.Acos(Mathf.Clamp(Vector2.Dot(this.cameraForward, direction / distance), -1f, 1f));
			angleScore = angle <= this.halfFov ? 1f - angle / this.halfFov : -(angle - this.halfFov) / (Mathf.PI - this.halfFov);
		}

		if(distance < NEAR_DISTANCE)
			distanceScore = distance / NEAR_DISTANCE;
		else if(distance <= FAR_DISTANCE)
			distanceScore = 1f;
		else
			distanceScore = 1f - Mathf.Clamp01((distance - FAR_DISTANCE) / (FADE_DISTANCE - FAR_DISTANCE));

		return ANGLE_WEIGHT * angleScore + DISTANCE_WEIGHT * distanceScore;
	}

	/*
	Voxel light at a Unity position, mapped like EntityVoxelLight maps it for entities: x = natural / 15, y = (extra - 1) / 15.
	It goes into the particle's custom data, which the ParticleLit Shader Graph reads (TEXCOORD0.zw) to shade it like the terrain.
	While its chunk's light isn't ready it's the open sky, so the particle still follows the time of day
	*/
	public Vector4 GetVoxelLight(Vector3 unityPosition){
		CastCoord coord = WorldOrigin.ToCastCoord(unityPosition);
		int natural = this.cl.GetLight(coord, true);
		int extra;

		if(natural < 0)
			return new Vector4(1f, 0f, 0f, 0f);

		extra = this.cl.GetLight(coord, false);

		return new Vector4(natural / 15f, Mathf.Max(0, extra - 1) / 15f, 0f, 0f);
	}

	/*
	Block height of the lowest voxel of the column of Anchor voxels that contains the sample (bit is the bit of the Anchor),
	so falling particles start under a canopy instead of inside it
	*/
	public int GetColumnBottom(AnchorSample sample, uint anchorBit, int maxScan){
		int y = sample.block.y;
		ushort code;

		for(int i=0; i < maxScan; i++){
			code = GetBlockCode(sample.block.x, y - 1, sample.block.z);

			if(code >= AnchorLoader.blockAnchorMask.Length || (AnchorLoader.blockAnchorMask[code] & anchorBit) == 0)
				break;

			y--;
		}

		return y;
	}

	/*
	Distance a particle spawned at height spawnY falls until the top of the first solid or liquid block below the voxel.
	Returns -1 if there's none within maxScan blocks. Unloaded chunks count as ground
	*/
	public float GetDropHeight(AnchorSample sample, float spawnY, int maxScan){
		int y;

		for(int i=1; i <= maxScan; i++){
			y = sample.block.y - i;

			if(IsGround(GetBlockCode(sample.block.x, y, sample.block.z)))
				return Mathf.Max(0f, spawnY - (y + 0.5f));
		}

		return -1f;
	}

	private float GetHalfFov(){
		if(!this.searchedCamera && this.cl.cam != null){
			this.viewCamera = this.cl.cam.GetComponent<Camera>();
			this.searchedCamera = true;
		}

		if(this.viewCamera == null)
			return DEFAULT_HALF_FOV;

		return Camera.VerticalToHorizontalFieldOfView(this.viewCamera.fieldOfView, this.viewCamera.aspect) * 0.5f * Mathf.Deg2Rad;
	}

	private bool IsGround(ushort code){
		int obj;

		if(code == ERROR_CODE)
			return true;

		if(code > ushort.MaxValue/2){
			obj = ushort.MaxValue - code;
			return obj < BlockEncyclopediaECS.objectSolid.Length && BlockEncyclopediaECS.objectSolid[obj];
		}

		if(code >= BlockEncyclopediaECS.blockSolid.Length)
			return true;

		return BlockEncyclopediaECS.blockSolid[code] || BlockEncyclopediaECS.blockLiquid[code];
	}

	// Block at absolute block coordinates, or ERROR_CODE if its chunk isn't loaded or it's outside of the world
	private ushort GetBlockCode(int x, int y, int z){
		int layer = FloorDiv(y, Chunk.chunkDepth);
		int chunkX = FloorDiv(x, Chunk.chunkWidth);
		int chunkZ = FloorDiv(z, Chunk.chunkWidth);
		ChunkPos pos;

		if(layer < 0 || layer > Chunk.chunkMaxY)
			return ERROR_CODE;

		pos = new ChunkPos(chunkX, chunkZ, layer);

		if(this.cachedChunk == null || this.cachedPos != pos){
			if(!this.cl.Contains(pos))
				return ERROR_CODE;

			this.cachedChunk = this.cl.Get(pos);
			this.cachedPos = pos;
		}

		return this.cachedChunk.data.GetCell(x - chunkX*Chunk.chunkWidth, y - layer*Chunk.chunkDepth, z - chunkZ*Chunk.chunkWidth);
	}

	private static int FloorDiv(int a, int b){
		int q = a / b;

		if((a % b != 0) && ((a < 0) != (b < 0)))
			q--;

		return q;
	}
}
