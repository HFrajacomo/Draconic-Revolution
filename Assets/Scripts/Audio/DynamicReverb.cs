using UnityEngine;
using Unity.Mathematics;

/*
Dynamic Reverb: measures the space around the listener and drives the AudioReverbZone that follows it.
See Game Details/Dynamic_Reverb.md for the full explanation.

	- Probe: rays spread evenly over the whole sphere (Fibonacci sphere) walk the voxel grid (voxel DDA) until they enter a block that stops sound
	  (solid blocks and objects, and liquid surfaces while the listener is out of the liquid). A ray that travels maxDistance, leaves the world
	  or enters a chunk that isn't loaded escapes: it is an opening to open air. A few rays are re-cast each frame (round-robin)
	- Metrics: volume and surface of the space seen from the listener, its openings, the axis-aligned wall planes around it and how irregular it is
	- Mapping: Eyring decay time, diffuse-field (room constant) late level, image-source early reflections and mean free path delays,
	  written into the I3DL2 parameters of the AudioReverbZone

Surfaces have no materials: every block that stops a ray shares the average absorption of the settings. Openings absorb everything
*/
public class DynamicReverb {
	// Physics
	private const float SPEED_OF_SOUND = 343f; // m/s
	private const float SABINE_CONSTANT = 0.161f; // s/m, of the Sabine and Eyring formulas
	private const float MAX_MEAN_ABSORPTION = 0.999f; // Keeps ln(1 - a) and the room constant finite in fully open spaces
	private const float MIN_HIT_DISTANCE = 0.05f; // m, closest a surface is considered to be
	private const float SILENCE_DB = -100f;

	// Unity's ranges of the AudioReverbZone parameters
	private const int MIN_LEVEL = -10000;
	private const int MAX_REFLECTIONS = 1000;
	private const int MAX_REVERB = 2000;
	private const float MIN_DECAY = 0.1f;
	private const float MAX_DECAY = 20f;
	private const float MIN_DECAY_HF_RATIO = 0.1f;
	private const float MAX_DECAY_HF_RATIO = 2f;
	private const float MAX_REFLECTIONS_DELAY = 0.3f;
	private const float MAX_REVERB_DELAY = 0.1f;

	// Smallest change written into the AudioReverbZone (changes below it are not sent to the audio engine)
	private const int LEVEL_EPSILON = 10; // mB
	private const float DECAY_EPSILON = 0.01f; // s
	private const float DELAY_EPSILON = 0.0005f; // s
	private const float RATIO_EPSILON = 0.01f;
	private const float PERCENT_EPSILON = 0.5f;

	// The zone moves with the listener, so the listener is always inside its full-effect radius
	private const float ZONE_MIN_DISTANCE = 1f;
	private const float ZONE_MAX_DISTANCE = 2f;

	// Wall plane bins: axis*2 + (0 if the surface faces the positive side of the axis, 1 if the negative)
	private const int PLANE_BINS = 6;
	private const int FLOOR_BIN = 2; // Surfaces facing up (y+)
	private const byte OPEN_RAY = 255;

	// References
	private AudioReverbZone zone;
	private ChunkLoader cl;
	private Transform listener;
	private DynamicReverbSettings settings;

	// Which voxels stop sound
	private bool[] blockSolid;
	private bool[] blockLiquid;
	private bool[] objectSolid;

	// Probe
	private float3[] directions;
	private float[] rayDistance; // Blocks, from the listener to the surface entered
	private float[] rayCosine; // |cos| between the ray and the normal of the surface entered
	private byte[] rayPlane; // Plane bin of the surface entered, or OPEN_RAY
	private ushort[] rayCode; // Voxel entered. Only meaningful if the ray isn't open
	private int nextRay = 0;
	private bool probed = false;
	private bool listenerInLiquid = false;

	// Chunk cache of the DDA
	private int cachedChunkX;
	private int cachedChunkZ;
	private int cachedChunkY;
	private bool hasCachedChunk = false;
	private VoxelData cachedData;

	// Metrics scratch
	private float[] planeDistance = new float[PLANE_BINS];
	private float[] planeSolidAngle = new float[PLANE_BINS];

	// Last values written into the zone
	private int writtenRoom, writtenRoomHF, writtenRoomLF, writtenReflections, writtenReverb;
	private float writtenDecay, writtenDecayHFRatio, writtenReflectionsDelay, writtenReverbDelay, writtenDiffusion, writtenDensity;
	private bool hasWritten = false;


	public DynamicReverb(AudioReverbZone zone, ChunkLoader cl, Transform listener){
		this.zone = zone;
		this.cl = cl;
		this.listener = listener;
		this.settings = AudioLoader.GetReverbSettings();

		if(this.settings == null)
			this.settings = new DynamicReverbSettings();

		this.settings.Validate();

		InitDirections();
		InitVoxelTables();

		if(this.zone != null)
			InitZone();
	}

	/*
	Re-casts the next batch of rays and writes the reverb of the space measured by all rays.
	Keeps the last reverb while the listener is inside a block that stops sound (a third person camera clipping into a wall)
	*/
	public void Update(){
		if(this.zone == null || this.cl == null || !this.cl.WORLD_GENERATED)
			return;

		float3 origin = (float3)this.listener.position + 0.5f;
		int3 originVoxel = (int3)math.floor(origin);
		ushort originCode;
		int raysToCast;

		this.hasCachedChunk = false;

		if(!GetVoxel(originVoxel, out originCode))
			return;

		this.listenerInLiquid = IsLiquid(originCode);

		if(IsSolid(originCode))
			return;

		// The first measurement fills the whole sphere
		raysToCast = this.probed ? this.settings.raysPerFrame : this.settings.rayCount;

		for(int i=0; i < raysToCast; i++){
			CastRay(this.nextRay, origin, originVoxel);
			this.nextRay = (this.nextRay + 1) % this.settings.rayCount;
		}

		this.probed = true;
		Apply();
	}

	// Whether the space around the listener was measured already
	public bool HasProbed(){return this.probed;}

	// Share (0 to 1) of the rays pointing up that escape into open air: 1 in an open field, 0 in a closed room or cave
	public float GetSkyOpenness(){
		int up = 0;
		int open = 0;

		for(int i=0; i < this.settings.rayCount; i++){
			if(this.directions[i].y <= 0f)
				continue;

			up++;

			if(this.rayPlane[i] == OPEN_RAY)
				open++;
		}

		return up > 0 ? (float)open / up : 0f;
	}

	/*
	Share (0 to 1) of the solid blocks hit by the rays that are marked in a table indexed by block code.
	Objects and liquids don't count, neither for nor against. Returns 0 if no solid block was hit
	*/
	public float GetBlockShare(bool[] marked){
		int solids = 0;
		int hits = 0;
		ushort code;

		for(int i=0; i < this.settings.rayCount; i++){
			code = this.rayCode[i];

			if(this.rayPlane[i] == OPEN_RAY || code >= this.blockSolid.Length || !this.blockSolid[code])
				continue;

			solids++;

			if(code < marked.Length && marked[code])
				hits++;
		}

		return solids > 0 ? (float)hits / solids : 0f;
	}

	private void InitDirections(){
		int count = this.settings.rayCount;
		float goldenAngle = math.PI * (3f - math.sqrt(5f));
		float y, radius, phi;

		this.directions = new float3[count];
		this.rayDistance = new float[count];
		this.rayCosine = new float[count];
		this.rayPlane = new byte[count];
		this.rayCode = new ushort[count];

		// Fibonacci sphere: every ray covers the same solid angle
		for(int i=0; i < count; i++){
			y = 1f - (2f * (i + 0.5f)) / count;
			radius = math.sqrt(math.max(0f, 1f - y*y));
			phi = goldenAngle * i;

			this.directions[i] = math.normalize(new float3(math.cos(phi) * radius, y, math.sin(phi) * radius));
			this.rayPlane[i] = OPEN_RAY;
		}
	}

	// Copies the voxel flags into managed arrays, which the DDA reads for every voxel it visits
	private void InitVoxelTables(){
		this.blockSolid = BlockEncyclopediaECS.blockSolid.ToArray();
		this.blockLiquid = BlockEncyclopediaECS.blockLiquid.ToArray();
		this.objectSolid = BlockEncyclopediaECS.objectSolid.ToArray();
	}

	private void InitZone(){
		this.zone.reverbPreset = AudioReverbPreset.User;
		this.zone.maxDistance = ZONE_MAX_DISTANCE;
		this.zone.minDistance = ZONE_MIN_DISTANCE;
	}

	/*
	Voxel DDA (Amanatides & Woo), like PlayerRaycast.CastVoxels: voxel v spans [v - 0.5, v + 0.5], so the walk runs on position + 0.5.
	Stores the distance to the surface the ray enters, its plane bin and the cosine of the incidence, or marks the ray as open
	*/
	private void CastRay(int index, float3 origin, int3 originVoxel){
		float3 dir = this.directions[index];
		int3 voxel = originVoxel;
		int3 step = new int3(dir.x > 0f ? 1 : (dir.x < 0f ? -1 : 0), dir.y > 0f ? 1 : (dir.y < 0f ? -1 : 0), dir.z > 0f ? 1 : (dir.z < 0f ? -1 : 0));
		float3 tDelta = new float3(GetDelta(dir.x), GetDelta(dir.y), GetDelta(dir.z));
		float3 tMax = new float3(GetFirstBoundary(origin.x, voxel.x, dir.x), GetFirstBoundary(origin.y, voxel.y, dir.y), GetFirstBoundary(origin.z, voxel.z, dir.z));
		float maxDistance = this.settings.maxDistance;
		float t;
		int axis;
		ushort code;

		while(true){
			// Steps into the next voxel through the closest boundary
			if(tMax.x < tMax.y && tMax.x < tMax.z){
				axis = 0;
				t = tMax.x;
				voxel.x += step.x;
				tMax.x += tDelta.x;
			}
			else if(tMax.y < tMax.z){
				axis = 1;
				t = tMax.y;
				voxel.y += step.y;
				tMax.y += tDelta.y;
			}
			else{
				axis = 2;
				t = tMax.z;
				voxel.z += step.z;
				tMax.z += tDelta.z;
			}

			// Escapes into open air, out of the world or into a chunk that isn't loaded
			if(t > maxDistance || !GetVoxel(voxel, out code)){
				this.rayPlane[index] = OPEN_RAY;
				return;
			}

			if(StopsSound(code)){
				this.rayDistance[index] = t;
				this.rayCode[index] = code;
				this.rayCosine[index] = math.abs(dir[axis]);
				// The surface entered faces against the step
				this.rayPlane[index] = (byte)(axis*2 + (step[axis] < 0 ? 0 : 1));
				return;
			}
		}
	}

	// Distance along the ray between two boundaries of an axis
	private float GetDelta(float dir){
		return dir == 0f ? float.PositiveInfinity : math.abs(1f / dir);
	}

	// Distance along the ray to the first boundary of an axis
	private float GetFirstBoundary(float origin, int voxel, float dir){
		if(dir > 0f)
			return (voxel + 1 - origin) / dir;
		if(dir < 0f)
			return (voxel - origin) / dir;
		return float.PositiveInfinity;
	}

	/*
	Reads a voxel from its Unity space cell. Returns false when it is out of the world or in a chunk that isn't loaded.
	The last chunk read is cached, so the chunk dictionary is only searched when a ray enters another chunk
	*/
	private bool GetVoxel(int3 voxel, out ushort code){
		int width = Chunk.chunkWidth;
		int depth = Chunk.chunkDepth;
		int x = voxel.x + WorldOrigin.GetOffsetX();
		int z = voxel.z + WorldOrigin.GetOffsetZ();
		int chunkX, chunkZ, chunkY;
		ChunkPos pos;

		code = 0;

		if(voxel.y < 0 || voxel.y >= depth * (Chunk.chunkMaxY + 1))
			return false;

		chunkX = FloorDiv(x, width);
		chunkZ = FloorDiv(z, width);
		chunkY = voxel.y / depth;

		if(!this.hasCachedChunk || chunkX != this.cachedChunkX || chunkZ != this.cachedChunkZ || chunkY != this.cachedChunkY){
			pos = new ChunkPos(chunkX, chunkZ, chunkY);

			this.cachedChunkX = chunkX;
			this.cachedChunkZ = chunkZ;
			this.cachedChunkY = chunkY;
			this.hasCachedChunk = true;
			this.cachedData = this.cl.Contains(pos) ? this.cl.Get(pos).data : null;
		}

		if(this.cachedData == null)
			return false;

		code = this.cachedData.GetCell(x - chunkX*width, voxel.y - chunkY*depth, z - chunkZ*width);
		return true;
	}

	private int FloorDiv(int a, int b){
		return a >= 0 ? a / b : ((a + 1) / b) - 1;
	}

	// Solid blocks and objects stop sound. Liquid surfaces reflect it too, unless the listener is in the liquid
	private bool StopsSound(ushort code){
		if(IsSolid(code))
			return true;
		return !this.listenerInLiquid && IsLiquid(code);
	}

	private bool IsSolid(ushort code){
		int index;

		if(code <= ushort.MaxValue/2)
			return code < this.blockSolid.Length && this.blockSolid[code];

		index = ushort.MaxValue - code;
		return index < this.objectSolid.Length && this.objectSolid[index];
	}

	private bool IsLiquid(ushort code){
		return code <= ushort.MaxValue/2 && code < this.blockLiquid.Length && this.blockLiquid[code];
	}

	/*
	Turns the rays into the parameters of the AudioReverbZone (see Game Details/Dynamic_Reverb.md for the formulas)
	*/
	private void Apply(){
		DynamicReverbSettings s = this.settings;
		int count = s.rayCount;
		float solidAngle = 4f * math.PI / count;
		float metersPerBlock = s.metersPerBlock;
		float openDistance = s.maxDistance * metersPerBlock;
		float tolerance = s.planeTolerance * metersPerBlock;
		float r2 = s.referenceDistance * s.referenceDistance;
		float volume = 0f, surface = 0f, openSurface = 0f, wallSurface;
		float irregularity = 0f;
		int hits = 0;
		float d, perpendicular, area, deviation;
		int plane;

		for(int i=0; i < PLANE_BINS; i++){
			this.planeDistance[i] = float.PositiveInfinity;
			this.planeSolidAngle[i] = 0f;
		}

		// Volume, surface and the closest plane of each bin
		for(int i=0; i < count; i++){
			if(this.rayPlane[i] == OPEN_RAY){
				area = solidAngle * openDistance * openDistance;
				volume += area * openDistance / 3f;
				surface += area;
				openSurface += area;
				continue;
			}

			d = math.max(this.rayDistance[i] * metersPerBlock, MIN_HIT_DISTANCE);
			volume += solidAngle * d * d * d / 3f;
			// A ray hitting at a grazing angle covers more surface than its solid angle at that distance
			surface += solidAngle * d * d / math.max(this.rayCosine[i], s.minGrazingCosine);

			plane = this.rayPlane[i];
			perpendicular = math.max(d * this.rayCosine[i], MIN_HIT_DISTANCE);

			if(perpendicular < this.planeDistance[plane])
				this.planeDistance[plane] = perpendicular;
		}

		// Plane coverage and irregularity: how far each hit is from the closest plane of its bin
		for(int i=0; i < count; i++){
			if(this.rayPlane[i] == OPEN_RAY)
				continue;

			plane = this.rayPlane[i];
			d = math.max(this.rayDistance[i] * metersPerBlock, MIN_HIT_DISTANCE);
			deviation = math.max(d * this.rayCosine[i], MIN_HIT_DISTANCE) - this.planeDistance[plane];

			if(deviation <= tolerance)
				this.planeSolidAngle[plane] += solidAngle;

			irregularity += math.min(1f, deviation / this.planeDistance[plane]);
			hits++;
		}

		irregularity = hits > 0 ? irregularity / hits : 0f;
		wallSurface = surface - openSurface;

		// Mean absorption: walls absorb with the surface absorption, openings absorb everything
		float alphaLow = MeanAbsorption(wallSurface, openSurface, surface, s.surfaceAbsorptionLow);
		float alphaMid = MeanAbsorption(wallSurface, openSurface, surface, s.surfaceAbsorptionMid);
		float alphaHigh = MeanAbsorption(wallSurface, openSurface, surface, s.surfaceAbsorptionHigh);

		// Eyring decay time
		float decayMid = Eyring(volume, surface, alphaMid, s.airAbsorptionMid);
		float decayHigh = Eyring(volume, surface, alphaHigh, s.airAbsorptionHigh);

		// Room constants
		float roomConstantLow = RoomConstant(surface, alphaLow);
		float roomConstantMid = RoomConstant(surface, alphaMid);
		float roomConstantHigh = RoomConstant(surface, alphaHigh);

		// Late level: diffuse (reverberant) field against the direct sound at the reference distance
		float lateDb = 10f * math.log10(16f * math.PI * r2 / roomConstantMid) + s.lateOffsetDb;

		// Early level and delay: image sources of the wall planes for a source at the reference distance
		float earlyEnergy = 0f, delaySum = 0f;
		float weight, energy, imageDistance;

		for(int i=0; i < PLANE_BINS; i++){
			if(this.planeSolidAngle[i] <= 0f)
				continue;

			weight = math.min(1f, this.planeSolidAngle[i] / s.fullReflectionSolidAngle);

			if(i == FLOOR_BIN)
				weight *= s.groundReflectionScale;

			imageDistance = math.sqrt(r2 + 4f * this.planeDistance[i] * this.planeDistance[i]);
			energy = weight * (1f - s.surfaceAbsorptionMid) * r2 / (imageDistance * imageDistance);
			earlyEnergy += energy;
			delaySum += energy * (imageDistance - s.referenceDistance) / SPEED_OF_SOUND;
		}

		float earlyDb = earlyEnergy > 0f ? 10f * math.log10(earlyEnergy) + s.earlyOffsetDb : SILENCE_DB;
		float reflectionsDelay = earlyEnergy > 0f ? delaySum / earlyEnergy : 0f;

		// Late reverb starts after about one mean free path
		float meanFreePath = surface > 0f ? 4f * volume / surface : openDistance;

		// Room is the master level, Reflections and Reverb are relative to it
		int room = ClampLevel(100f * math.max(earlyDb, lateDb), 0);
		int reflections = ClampLevel(100f * earlyDb - room, MAX_REFLECTIONS);
		int reverb = ClampLevel(100f * lateDb - room, MAX_REVERB);
		int roomHF = ClampLevel(1000f * math.log10(roomConstantMid / roomConstantHigh), 0);
		int roomLF = ClampLevel(1000f * math.log10(roomConstantMid / roomConstantLow), 0);

		float decayTime = math.clamp(decayMid, MIN_DECAY, MAX_DECAY);
		float decayHFRatio = math.clamp(decayHigh / decayMid, MIN_DECAY_HF_RATIO, MAX_DECAY_HF_RATIO);
		float reverbDelay = math.clamp(meanFreePath / SPEED_OF_SOUND, 0f, MAX_REVERB_DELAY);
		float diffusion = math.lerp(s.minDiffusion, 100f, math.saturate(irregularity * s.irregularityGain));
		float density = math.lerp(s.minDensity, 100f, math.saturate(volume / s.fullDensityVolume));

		reflectionsDelay = math.clamp(reflectionsDelay, 0f, MAX_REFLECTIONS_DELAY);

		Write(room, roomHF, roomLF, decayTime, decayHFRatio, reflections, reflectionsDelay, reverb, reverbDelay, diffusion, density);
	}

	private float MeanAbsorption(float wallSurface, float openSurface, float surface, float surfaceAbsorption){
		if(surface <= 0f)
			return MAX_MEAN_ABSORPTION;

		return math.clamp((wallSurface * surfaceAbsorption + openSurface) / surface, 0.0001f, MAX_MEAN_ABSORPTION);
	}

	// RT60 = 0.161 V / (-S ln(1 - a) + 4 m V)
	private float Eyring(float volume, float surface, float alpha, float airAbsorption){
		float absorption = -surface * math.log(1f - alpha) + 4f * airAbsorption * volume;

		if(absorption <= 0f)
			return MAX_DECAY;

		return SABINE_CONSTANT * volume / absorption;
	}

	// R = S a / (1 - a)
	private float RoomConstant(float surface, float alpha){
		return math.max(surface * alpha / (1f - alpha), 0.0001f);
	}

	private int ClampLevel(float millibels, int max){
		if(float.IsNaN(millibels))
			return MIN_LEVEL;

		return (int)math.clamp(math.round(millibels), MIN_LEVEL, max);
	}

	// Sends each parameter to the audio engine only when it changed enough to matter
	private void Write(int room, int roomHF, int roomLF, float decayTime, float decayHFRatio, int reflections, float reflectionsDelay, int reverb, float reverbDelay, float diffusion, float density){
		bool force = !this.hasWritten;

		if(force || math.abs(room - this.writtenRoom) >= LEVEL_EPSILON){
			this.zone.room = room;
			this.writtenRoom = room;
		}
		if(force || math.abs(roomHF - this.writtenRoomHF) >= LEVEL_EPSILON){
			this.zone.roomHF = roomHF;
			this.writtenRoomHF = roomHF;
		}
		if(force || math.abs(roomLF - this.writtenRoomLF) >= LEVEL_EPSILON){
			this.zone.roomLF = roomLF;
			this.writtenRoomLF = roomLF;
		}
		if(force || math.abs(decayTime - this.writtenDecay) >= DECAY_EPSILON){
			this.zone.decayTime = decayTime;
			this.writtenDecay = decayTime;
		}
		if(force || math.abs(decayHFRatio - this.writtenDecayHFRatio) >= RATIO_EPSILON){
			this.zone.decayHFRatio = decayHFRatio;
			this.writtenDecayHFRatio = decayHFRatio;
		}
		if(force || math.abs(reflections - this.writtenReflections) >= LEVEL_EPSILON){
			this.zone.reflections = reflections;
			this.writtenReflections = reflections;
		}
		if(force || math.abs(reflectionsDelay - this.writtenReflectionsDelay) >= DELAY_EPSILON){
			this.zone.reflectionsDelay = reflectionsDelay;
			this.writtenReflectionsDelay = reflectionsDelay;
		}
		if(force || math.abs(reverb - this.writtenReverb) >= LEVEL_EPSILON){
			this.zone.reverb = reverb;
			this.writtenReverb = reverb;
		}
		if(force || math.abs(reverbDelay - this.writtenReverbDelay) >= DELAY_EPSILON){
			this.zone.reverbDelay = reverbDelay;
			this.writtenReverbDelay = reverbDelay;
		}
		if(force || math.abs(diffusion - this.writtenDiffusion) >= PERCENT_EPSILON){
			this.zone.diffusion = diffusion;
			this.writtenDiffusion = diffusion;
		}
		if(force || math.abs(density - this.writtenDensity) >= PERCENT_EPSILON){
			this.zone.density = density;
			this.writtenDensity = density;
		}

		this.hasWritten = true;
	}
}
