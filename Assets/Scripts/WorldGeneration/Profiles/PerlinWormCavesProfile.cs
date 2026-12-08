using System;
using Unity.Mathematics;

/*
PerlinWormCaves: "Resources/World Generation/Generation/PERLIN_WORM_CAVES.json". Tunnels that follow a path steered by noise (see SimulatePerlinWormsJob).
How often each type spawns is set by the "perlinWormCaves" of the biome profiles (see BiomePerlinWormCaveProfile). Angles are in degrees in the JSON
*/
[Serializable]
public class PerlinWormCavesProfile{
	public PerlinWormCaveProfile[] perlinWormCaves;

	public string[] BuildNames(GenerationBuilder builder){
		if(this.perlinWormCaves == null)
			return new string[0];

		string[] names = new string[this.perlinWormCaves.Length];

		for(int i=0; i < this.perlinWormCaves.Length; i++){
			if(string.IsNullOrEmpty(this.perlinWormCaves[i].name))
				builder.Error($"perlinWormCaves[{i}].name: a name is required");
			else if(Array.IndexOf(names, this.perlinWormCaves[i].name) >= 0)
				builder.Error($"perlinWormCaves[{i}].name: '{this.perlinWormCaves[i].name}' is used by more than one type");

			names[i] = this.perlinWormCaves[i].name;
		}

		return names;
	}

	public PerlinWormCaveData[] BuildTypes(GenerationBuilder builder){
		if(this.perlinWormCaves == null)
			return new PerlinWormCaveData[0];

		PerlinWormCaveData[] data = new PerlinWormCaveData[this.perlinWormCaves.Length];

		for(int i=0; i < this.perlinWormCaves.Length; i++)
			data[i] = this.perlinWormCaves[i].ToData(builder, $"perlinWormCaves[{i}]");

		return data;
	}
}

// GROUND worms dive into the ground at this angle for this many blocks before they start to wander
[Serializable]
public class PerlinWormDiveProfile{
	public float angle;
	public float length;
}

// Rooms: big ellipsoids at the end of paths and where branches start
[Serializable]
public class PerlinWormRoomsProfile{
	public float endChance;
	public float junctionChance;
	public float[] radius;
	public float yScale = 1f;
	public float floor = 1f;
}

[Serializable]
public class PerlinWormCaveProfile{
	public static readonly int MAX_COUNT = 8;
	public static readonly int MAX_BRANCHES = 4;
	public static readonly int MAX_BRANCH_DEPTH = 2;
	public static readonly int MAX_REACH_CELLS = 4;		// The reach can be up to this many cells, which bounds the cells a chunk looks at

	public string name;
	public string layer;
	public bool canDescend;
	public string start;
	public int cellSize;
	public int[] count;
	public float[] startHeight;
	public float[] bounds;
	public float[] length;
	public float[] radius;
	public float radiusStep;
	public float yScale = 1f;
	public float floor = 1f;
	public PerlinWormDiveProfile dive;
	public float turn;
	public float turnStep;
	public float pitchTurn;
	public float pitchDamping;
	public float maxPitch;
	public float taper;
	public float roughness;
	public int[] branches;
	public int branchDepth;
	public float branchLengthScale = 0.5f;
	public float branchRadiusScale = 1f;
	public PerlinWormRoomsProfile rooms;
	public string[] keepAwayFrom;

	public PerlinWormCaveData ToData(GenerationBuilder builder, string field){
		PerlinWormCaveData data = new PerlinWormCaveData();

		if(builder.ParseEnum(this.layer, $"{field}.layer", out data.layer)){
			if(data.layer == ChunkDepthID.CORE)
				builder.Error($"{field}.layer: the Core has no caves");
			if(this.canDescend && data.layer != ChunkDepthID.SURFACE)
				builder.Error($"{field}.canDescend: only Surface types may go into the layer below");
		}
		data.canDescend = this.canDescend;

		if(builder.ParseEnum(this.start, $"{field}.start", out data.start) && data.start == PerlinWormStart.GROUND && data.layer != ChunkDepthID.SURFACE)
			builder.Error($"{field}.start: GROUND worms start on the Surface ground, so only Surface types may use it");

		if(this.cellSize <= 0 || this.cellSize % Chunk.chunkWidth != 0)
			builder.Error($"{field}.cellSize: must be a positive multiple of {Chunk.chunkWidth}");
		data.cellSize = this.cellSize;

		data.count = IntRange(this.count, 0, MAX_COUNT, $"{field}.count", builder);
		data.bounds = BuildBounds(field, data.start, builder);

		if(data.start == PerlinWormStart.VOLUME){
			data.startHeight = Range(this.startHeight, 0f, Chunk.chunkDepth-1, $"{field}.startHeight", builder);
		}
		else{
			if(this.dive == null || this.dive.angle < 0f || this.dive.angle >= 90f || this.dive.length < 0f)
				builder.Error($"{field}.dive: needs an 'angle' from 0 to 89 and a 'length' of at least 0");
			else{
				data.diveAngle = math.radians(this.dive.angle);
				data.diveLength = this.dive.length;
			}
		}

		data.length = Range(this.length, 1f, float.MaxValue, $"{field}.length", builder);
		data.radius = Range(this.radius, 0.5f, float.MaxValue, $"{field}.radius", builder);

		if(this.radiusStep <= 0f || this.turnStep <= 0f)
			builder.Error($"{field}: 'radiusStep' and 'turnStep' must be above 0");
		if(this.yScale <= 0f || this.yScale > 4f)
			builder.Error($"{field}.yScale: must be above 0 and at most 4");
		if(this.floor < 0f || this.floor > 1f)
			builder.Error($"{field}.floor: must be from 0 to 1");
		if(this.turn < 0f || this.pitchTurn < 0f)
			builder.Error($"{field}: 'turn' and 'pitchTurn' can't be negative");
		if(this.pitchDamping < 0f || this.pitchDamping > 1f)
			builder.Error($"{field}.pitchDamping: must be from 0 to 1");
		if(this.maxPitch < 0f || this.maxPitch >= 90f)
			builder.Error($"{field}.maxPitch: must be from 0 to 89");
		if(this.taper < 0f)
			builder.Error($"{field}.taper: can't be negative");
		if(this.roughness < 0f || this.roughness > 0.5f)
			builder.Error($"{field}.roughness: must be from 0 to 0.5");

		data.radiusStep = this.radiusStep;
		data.yScale = this.yScale;
		data.floor = this.floor;
		data.turn = math.radians(this.turn);
		data.turnStep = this.turnStep;
		data.pitchTurn = math.radians(this.pitchTurn);
		data.pitchDamping = this.pitchDamping;
		data.maxPitch = math.radians(this.maxPitch);
		data.taper = this.taper;
		data.roughness = this.roughness;

		data.branches = IntRange(this.branches, 0, MAX_BRANCHES, $"{field}.branches", builder);

		if(this.branchDepth < 0 || this.branchDepth > MAX_BRANCH_DEPTH)
			builder.Error($"{field}.branchDepth: must be from 0 to {MAX_BRANCH_DEPTH}");
		if(this.branchLengthScale <= 0f || this.branchLengthScale > 1f || this.branchRadiusScale <= 0f || this.branchRadiusScale > 1f)
			builder.Error($"{field}: 'branchLengthScale' and 'branchRadiusScale' must be above 0 and at most 1");

		data.branchDepth = this.branchDepth;
		data.branchLengthScale = this.branchLengthScale;
		data.branchRadiusScale = this.branchRadiusScale;

		BuildRooms(ref data, field, builder);

		data.keepAwayCount = this.keepAwayFrom == null ? 0 : this.keepAwayFrom.Length;
		data.keepAwayOffset = builder.AddBlocks(this.keepAwayFrom, $"{field}.keepAwayFrom");

		data.maxReach = Reach(in data);

		if(data.cellSize > 0 && data.maxReach > data.cellSize*MAX_REACH_CELLS)
			builder.Error($"{field}: worms can reach {data.maxReach} blocks from their start, more than {MAX_REACH_CELLS} cells ({data.cellSize*MAX_REACH_CELLS} blocks). Use bigger cells or shorter worms");

		return data;
	}

	/*
	Farthest a dug voxel can be from the start of its worm, horizontally. A path never ends farther than its length, and each level of branches
	is at most branchLengthScale times as long as the level above it
	*/
	public static int Reach(in PerlinWormCaveData data){
		float length = 0f;
		float scale = 1f;
		float radius = data.roomEndChance > 0f || data.roomJunctionChance > 0f ? math.max(data.radius.y, data.roomRadius.y) : data.radius.y;

		for(int depth=0; depth <= data.branchDepth; depth++){
			length += data.length.y * scale;
			scale *= data.branchLengthScale;
		}

		return (int)math.ceil(length + radius*(1f + data.roughness)) + 1;
	}

	private float2 BuildBounds(string field, PerlinWormStart startMode, GenerationBuilder builder){
		if(this.bounds == null || this.bounds.Length != 2 || this.bounds[0] >= this.bounds[1]){
			builder.Error($"{field}.bounds: must be [min, max], with min below max");
			return float2.zero;
		}

		// GROUND bounds are relative to the start, and the hard bounds of the layers keep the worms inside them anyway
		if(startMode == PerlinWormStart.VOLUME){
			float lowest = this.canDescend ? -Chunk.chunkDepth : 0f;

			if(this.bounds[0] < lowest || this.bounds[1] > Chunk.chunkDepth-1)
				builder.Error($"{field}.bounds: must be heights of the start layer (0 to {Chunk.chunkDepth-1}), or down to -{Chunk.chunkDepth} with canDescend");
		}

		return new float2(this.bounds[0], this.bounds[1]);
	}

	private void BuildRooms(ref PerlinWormCaveData data, string field, GenerationBuilder builder){
		PerlinWormRoomsProfile r = this.rooms;

		if(r == null || (r.endChance <= 0f && r.junctionChance <= 0f))
			return;

		if(r.endChance > 1f || r.junctionChance < 0f || r.junctionChance > 1f)
			builder.Error($"{field}.rooms: 'endChance' and 'junctionChance' must be from 0 to 1");
		if(r.yScale <= 0f || r.yScale > 4f)
			builder.Error($"{field}.rooms.yScale: must be above 0 and at most 4");
		if(r.floor < 0f || r.floor > 1f)
			builder.Error($"{field}.rooms.floor: must be from 0 to 1");

		data.roomEndChance = math.max(r.endChance, 0f);
		data.roomJunctionChance = r.junctionChance;
		data.roomRadius = Range(r.radius, 0.5f, float.MaxValue, $"{field}.rooms.radius", builder);
		data.roomYScale = r.yScale;
		data.roomFloor = r.floor;
	}

	private static float2 Range(float[] values, float min, float max, string field, GenerationBuilder builder){
		if(values == null || values.Length != 2 || values[0] > values[1] || values[0] < min || values[1] > max){
			builder.Error($"{field}: must be [min, max], with {min} <= min <= max" + (max < float.MaxValue ? $" <= {max}" : ""));
			return float2.zero;
		}

		return new float2(values[0], values[1]);
	}

	private static int2 IntRange(int[] values, int min, int max, string field, GenerationBuilder builder){
		if(values == null || values.Length != 2 || values[0] > values[1] || values[0] < min || values[1] > max){
			builder.Error($"{field}: must be [min, max], with {min} <= min <= max <= {max}");
			return int2.zero;
		}

		return new int2(values[0], values[1]);
	}
}
