using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

/*
Draws the paths of PerlinWormCave worms (see the PerlinWormCaves section of World_Generation.md). Each worm walks from its start, and at every step:
	- Its yaw and pitch turn by 1D Perlin noise read along the path, so it winds smoothly. The pitch is pulled back towards horizontal (pitchDamping),
	  and steered back between the soft bounds when the worm leaves them
	- Its radius follows another noise, and narrows over the last "taper" blocks (and the first ones, unless it starts on the ground)
	- It leaves a segment, an ellipsoid that the CarvePerlinWormCavesJob digs. Steps are half a radius long, so the segments overlap smoothly
GROUND worms first dive at a fixed angle. Paths can branch (up to branchDepth levels) and end in rooms, and branch points can get rooms too.
Every random choice comes from the worm's seed, so a worm's path only depends on the world seed and its cell.
Paths are drawn one after the other into one list, since there are few of them and their lengths are only known once drawn
*/
[BurstCompile(FloatPrecision.Standard, FloatMode.Fast)]
public struct SimulatePerlinWormsJob : IJob{
	private static readonly float MIN_BRANCH_LENGTH = 12f;		// Shorter branches aren't drawn
	private static readonly float TAPER_MIN = 0.35f;			// Radius at the very end of a tapered path, as a share of its radius
	private static readonly float BOUND_MARGIN = 16f;			// Blocks past a soft bound at which the worm is steered at full strength
	private static readonly float BOUND_STEER = 0.08f;			// Share of the way to the steepest slope the worm turns per block, past a soft bound
	private static readonly float BRANCH_MIN_ANGLE = math.PI/4f;
	private static readonly float BRANCH_MAX_ANGLE = 2f*math.PI/3f;
	private static readonly float BRANCH_START = 0.2f;			// Branches start between these shares of their parent's length
	private static readonly float BRANCH_END = 0.8f;
	private static readonly float NOISE_OFFSET_RANGE = 200f;
	private static readonly float START_PITCH = 0.25f;			// VOLUME worms start with a slope of up to this share of maxPitch

	[ReadOnly]
	public NativeArray<PerlinWormSite> sites;
	[ReadOnly]
	public NativeArray<PerlinWormCaveData> types;
	[ReadOnly]
	public NativeArray<byte> caveNoise;

	public NativeList<PerlinWormSegment> segments;
	public NativeArray<int2> ranges;		// First segment and segment count of every site

	private struct Path{
		public float3 position;
		public float yaw;
		public float pitch;
		public float length;
		public float radiusScale;
		public int depth;
		public float3 noiseOffset;
		public bool isRoot;
	}

	public void Execute(){
		NativeList<Path> stack = new NativeList<Path>(8, Allocator.Temp);
		PerlinWormSite site;
		PerlinWormCaveData data;
		Random random;
		int first;

		for(int i=0; i < sites.Length; i++){
			site = sites[i];
			data = types[site.type];
			random = new Random(site.seed);
			first = segments.Length;

			stack.Clear();
			stack.Add(new Path{
				position = site.start,
				yaw = site.yaw,
				pitch = data.start == PerlinWormStart.GROUND ? -data.diveAngle : random.NextFloat(-START_PITCH, START_PITCH)*data.maxPitch,
				length = site.length,
				radiusScale = 1f,
				depth = 0,
				noiseOffset = random.NextFloat3()*NOISE_OFFSET_RANGE,
				isRoot = true
			});

			while(stack.Length > 0){
				Path path = stack[stack.Length-1];
				stack.RemoveAt(stack.Length-1);

				DrawPath(in path, in site, in data, ref random, stack);
			}

			ranges[i] = new int2(first, segments.Length - first);
		}

		stack.Dispose();
	}

	private void DrawPath(in Path path, in PerlinWormSite site, in PerlinWormCaveData data, ref Random random, NativeList<Path> stack){
		float3 position = path.position;
		float yaw = path.yaw;
		float pitch = path.pitch;
		float traveled = 0f;
		float radius, step, remaining, taper, excess;
		bool diving = path.isRoot && data.start == PerlinWormStart.GROUND;
		bool taperStart = !diving;
		float4 branchAt = BranchPoints(in path, in data, ref random, out int branchCount);
		int nextBranch = 0;

		while(traveled < path.length){
			// Radius, narrowing towards the ends
			radius = math.lerp(data.radius.x, data.radius.y, math.saturate(Noise(traveled*data.radiusStep, path.noiseOffset + new float3(0f, 57.31f, 0f))*0.75f + 0.5f)) * path.radiusScale;
			remaining = path.length - traveled;
			taper = data.taper > 0f ? math.smoothstep(0f, data.taper, remaining) : 1f;

			if(taperStart && data.taper > 0f)
				taper *= math.smoothstep(0f, data.taper, traveled);

			radius *= math.lerp(TAPER_MIN, 1f, taper);
			position.y = ClampHeight(position.y, radius*data.yScale, in site);

			segments.Add(new PerlinWormSegment{center = position, radius = radius, yScale = data.yScale, floor = data.floor, type = site.type});

			step = math.max(1f, radius*0.5f);

			// Slope: held while diving, then turned by noise, pulled towards horizontal and steered back between the soft bounds
			if(diving && traveled < data.diveLength){
				pitch = -data.diveAngle;
			}
			else{
				pitch += data.pitchTurn * Noise(traveled*data.turnStep, path.noiseOffset + new float3(31.73f, 0f, 0f)) * step;
				pitch -= pitch * math.min(1f, data.pitchDamping*step);

				excess = (position.y - site.high)/BOUND_MARGIN;
				if(excess > 0f)
					pitch = math.lerp(pitch, -data.maxPitch, math.min(1f, math.saturate(excess)*BOUND_STEER*step));

				excess = (site.low - position.y)/BOUND_MARGIN;
				if(excess > 0f)
					pitch = math.lerp(pitch, data.maxPitch, math.min(1f, math.saturate(excess)*BOUND_STEER*step));

				pitch = math.clamp(pitch, -data.maxPitch, data.maxPitch);
			}

			yaw += data.turn * Noise(traveled*data.turnStep, path.noiseOffset) * step;

			position += new float3(math.cos(pitch)*math.cos(yaw), math.sin(pitch), math.cos(pitch)*math.sin(yaw)) * step;
			traveled += step;

			// Branches split off at the points picked for this path
			while(nextBranch < branchCount && traveled >= branchAt[nextBranch]){
				StartBranch(in path, position, yaw, pitch, path.length - traveled, in site, in data, ref random, stack);
				nextBranch++;
			}
		}

		if(random.NextFloat() < data.roomEndChance)
			AddRoom(position, in site, in data, ref random);
	}

	// Distances along a path at which its branches start, in order. Unused entries are past the end of the path
	private float4 BranchPoints(in Path path, in PerlinWormCaveData data, ref Random random, out int count){
		float4 points = new float4(float.MaxValue);
		float swap;

		count = path.depth < data.branchDepth ? random.NextInt(data.branches.x, data.branches.y+1) : 0;

		for(int i=0; i < count; i++)
			points[i] = random.NextFloat(BRANCH_START, BRANCH_END) * path.length;

		// Insertion sort of at most 4 values
		for(int i=1; i < count; i++){
			for(int j=i; j > 0 && points[j] < points[j-1]; j--){
				swap = points[j];
				points[j] = points[j-1];
				points[j-1] = swap;
			}
		}

		return points;
	}

	private void StartBranch(in Path parent, float3 position, float yaw, float pitch, float remaining, in PerlinWormSite site, in PerlinWormCaveData data, ref Random random, NativeList<Path> stack){
		float side = random.NextFloat() < 0.5f ? -1f : 1f;
		float angle = random.NextFloat(BRANCH_MIN_ANGLE, BRANCH_MAX_ANGLE);
		float length = remaining * data.branchLengthScale;
		float3 noiseOffset = random.NextFloat3()*NOISE_OFFSET_RANGE;

		if(random.NextFloat() < data.roomJunctionChance)
			AddRoom(position, in site, in data, ref random);

		if(length < MIN_BRANCH_LENGTH)
			return;

		stack.Add(new Path{
			position = position,
			yaw = yaw + side*angle,
			pitch = pitch*0.5f,
			length = length,
			radiusScale = parent.radiusScale * data.branchRadiusScale,
			depth = parent.depth + 1,
			noiseOffset = noiseOffset,
			isRoot = false
		});
	}

	private void AddRoom(float3 position, in PerlinWormSite site, in PerlinWormCaveData data, ref Random random){
		float radius = math.lerp(data.roomRadius.x, data.roomRadius.y, random.NextFloat());

		position.y = ClampHeight(position.y, radius*data.roomYScale, in site);
		segments.Add(new PerlinWormSegment{center = position, radius = radius, yScale = data.roomYScale, floor = data.roomFloor, type = site.type});
	}

	// Keeps a segment inside the layers the type may dig, so it is never cut flat at the border of a layer it can't reach
	private float ClampHeight(float y, float halfHeight, in PerlinWormSite site){
		float reach = halfHeight*(1f + types[site.type].roughness) + 1f;
		float low = site.minY + reach;
		float high = site.maxY - reach;

		if(low > high)
			return (site.minY + site.maxY)*0.5f;

		return math.clamp(y, low, high);
	}

	// 1D Perlin noise along a path: a line through the 3D noise, offset per path
	private float Noise(float t, float3 offset){
		return NoiseMaker.Noise3D(t + offset.x, offset.y, offset.z, caveNoise);
	}
}
