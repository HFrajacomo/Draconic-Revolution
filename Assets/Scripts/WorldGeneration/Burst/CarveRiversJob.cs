using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

/*
Carves the rivers that reach a chunk (see the Rivers section of World_Generation.md). Runs after the terrain and before the decoration, so riverbanks get the
biomes' layers and riverbeds their sand and clay. Works over a window of the chunk plus "pad" blocks on every side, since water outside the chunk changes it:
	1. Field: every column inside the channel of a river segment gets its water surface, interpolated along the segment, in quarter blocks. Each shore wanders
	   in and out of the half width by a noise of the column's own position (shoreWander), so the two sides of a river never mirror each other. Segments never join
	   the last node of a reach to the next node, which is on the rim of the lake it flows into. Lakes add their water at their level (see StampLake). Where water
	   overlaps, the lowest surface wins, but the bed of every column comes from the channel it is most central to, so the beds of overlapping segments and rivers
   join into one smooth bed. The source of a spring adds its flooded chamber.
   A spring tunnel ends at its mouth: a line across the segment from its last tunnel node to the first open one, through its middle, moved in and out by a
   noise (mouthJitter) so its edge is uneven. The tunnel keeps to its side of the line and the open river to the other
	   Waterfalls (RiverNode.FALL) split a river into tiers: a fall segment has no interpolated surface, but the top's surface upstream of its fall line (across
	   its middle) and the bottom's past it, and the segments near a fall stay on their own side of its line, so wide channels never reach over the cliff.
	   A river that joins another one, or a lake, by a waterfall falls into that water: it counts as the water below its last fall (see AboveFall)
	2. Spills and dams: open or lake water more than COUPLE_LIMIT quarters above open or lake water next to it falls into it (see Spills): two rivers, a river
	   and a lake, or two stretches of one river that touch at different heights merge by a waterfall instead of being walled off. Only where a tunnel meets
	   water more than COUPLE_LIMIT lower does the higher river column stay dry, walling the tunnel off. Lake columns are never dammed: their ground is the bed of
	   the basin, which would leave a hole in the lake
	3. Envelope: a water column is at most a quarter block above any water column next to it, so the rows of the surface drop one at a time and at least
	   4 columns apart. Only lowers surfaces, and the cap of every node keeps the banks at least 2 voxels over the water, so lowering never spills. Never across
	   a waterfall or a spill: the water above it keeps its height.
	   Falls: a water column right below a waterfall or a spill (next to water above the fall, 2 rows or more higher) holds its curtain (see BuildFalls and WriteFalls)
	4. Steps: where the surface drops a row, the top water voxel of the upper column flows towards the lower one (Level 2), and the voxels the liquid simulation
	   would spread from the steps (see LiquidStateRules) are found, so the river is already settled and a block update next to a step changes nothing.
	   A directional voxel needs one Still 3 voxel behind it and no second one beside it, or the simulation would turn it back into Still 3.
	   They only depend on the field, so they're found before the carve, which keeps room for them
	5. Carve: open water is dug down to its bed, which is flat across the channel and only gets shallower near its sides (bedPower). Lake water fills its basin
	   from the terrain up, and only digs where the envelope lowered it under the terrain, or where it covers the channel of a river, whose bed it keeps.
   A river level with the sea digs its bed into the columns of the sea too, so the sea floor never stands in its channel. Tunnel water gets an arch of air with rock kept above it, which flares
   into a cave mouth over the last mouthLength blocks before the open river.
	   The banks are cut by the bowl of the nearest water, which stands at its lip over it at the shore (see Lip: mostly level with the water, with ledges in
	   patches) and rises bankSlope per block plus bankCurve per squared block from it, out to the valley width, so banks start gentle at the water and get
	   steeper as they climb to the terrain. Lakes cast the bowls of their own shores. Columns next to water never go below the voxel over it, or 2 voxels next to
	   the steps and the flow around them, which needs room. A dry column next to water that is lower than that (where another river runs next to a lake at
	   another level) is raised with the layer's stone up to it: a levee. Where the terrain behind a bank is lower than the bank (a river running along a slope,
	   past the rim its cap keeps), it is filled with the layer's stone up to a slope falling fillSlope per block from the bank, so the ground eases up into it
	   instead of leaving a ridge with a hollow behind it. The waterfall curtains, the step states and their flow voxels are then written
	6. Ice: calm water in biomes whose river "ice" has a block freezes in patches, at its top water voxel (see FreezeWater)
Everything only depends on the river nodes, so neighbouring chunks compute the same field where their windows overlap, whatever order they're generated in.
Tunnel water and chambers get their bed here, since the decoration only reaches the top of the column
*/
[BurstCompile(FloatPrecision.Standard, FloatMode.Fast)]
public struct CarveRiversJob : IJob{
	private const byte DRY = 0;
	private const byte OPEN = 1;
	private const byte TUNNEL = 2;
	private const byte LAKE = 3;					// Open water of a lake: carved like open water with no depth, never dammed
	private const int COUPLE_LIMIT = 8;				// Quarter blocks: water columns next to each other further apart than this are dammed off instead of evened out
	private const int MAX_ENVELOPE_PASSES = 64;
	private const int MAX_DEMOTE_PASSES = 64;
	private const int MAX_LIP_PASSES = 8;			// Flow from a step travels at most 4 voxels, and each pass moves it by 1
	private const float CHAMBER_Y_SCALE = 0.6f;		// Height of a chamber as a share of its radius, above and below its water surface
	private const int CALM_RADIUS = 5;				// Blocks around a step where water never freezes: the flow placed around a step reaches 4 voxels from it
	private const float BANK_NOISE_OFFSET = 57.31f;	// Moves the bank noise away from the clay patches, which read the same table
	private const float SHORE_NOISE_OFFSET = 131.73f;	// Moves the shore noise away from the bank noise and the clay patches
	private const float MOUTH_NOISE_OFFSET = 211.19f;	// Moves the noise of the edge of tunnel mouths away from the other noises
	private const float CEILING_NOISE_OFFSET = 307.43f;	// Moves the noise of the ceiling of tunnel mouths away from the other noises
	private const float MOUTH_STEP = 0.2f;			// Frequency of the noises of tunnel mouths: lower makes longer bulges
	private const float MOUTH_FLARE = 1f;			// How much higher than its headroom the vault of a tunnel gets at its mouth: 1 doubles it, where the rock allows

	public ChunkPos pos;
	public int pad;
	public int seaLevel;

	[ReadOnly]
	public NativeArray<RiverNode> nodes;
	[ReadOnly]
	public NativeArray<int2> runs;					// First node and node count of every stretch of river that reaches the window
	[ReadOnly]
	public NativeArray<int3> runJoins;				// Per stretch: its river, and the river and the lake (index into lakes) it flows into, -1 for none (see AboveFall)
	[ReadOnly]
	public NativeArray<RiverLake> lakes;			// Lakes whose box and shores reach the window
	[ReadOnly]
	public NativeArray<ushort> lakePivots;			// Heights of the pivots of every lake's box (see RiverLake.dataOffset)
	[ReadOnly]
	public NativeArray<byte> lakeMask;				// 1 for the pivots of every lake's box under its water
	[ReadOnly]
	public NativeArray<RiverTypeData> types;
	public ushort leveeBlock;						// Fill block of the layer, for levees

	public NativeArray<ushort> blockData;
	public NativeArray<float> heightMap;
	public NativeArray<float> groundMap;
	public NativeArray<int2> riverMap;				// Per column (x*Chunk.chunkWidth + z): surface+1 of the open river water over it (0 for none) and its river type
	public NativeList<int2> fluidStates;			// Voxel index and liquid state of every voxel of the chunk that isn't Still 3

	// Riverbeds of the tunnels and chambers (see RiverBed)
	[ReadOnly]
	public NativeArray<byte> patchNoise;
	[ReadOnly]
	public NativeArray<byte> blendNoise;
	[ReadOnly]
	public NativeArray<RiverBedData> biomeRiverBeds;
	[ReadOnly]
	public NativeArray<RiverIceData> biomeRiverIce;
	public int riverTypeCount;
	public BiomeNeighborhood biomes;
	public bool blendBiomes;
	public FluidFloorData fluidFloor;

	// Field of the window, indexed by x*size + z. Kept out of the job's own fields, since the job system checks every container a job holds when it is scheduled
	private struct Field{
		public int size;
		public int originX;
		public int originZ;
		public NativeArray<int> surface;			// Water surface in quarter blocks
		public NativeArray<int> raw;				// Water surface as the segments and lakes stamped it, before the envelope lowers it. Decides the spills (see Spills)
		public NativeArray<byte> kind;
		public NativeArray<float> ratio;			// Distance to the middle of the channel the column is most central to, as a share of its half width. With depth and bedPower, the bed
		public NativeArray<float> depth;
		public NativeArray<float> slope;
		public NativeArray<float> curve;
		public NativeArray<float> bankMin;
		public NativeArray<float> bankMax;
		public NativeArray<float> levelShore;
		public NativeArray<float> bedPower;
		public NativeArray<float> fillSlope;
		public NativeArray<float> valley;
		public NativeArray<float> headroom;
		public NativeArray<float> chamber;			// Half height of the chamber at the column, 0 outside of chambers
		public NativeArray<int> riverType;
		public NativeArray<int> run;				// Stretch of river the column's water comes from (-1 for lakes), and its tier: the waterfalls before it along the stretch
		public NativeArray<int> tier;
		public NativeArray<int> fallTop;			// Columns under a waterfall: row of the top water voxel of the fall over them. int.MinValue elsewhere
		public NativeArray<float> mouth;			// Tunnel columns near the mouth of their tunnel: blocks from them to its edge. -1 elsewhere
		public NativeArray<int> lake;				// Lake of the column's water (index into lakes), -1 for rivers
		public NativeArray<int> runTiers;			// Per stretch: its waterfalls, so the tier of its water past the last one
	}

	public void Execute(){
		Field f = new Field();

		f.size = Chunk.chunkWidth + 2*this.pad;
		f.originX = pos.x*Chunk.chunkWidth - this.pad;
		f.originZ = pos.z*Chunk.chunkWidth - this.pad;

		int cells = f.size*f.size;

		f.surface = new NativeArray<int>(cells, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
		f.raw = new NativeArray<int>(cells, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
		f.kind = new NativeArray<byte>(cells, Allocator.Temp);
		f.ratio = new NativeArray<float>(cells, Allocator.Temp);
		f.depth = new NativeArray<float>(cells, Allocator.Temp);
		f.slope = new NativeArray<float>(cells, Allocator.Temp);
		f.curve = new NativeArray<float>(cells, Allocator.Temp);
		f.bankMin = new NativeArray<float>(cells, Allocator.Temp);
		f.bankMax = new NativeArray<float>(cells, Allocator.Temp);
		f.levelShore = new NativeArray<float>(cells, Allocator.Temp);
		f.bedPower = new NativeArray<float>(cells, Allocator.Temp);
		f.fillSlope = new NativeArray<float>(cells, Allocator.Temp);
		f.valley = new NativeArray<float>(cells, Allocator.Temp);
		f.headroom = new NativeArray<float>(cells, Allocator.Temp);
		f.chamber = new NativeArray<float>(cells, Allocator.Temp);
		f.riverType = new NativeArray<int>(cells, Allocator.Temp);
		f.run = new NativeArray<int>(cells, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
		f.tier = new NativeArray<int>(cells, Allocator.Temp);
		f.fallTop = new NativeArray<int>(cells, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
		f.mouth = new NativeArray<float>(cells, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
		f.lake = new NativeArray<int>(cells, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
		f.runTiers = new NativeArray<int>(math.max(1, runs.Length), Allocator.Temp);

		for(int i=0; i < cells; i++){
			f.surface[i] = int.MaxValue;
			f.run[i] = -1;
			f.fallTop[i] = int.MinValue;
			f.mouth[i] = -1f;
			f.lake[i] = -1;
			f.ratio[i] = float.MaxValue;
		}

		NativeArray<sbyte> direction = new NativeArray<sbyte>(cells, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
		NativeArray<ushort> lips = new NativeArray<ushort>(cells, Allocator.Temp, NativeArrayOptions.UninitializedMemory);

		BuildField(ref f);
		f.raw.CopyFrom(f.surface);
		RemoveDams(ref f);
		BuildEnvelope(ref f);
		BuildFalls(ref f);
		BuildSteps(ref f, direction, lips);
		Carve(ref f, direction, lips);
		WriteFalls(ref f);
		WriteStates(ref f, direction, lips);
		FreezeWater(ref f, direction, lips);

		direction.Dispose();
		lips.Dispose();

		f.surface.Dispose();
		f.raw.Dispose();
		f.kind.Dispose();
		f.ratio.Dispose();
		f.depth.Dispose();
		f.slope.Dispose();
		f.curve.Dispose();
		f.bankMin.Dispose();
		f.bankMax.Dispose();
		f.levelShore.Dispose();
		f.bedPower.Dispose();
		f.fillSlope.Dispose();
		f.valley.Dispose();
		f.headroom.Dispose();
		f.chamber.Dispose();
		f.riverType.Dispose();
		f.run.Dispose();
		f.tier.Dispose();
		f.fallTop.Dispose();
		f.mouth.Dispose();
		f.lake.Dispose();
		f.runTiers.Dispose();
	}

	/*
	Field
	*/

	private void BuildField(ref Field f){
		int2 run;
		RiverNode a, b;
		int tier, mouth;

		for(int r=0; r < runs.Length; r++){
			run = runs[r];
			tier = 0;
			mouth = MouthNode(run);

			for(int k=0; k < run.y; k++){
				a = nodes[run.x + k];
				b = nodes[run.x + math.min(k+1, run.y-1)];

				if(run.y == 1 || (k < run.y-1 && (a.flags & RiverNode.REACH_END) == 0))
					StampSegment(ref f, in a, in b, run, k, r, tier, mouth);
				if(a.chamberRadius > 0f)
					StampChamber(ref f, in a, r, tier);

				if((a.flags & RiverNode.FALL) != 0 && k < run.y-1)
					tier++;
			}

			f.runTiers[r] = tier;
		}

		for(int l=0; l < lakes.Length; l++)
			StampLake(ref f, lakes[l], l);
	}

	// First open node of a stretch after a tunnel node: its tunnel's mouth is on the segment before it. -1 when the stretch has none
	private int MouthNode(int2 run){
		for(int k=1; k < run.y; k++){
			if((nodes[run.x + k-1].flags & RiverNode.TUNNEL) != 0 && (nodes[run.x + k].flags & RiverNode.TUNNEL) == 0)
				return k;
		}

		return -1;
	}

	/*
	Segment k of a stretch of river, whose nodes come before it in its tier. A fall segment gives the top's surface to the columns upstream of its fall line and
	the bottom's to the rest. Every segment keeps to the columns past the line of the fall that starts its tier and before the line of the fall that ends it,
	when those falls are near enough for its channel to reach them, so the round ends of wide channels never reach over a cliff.
	Near the mouth of a tunnel (on the segment before node "mouth"), tunnel segments keep to the columns before its edge and open ones to the columns past it,
	and the segment of the mouth is tunnel before the edge and open past it. The edge is a line across that segment, through its middle, moved in and out by
	mouthJitter blocks of noise, so the hillside around the mouth breaks unevenly
	*/
	private void StampSegment(ref Field f, in RiverNode a, in RiverNode b, int2 run, int k, int r, int tier, int mouth){
		float reach = math.max(a.halfWidth + a.shoreWander, b.halfWidth + b.shoreWander) + 1f;
		bool open = ((a.flags | b.flags) & RiverNode.TUNNEL) == 0;
		float shoreStep = types[a.type].shoreStep;
		int span = (int)math.ceil(reach/math.max(types[a.type].step, 1f)) + 1;
		bool fall = (a.flags & RiverNode.FALL) != 0 && k < run.y-1;
		int startFall = -1;
		int endFall = -1;
		float2 startPos = float2.zero, startDir = float2.zero, endPos = float2.zero, endDir = float2.zero, fallPos = float2.zero, fallDir = float2.zero;
		bool nearMouth = mouth > 0 && k >= mouth-1-span && k <= mouth-1+span;
		float2 mouthPos = float2.zero, mouthDir = float2.zero;
		float mouthJitter = types[a.type].tunnelMouthJitter;
		float edge = 0f;
		bool tunnel;
		bool upper = true;
		int columnTier;
		float surface;

		for(int j=k-1; j >= math.max(0, k-span) && startFall < 0; j--){
			if((nodes[run.x + j].flags & RiverNode.FALL) != 0)
				startFall = j;
		}

		for(int m=k+1; m <= math.min(run.y-2, k+span) && endFall < 0; m++){
			if((nodes[run.x + m].flags & RiverNode.FALL) != 0)
				endFall = m;
		}

		if(startFall >= 0)
			FallLine(run, startFall, out startPos, out startDir);
		if(endFall >= 0)
			FallLine(run, endFall, out endPos, out endDir);
		if(fall)
			FallLine(run, k, out fallPos, out fallDir);
		if(nearMouth)
			FallLine(run, mouth-1, out mouthPos, out mouthDir);
		float2 ab = b.pos - a.pos;
		float length2 = math.dot(ab, ab);
		int x0 = math.max(0, (int)math.floor(math.min(a.pos.x, b.pos.x) - reach) - f.originX);
		int x1 = math.min(f.size-1, (int)math.ceil(math.max(a.pos.x, b.pos.x) + reach) - f.originX);
		int z0 = math.max(0, (int)math.floor(math.min(a.pos.y, b.pos.y) - reach) - f.originZ);
		int z1 = math.min(f.size-1, (int)math.ceil(math.max(a.pos.y, b.pos.y) + reach) - f.originZ);
		float2 p;
		float t, d, width, wander, central;
		int quarters, i;
		bool nearA;

		for(int x=x0; x <= x1; x++){
			for(int z=z0; z <= z1; z++){
				p = new float2(f.originX + x + 0.5f, f.originZ + z + 0.5f);
				t = length2 > 0f ? math.saturate(math.dot(p - a.pos, ab)/length2) : 0f;
				d = math.distance(p, a.pos + ab*t);
				width = math.lerp(a.halfWidth, b.halfWidth, t);
				wander = open ? math.lerp(a.shoreWander, b.shoreWander, t) : 0f;

				// Too far for even the widest shore, so the noise is only read near the water
				if(d > width + wander)
					continue;

				// The shore moves out by up to shoreWander, and in by as much but never past half the half width, so the channel never breaks
				if(open && wander > 0f){
					wander *= math.clamp(TerrainNoise.Perlin2D(p.x*shoreStep + SHORE_NOISE_OFFSET, p.y*shoreStep + SHORE_NOISE_OFFSET, patchNoise)*1.5f, -1f, 1f);
					width += math.max(wander, -0.5f*width);
				}

				if(d > width)
					continue;

				if(fall)
					upper = math.dot(p - fallPos, fallDir) < 0f;

				columnTier = fall && !upper ? tier+1 : tier;

				// Keep to this tier's side of the falls around it
				if(columnTier == tier && startFall >= 0 && math.dot(p - startPos, startDir) < 0f)
					continue;
				if((!fall || !upper) && endFall >= 0 && math.dot(p - endPos, endDir) >= 0f)
					continue;

				// Blocks past the edge of the tunnel's mouth (negative before it). The tunnel keeps to its side and the open river to the other
				if(nearMouth){
					edge = math.dot(p - mouthPos, mouthDir) + mouthJitter*math.clamp(TerrainNoise.Perlin2D(p.x*MOUTH_STEP + MOUTH_NOISE_OFFSET, p.y*MOUTH_STEP + MOUTH_NOISE_OFFSET, patchNoise)*1.5f, -1f, 1f);

					if(k < mouth-1 && edge >= 0f)
						continue;
					if(k >= mouth && edge < 0f)
						continue;
				}

				i = x*f.size + z;
				central = width > 0f ? d/width : 0f;

				// The bed follows the channel the column is most central to, whichever segment gives it its surface. The surface drops along the river, so the
				// round edge of the next segment wins the surface of the middle of every bend, and its bed would stand there as a spike, shallow like its edge
				if(central < f.ratio[i]){
					f.ratio[i] = central;
					f.depth[i] = math.lerp(a.depth, b.depth, t);
					f.bedPower[i] = math.lerp(a.bedPower, b.bedPower, t);
				}

				surface = fall ? (upper ? a.surface : b.surface) : math.lerp(a.surface, b.surface, t);
				quarters = (int)math.floor(surface*4f);

				// The lowest surface wins, and ties keep the first segment, which every chunk gathers in the same order
				if(quarters >= f.surface[i])
					continue;

				nearA = fall ? upper : (nearMouth && k == mouth-1 ? edge < 0f : t < 0.5f);
				tunnel = ((nearA ? a.flags : b.flags) & RiverNode.TUNNEL) != 0;

				f.surface[i] = quarters;
				f.kind[i] = tunnel ? TUNNEL : OPEN;
				f.mouth[i] = tunnel && nearMouth ? -edge : -1f;
				f.lake[i] = -1;
				f.slope[i] = math.lerp(a.bankSlope, b.bankSlope, t);
				f.curve[i] = math.lerp(a.bankCurve, b.bankCurve, t);
				f.bankMin[i] = math.lerp(a.bankHeightMin, b.bankHeightMin, t);
				f.bankMax[i] = math.lerp(a.bankHeightMax, b.bankHeightMax, t);
				f.levelShore[i] = math.lerp(a.levelShore, b.levelShore, t);
				f.fillSlope[i] = math.lerp(a.fillSlope, b.fillSlope, t);
				f.valley[i] = math.lerp(a.valleyWidth, b.valleyWidth, t);
				f.headroom[i] = nearA ? a.headroom : b.headroom;
				f.chamber[i] = 0f;
				f.riverType[i] = a.type;
				f.run[i] = r;
				f.tier[i] = columnTier;
			}
		}
	}

	// Line of the waterfall from node j of a stretch: through the middle of its segment, across it. Its direction points downstream
	private void FallLine(int2 run, int j, out float2 pos, out float2 dir){
		float2 top = nodes[run.x + j].pos;
		float2 bottom = nodes[run.x + j+1].pos;

		pos = (top + bottom)*0.5f;
		dir = math.normalizesafe(bottom - top, new float2(1f, 0f));
	}

	/*
	Water of a lake: the columns between its pivots whose predicted height is at or below its level, in a quad with a corner under its water (see RiverLake).
	The height is predicted like the generation job interpolates the pivots (see GenerateSurfaceChunkJob.BilinearIntepolateMap): the weights are multiples of
	1/16 and the pivots are whole numbers, so the sum is exact and every chunk predicts the height the column has. The lowest surface wins, and ties keep the
	river, which is stamped first. Shores come from the biome at the lake's lowest pivot
	*/
	private void StampLake(ref Field f, in RiverLake lake, int index){
		int quarters = lake.level*4;
		int x0 = math.max(lake.boxMin.x*4, f.originX);
		int x1 = math.min((lake.boxMin.x + lake.boxSize.x - 1)*4 - 1, f.originX + f.size - 1);
		int z0 = math.max(lake.boxMin.y*4, f.originZ);
		int z1 = math.min((lake.boxMin.y + lake.boxSize.y - 1)*4 - 1, f.originZ + f.size - 1);
		int lx, lz, height, i;
		float tx, tz;

		for(int x=x0; x <= x1; x++){
			lx = (x >> 2) - lake.boxMin.x;
			tx = (x & 3)*0.25f;

			for(int z=z0; z <= z1; z++){
				lz = (z >> 2) - lake.boxMin.y;
				tz = (z & 3)*0.25f;
				i = (x - f.originX)*f.size + z - f.originZ;

				if(quarters >= f.surface[i])
					continue;
				if(!InLake(in lake, lx, lz) && !InLake(in lake, lx+1, lz) && !InLake(in lake, lx, lz+1) && !InLake(in lake, lx+1, lz+1))
					continue;

				height = UnityEngine.Mathf.RoundToInt(LakePivot(in lake, lx, lz)*(1f-tx)*(1f-tz) + LakePivot(in lake, lx+1, lz)*(tx)*(1f-tz) + LakePivot(in lake, lx, lz+1)*(1f-tx)*(tz) + LakePivot(in lake, lx+1, lz+1)*(tx)*(tz));

				if(height > lake.level)
					continue;

				// Over the channel of a river, the lake keeps the river's bed, so the channel runs on through the lake's shallows. Otherwise every column whose
				// ground is at the lake's level would keep it, as pillars between the river's columns, which are dug to its bed
				if(f.kind[i] != OPEN){
					f.ratio[i] = 0f;
					f.depth[i] = 0f;
					f.bedPower[i] = 2f;
				}

				f.surface[i] = quarters;
				f.kind[i] = LAKE;
				f.slope[i] = lake.bankSlope;
				f.curve[i] = lake.bankCurve;
				f.bankMin[i] = lake.bankHeightMin;
				f.bankMax[i] = lake.bankHeightMax;
				f.levelShore[i] = lake.levelShore;
				f.fillSlope[i] = lake.fillSlope;
				f.run[i] = -1;
				f.tier[i] = 0;
				f.mouth[i] = -1f;
				f.lake[i] = index;
				f.valley[i] = lake.valleyWidth;
				f.headroom[i] = 0f;
				f.chamber[i] = 0f;
				f.riverType[i] = lake.type;
			}
		}
	}

	private float LakePivot(in RiverLake lake, int lx, int lz){
		return lakePivots[lake.dataOffset + lx*lake.boxSize.y + lz];
	}

	private bool InLake(in RiverLake lake, int lx, int lz){
		return lakeMask[lake.dataOffset + lx*lake.boxSize.y + lz] != 0;
	}

	// A flattened ellipsoid around the source of a spring, flooded up to the source's surface
	private void StampChamber(ref Field f, in RiverNode a, int r, int tier){
		float radius = a.chamberRadius;
		int quarters = (int)math.floor(a.surface*4f);
		int x0 = math.max(0, (int)math.floor(a.pos.x - radius - 1f) - f.originX);
		int x1 = math.min(f.size-1, (int)math.ceil(a.pos.x + radius + 1f) - f.originX);
		int z0 = math.max(0, (int)math.floor(a.pos.y - radius - 1f) - f.originZ);
		int z1 = math.min(f.size-1, (int)math.ceil(a.pos.y + radius + 1f) - f.originZ);
		float d;
		int i;

		for(int x=x0; x <= x1; x++){
			for(int z=z0; z <= z1; z++){
				d = math.distance(new float2(f.originX + x + 0.5f, f.originZ + z + 0.5f), a.pos);
				i = x*f.size + z;

				// The chamber replaces the start of its own tunnel, which has the same surface
				if(d > radius || quarters > f.surface[i])
					continue;

				f.surface[i] = quarters;
				f.kind[i] = TUNNEL;
				f.ratio[i] = 0f;
				f.chamber[i] = math.max(1f, math.sqrt(radius*radius - d*d)*CHAMBER_Y_SCALE);
				f.depth[i] = f.chamber[i];
				f.headroom[i] = f.chamber[i];
				f.bedPower[i] = a.bedPower;
				f.slope[i] = a.bankSlope;
				f.curve[i] = a.bankCurve;
				f.bankMin[i] = a.bankHeightMin;
				f.bankMax[i] = a.bankHeightMax;
				f.levelShore[i] = a.levelShore;
				f.fillSlope[i] = 0f;
				f.run[i] = r;
				f.tier[i] = tier;
				f.mouth[i] = -1f;
				f.lake[i] = -1;
				f.valley[i] = a.valleyWidth;
				f.riverType[i] = a.type;
			}
		}
	}

	/*
	Dams and envelope
	*/

	// A river column next to water more than COUPLE_LIMIT lower stays dry, unless it falls into it (see AboveFall), which only leaves the tunnels
	private void RemoveDams(ref Field f){
		NativeArray<bool> dams = new NativeArray<bool>(f.size*f.size, Allocator.Temp);
		int i, n;

		for(int x=0; x < f.size; x++){
			for(int z=0; z < f.size; z++){
				i = x*f.size + z;

				if(f.kind[i] == DRY || f.kind[i] == LAKE)
					continue;

				for(int dx=-1; dx <= 1; dx++){
					for(int dz=-1; dz <= 1; dz++){
						if(!Inside(ref f, x+dx, z+dz))
							continue;

						n = (x+dx)*f.size + z+dz;

						if(f.kind[n] != DRY && f.surface[n] < f.surface[i] - COUPLE_LIMIT && !AboveFall(ref f, i, n))
							dams[i] = true;
					}
				}
			}
		}

		for(i=0; i < dams.Length; i++){
			if(dams[i])
				f.kind[i] = DRY;
		}

		dams.Dispose();
	}

	// Chamfer passes over the water, until every water column is at most a quarter above its water neighbours
	private void BuildEnvelope(ref Field f){
		bool changed = true;

		for(int pass=0; pass < MAX_ENVELOPE_PASSES && changed; pass++){
			changed = false;

			for(int x=0; x < f.size; x++){
				for(int z=0; z < f.size; z++){
					changed |= Relax(ref f, x, z, x-1, z-1);
					changed |= Relax(ref f, x, z, x-1, z);
					changed |= Relax(ref f, x, z, x-1, z+1);
					changed |= Relax(ref f, x, z, x, z-1);
				}
			}

			for(int x=f.size-1; x >= 0; x--){
				for(int z=f.size-1; z >= 0; z--){
					changed |= Relax(ref f, x, z, x+1, z+1);
					changed |= Relax(ref f, x, z, x+1, z);
					changed |= Relax(ref f, x, z, x+1, z-1);
					changed |= Relax(ref f, x, z, x, z+1);
				}
			}
		}
	}

	private bool Relax(ref Field f, int x, int z, int nx, int nz){
		if(!Inside(ref f, nx, nz))
			return false;

		int i = x*f.size + z;
		int n = nx*f.size + nz;

		if(f.kind[i] == DRY || f.kind[n] == DRY || f.surface[n] + 1 >= f.surface[i] || AboveFall(ref f, i, n))
			return false;

		f.surface[i] = f.surface[n] + 1;
		return true;
	}

	/*
	Whether column i is upstream of a waterfall from column n, so its water keeps its height over the fall: both of the same stretch, i of an earlier tier, or n
	the water of the river or lake that i's stretch flows into, with i above the last fall of its stretch. So a river that joins another one (or a lake) by a
	waterfall falls into it, instead of being dammed off from it as a still pool. Any other water that spills into n falls into it too (see Spills).
	Callers check that n is water
	*/
	private bool AboveFall(ref Field f, int i, int n){
		int r = f.run[i];
		int3 join;

		if(Spills(ref f, i, n))
			return true;
		if(r < 0)
			return false;
		if(r == f.run[n])
			return f.tier[i] < f.tier[n];
		if(f.tier[i] >= f.runTiers[r])
			return false;

		join = runJoins[r];

		if(f.run[n] >= 0)
			return join.y >= 0 && runJoins[f.run[n]].x == join.y;

		return join.z >= 0 && f.kind[n] == LAKE && f.lake[n] == join.z;
	}

	/*
	Whether open or lake water column i spills into open or lake water column n next to it: it was stamped more than COUPLE_LIMIT quarters above it, so the
	envelope can't even them out. Where waters touch at different heights without a waterfall planned between them (a river that outranks the lower one and
	so can't join it, a lake that isn't the one a river joins, a join whose drop was too small to plan a fall, a river bending back into its own lower stretch),
	the higher one falls into the lower one instead of being walled off by a dam. It reads the stamped surfaces, which every chunk computes the same, so the
	envelope stays a plain lowering and neighbouring chunks agree. Where the envelope lowers the higher water by a row or more anyway, the drop left is a step
	(1 row) or a smaller fall (2 rows or more, see BuildFalls). Tunnels never spill: their water has rock over it
	*/
	private bool Spills(ref Field f, int i, int n){
		return (f.kind[i] == OPEN || f.kind[i] == LAKE) && (f.kind[n] == OPEN || f.kind[n] == LAKE) && f.raw[n] < f.raw[i] - COUPLE_LIMIT;
	}

	/*
	Waterfalls. The liquid simulation keeps a curtain of falling water standing (see VX_LiquidBehaviour): a Still 3 voxel with Falling 3 below it and a Still 3
	neighbour keeps feeding it and never spreads sideways, a Falling 3 voxel with liquid above and below it is a pivot that never spreads sideways either, and the
	bottom one rests on the Still 3 of the water below. So the open water column right below a fall gets Still 3 at the top of the fall, Falling 3 down to the
	voxel over its own water, and needs no banks beside it. Its top has the Still 3 of the water above the fall next to it, which is never made a step
	(see FindSteps). A Falling 3 voxel next to 2 Still 3 voxels becomes Still 3, which can only happen at inside corners of the cliff and changes nothing
	*/
	private void BuildFalls(ref Field f){
		int i, n, row, top;

		for(int x=1; x < f.size-1; x++){
			for(int z=1; z < f.size-1; z++){
				i = x*f.size + z;

				// Lakes too, where a river joins them by a waterfall
				if(f.kind[i] != OPEN && f.kind[i] != LAKE)
					continue;

				row = Row(ref f, i);
				top = int.MinValue;

				for(int d=0; d < 8; d+=2){
					n = (x + LiquidStateRules.DIRECTION_X[d])*f.size + z + LiquidStateRules.DIRECTION_Z[d];

					// Lakes can be above a fall too, where they spill into lower water
					if((f.kind[n] == OPEN || f.kind[n] == LAKE) && AboveFall(ref f, n, i) && Row(ref f, n) >= row + 2)
						top = math.max(top, Row(ref f, n));
				}

				f.fallTop[i] = top;
			}
		}
	}

	// Curtains of the waterfalls over the chunk's columns. Only into air, which the carve left over the water below
	private void WriteFalls(ref Field f){
		int i, row, top, index;
		ushort fluid;

		for(int x=0; x < Chunk.chunkWidth; x++){
			for(int z=0; z < Chunk.chunkWidth; z++){
				i = (x + this.pad)*f.size + z + this.pad;

				if(f.fallTop[i] == int.MinValue)
					continue;

				row = Row(ref f, i);
				top = math.min(f.fallTop[i], Chunk.chunkDepth-1);
				fluid = types[f.riverType[i]].fluid;

				for(int y=row+1; y <= top; y++){
					index = Index(x, y, z);

					if(blockData[index] != 0)
						continue;

					blockData[index] = fluid;

					// The top of the fall is Still 3, which needs no state
					if(y < top)
						fluidStates.Add(new int2(index, LiquidStateRules.FALLING3));
				}
			}
		}
	}

	/*
	Carving
	*/

	private void Carve(ref Field f, NativeArray<sbyte> direction, NativeArray<ushort> lips){
		NativeArray<int> walls = new NativeArray<int>(Chunk.chunkWidth*Chunk.chunkWidth, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
		NativeArray<int> floors = new NativeArray<int>(Chunk.chunkWidth*Chunk.chunkWidth, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
		NativeArray<int> fills = new NativeArray<int>(Chunk.chunkWidth*Chunk.chunkWidth, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
		int i, column, height, target;

		for(i=0; i < walls.Length; i++){
			walls[i] = int.MaxValue;
			floors[i] = int.MinValue;
			fills[i] = int.MinValue;
		}

		BuildBanks(ref f, walls, floors, fills, direction, lips);

		for(int x=0; x < Chunk.chunkWidth; x++){
			for(int z=0; z < Chunk.chunkWidth; z++){
				i = (x + this.pad)*f.size + z + this.pad;
				column = x*Chunk.chunkWidth + z;
				height = (int)heightMap[x*(Chunk.chunkWidth+1)+z];

				// Lake water has no depth, so it fills the basin from the terrain up
				if(f.kind[i] == OPEN || f.kind[i] == LAKE){
					// Columns of the sea hold water up to its surface already. A river level with the sea still digs its bed into them (CarveOpen only digs), or
					// the sea floor would stand in its channel as pillars wherever the coast dips under the sea level column by column
					if(height-1 >= this.seaLevel || Row(ref f, i) == this.seaLevel)
						CarveOpen(ref f, x, z, i, height);
				}
				else if(f.kind[i] == TUNNEL){
					CarveTunnel(ref f, x, z, i, height);
				}
				// Land: filled up to the fill and the floor (levees), then cut down to the wall, but never below the floor.
				// Floors only stop the cut, so the rock beside a tunnel, which casts no walls, stays
				else if(height-1 >= this.seaLevel){
					target = math.max(height, fills[column]);

					if(walls[column] != int.MaxValue)
						target = math.min(target, walls[column]);

					target = math.max(target, floors[column]);

					if(target > height)
						RaiseBank(x, z, target, height);
					else if(target < height)
						CutBank(x, z, target, height);
				}
				// Columns of the sea are never raised, which is left to it
				else if(walls[column] != int.MaxValue){
					CutBank(x, z, math.min(height, math.max(walls[column], floors[column])), height);
				}
			}
		}

		walls.Dispose();
		floors.Dispose();
		fills.Dispose();
	}

	/*
	Walls: bowls rising from every open water column (lakes too), out to its valley width: the bank stands at its lip over the water at the shore (see Lip), and
	rises bankSlope per block and bankCurve per squared block from there. They're combined with min, so a column follows the bowl of its nearest water and the
	bank eases out of the river.
	Floors: no column next to water goes below the voxel over it, which holds still water even when the bank is level with it. Next to a step, to water with flow
	placed over it (see SpreadLips) and to tunnels, they keep 2 voxels over it instead, for that flow and the voxel the simulation keeps there. Every other water
	column is still, so its shore can stay level with it.
	This keeps every water column contained even where the bowl of lower water nearby would cut deeper (steps, dams).
	Fills: slopes falling from the bank at the shore (its lip over the water), fillSlope per block, out to the valley width. They're combined with max, and the
	walls still cut them, so the filled ground never rises over a bank. Land lower than them is filled up, so where the terrain behind a bank dips (past the
	rim the cap of the river keeps), it eases up into the bank instead of leaving a ridge with a hollow behind it.
	Waterfalls: the water below a fall casts no walls or fills on land whose nearest water is above the fall (see BuildNearest). Its bowl would cut the land
	beside the upper water down to its own, many blocks lower, and leave only the floors standing as thin walls around the upper water. So the land follows the
	bowl of the water nearest to it, and the drop is a cliff across the valley, between the land of the two.
	Tunnel mouths: open water casts no walls or fills on land whose nearest water is the tunnel of its own stretch either, so the open river never cuts the
	hillside around and over the tunnel. The valley ends in a cliff at the mouth, with the tunnel opening in it like a cave
	*/
	private void BuildBanks(ref Field f, NativeArray<int> walls, NativeArray<int> floors, NativeArray<int> fills, NativeArray<sbyte> direction, NativeArray<ushort> lips){
		NativeArray<float> rise = BuildBankNoise();
		NativeArray<int> nearest = new NativeArray<int>(Chunk.chunkWidth*Chunk.chunkWidth, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
		bool search = BuildNearest(ref f, nearest);
		int i, row, wx, wz, reach, column, freeboard, lip;
		float d, e, limit;

		for(int x=0; x < f.size; x++){
			for(int z=0; z < f.size; z++){
				i = x*f.size + z;

				if(f.kind[i] == DRY)
					continue;

				row = Row(ref f, i);
				wx = x - this.pad;
				wz = z - this.pad;
				freeboard = f.kind[i] == TUNNEL || direction[i] >= 0 || lips[i] != LiquidStateRules.NONE ? 2 : 1;

				for(int dx=-1; dx <= 1; dx++){
					for(int dz=-1; dz <= 1; dz++){
						if(InChunk(wx+dx, wz+dz)){
							column = (wx+dx)*Chunk.chunkWidth + wz+dz;
							floors[column] = math.max(floors[column], row + freeboard);
						}
					}
				}

				if(f.kind[i] == TUNNEL)
					continue;

				limit = math.max(f.valley[i], 1.5f);
				reach = (int)math.ceil(limit);

				if(wx + reach < 0 || wx - reach >= Chunk.chunkWidth || wz + reach < 0 || wz - reach >= Chunk.chunkWidth)
					continue;

				for(int lx=math.max(0, wx-reach); lx <= math.min(Chunk.chunkWidth-1, wx+reach); lx++){
					for(int lz=math.max(0, wz-reach); lz <= math.min(Chunk.chunkWidth-1, wz+reach); lz++){
						d = math.sqrt((lx-wx)*(lx-wx) + (lz-wz)*(lz-wz));

						if(d > limit)
							continue;

						column = lx*Chunk.chunkWidth + lz;

						// Land nearest to the water above a fall from this one keeps the bank of that water, and land nearest to its tunnel keeps the hillside
						if(search && nearest[column] >= 0 && Shelters(ref f, nearest[column], i))
							continue;

						e = math.max(d - 1f, 0f);
						lip = Lip(ref f, i, rise[f.riverType[i]*Chunk.chunkWidth*Chunk.chunkWidth + column]);
						walls[column] = math.min(walls[column], row + 1 + lip + (int)(f.slope[i]*e + f.curve[i]*e*e));

						if(f.fillSlope[i] > 0f)
							fills[column] = math.max(fills[column], row + 1 + lip - (int)math.ceil(f.fillSlope[i]*e));
					}
				}
			}
		}

		rise.Dispose();
		nearest.Dispose();
	}

	/*
	Field index of the water nearest to every column of the chunk (open, lake or tunnel), within the valley width of that water, or -1. Of waters at the same
	distance, the one that shelters the other's land wins (see Shelters), so the land keeps its height. Only needed with waterfalls, spills or tunnel mouths in
	the field: false, and nothing is searched, without them
	*/
	private bool BuildNearest(ref Field f, NativeArray<int> nearest){
		NativeArray<float> distances;
		bool needed = false;
		int i, wx, wz, reach, column;
		float d, limit;

		for(i=0; i < runs.Length && !needed; i++)
			needed = f.runTiers[i] > 0;
		for(i=0; i < f.mouth.Length && !needed; i++)
			needed = f.mouth[i] >= 0f;
		// Spills have no tier, but their curtains mark them
		for(i=0; i < f.fallTop.Length && !needed; i++)
			needed = f.fallTop[i] != int.MinValue;

		if(!needed)
			return false;

		distances = new NativeArray<float>(nearest.Length, Allocator.Temp, NativeArrayOptions.UninitializedMemory);

		for(i=0; i < nearest.Length; i++){
			nearest[i] = -1;
			distances[i] = float.MaxValue;
		}

		for(int x=0; x < f.size; x++){
			for(int z=0; z < f.size; z++){
				i = x*f.size + z;

				if(f.kind[i] == DRY)
					continue;

				wx = x - this.pad;
				wz = z - this.pad;
				limit = math.max(f.valley[i], 1.5f);
				reach = (int)math.ceil(limit);

				if(wx + reach < 0 || wx - reach >= Chunk.chunkWidth || wz + reach < 0 || wz - reach >= Chunk.chunkWidth)
					continue;

				for(int lx=math.max(0, wx-reach); lx <= math.min(Chunk.chunkWidth-1, wx+reach); lx++){
					for(int lz=math.max(0, wz-reach); lz <= math.min(Chunk.chunkWidth-1, wz+reach); lz++){
						d = math.sqrt((lx-wx)*(lx-wx) + (lz-wz)*(lz-wz));

						if(d > limit)
							continue;

						column = lx*Chunk.chunkWidth + lz;

						if(d < distances[column] || (d == distances[column] && Shelters(ref f, i, nearest[column]))){
							distances[column] = d;
							nearest[column] = i;
						}
					}
				}
			}
		}

		distances.Dispose();
		return true;
	}

	// Whether land nearest to water column n keeps out the walls and fills of water column i: n is above a fall (or spill) into i, or the tunnel i comes out of
	private bool Shelters(ref Field f, int n, int i){
		return AboveFall(ref f, n, i) || (f.kind[n] == TUNNEL && f.kind[i] != TUNNEL && f.run[n] == f.run[i]);
	}

	/*
	Blocks a bank column stands over the water at the shore, from its bank noise (0 to 1). Below levelShore it stands at bankHeight's min (0 is level with the water,
	so it can be walked out of). Above, it rises in patches from min+1 to max. The noise gathers around its middle, so levelShore is only roughly the share of
	the shore that stays at the min
	*/
	private int Lip(ref Field f, int i, float noise){
		int low = (int)math.round(f.bankMin[i]);
		int high = math.max(low, (int)math.round(f.bankMax[i]));
		float share = f.levelShore[i];

		if(noise < share || high == low)
			return low;

		return math.min(high, (int)math.round(math.lerp(f.bankMin[i] + 1f, f.bankMax[i], (noise - share)/math.max(1f - share, 1e-4f))));
	}

	// Bank noise of every column of the chunk, from 0 to 1, for every river type, since each has its own bankStep. Only depends on the column's world position
	private NativeArray<float> BuildBankNoise(){
		int area = Chunk.chunkWidth*Chunk.chunkWidth;
		NativeArray<float> rise = new NativeArray<float>(this.riverTypeCount*area, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
		float step;

		for(int t=0; t < this.riverTypeCount; t++){
			step = types[t].bankStep;

			for(int x=0; x < Chunk.chunkWidth; x++){
				for(int z=0; z < Chunk.chunkWidth; z++)
					rise[t*area + x*Chunk.chunkWidth + z] = math.saturate(TerrainNoise.Perlin2D((pos.x*Chunk.chunkWidth + x)*step + BANK_NOISE_OFFSET, (pos.z*Chunk.chunkWidth + z)*step + BANK_NOISE_OFFSET, patchNoise)*0.75f + 0.5f);
			}
		}

		return rise;
	}

	/*
	Whether every water column within CALM_RADIUS of a water column has its row: a sliding min and max of the rows, along x and then along z.
	Only the water next to the chunk asks, and the pad keeps its whole radius inside the window, so neighbouring chunks agree
	*/
	private NativeArray<bool> BuildCalm(ref Field f){
		int cells = f.size*f.size;
		NativeArray<int> low = new NativeArray<int>(cells, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
		NativeArray<int> high = new NativeArray<int>(cells, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
		NativeArray<int> lowPass = new NativeArray<int>(cells, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
		NativeArray<int> highPass = new NativeArray<int>(cells, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
		NativeArray<bool> calm = new NativeArray<bool>(cells, Allocator.Temp);
		int i, n, minRow, maxRow;

		for(i=0; i < cells; i++){
			low[i] = f.kind[i] == DRY ? int.MaxValue : Row(ref f, i);
			high[i] = f.kind[i] == DRY ? int.MinValue : Row(ref f, i);
		}

		for(int x=0; x < f.size; x++){
			for(int z=0; z < f.size; z++){
				minRow = int.MaxValue;
				maxRow = int.MinValue;

				for(int dx=math.max(0, x-CALM_RADIUS); dx <= math.min(f.size-1, x+CALM_RADIUS); dx++){
					n = dx*f.size + z;
					minRow = math.min(minRow, low[n]);
					maxRow = math.max(maxRow, high[n]);
				}

				lowPass[x*f.size + z] = minRow;
				highPass[x*f.size + z] = maxRow;
			}
		}

		for(int x=0; x < f.size; x++){
			for(int z=0; z < f.size; z++){
				i = x*f.size + z;

				if(f.kind[i] == DRY)
					continue;

				minRow = int.MaxValue;
				maxRow = int.MinValue;

				for(int dz=math.max(0, z-CALM_RADIUS); dz <= math.min(f.size-1, z+CALM_RADIUS); dz++){
					n = x*f.size + dz;
					minRow = math.min(minRow, lowPass[n]);
					maxRow = math.max(maxRow, highPass[n]);
				}

				calm[i] = minRow == maxRow;
			}
		}

		low.Dispose();
		high.Dispose();
		lowPass.Dispose();
		highPass.Dispose();

		return calm;
	}

	private void CarveOpen(ref Field f, int x, int z, int i, int height){
		int row = Row(ref f, i);
		int waterDepth = WaterDepth(ref f, i);
		int bottom = math.max(1, math.min(row - waterDepth + 1, height));
		int top = math.min(Chunk.chunkDepth-1, math.max(row, height-1));
		ushort fluid = types[f.riverType[i]].fluid;

		for(int y=bottom; y <= top; y++)
			blockData[Index(x, y, z)] = y <= row ? fluid : (ushort)0;

		heightMap[x*(Chunk.chunkWidth+1)+z] = bottom;
		groundMap[x*(Chunk.chunkWidth+1)+z] = bottom;
		riverMap[x*Chunk.chunkWidth + z] = new int2(row + 1, f.riverType[i]);
	}

	/*
	Water under a vault of air, with at least "roof" voxels of rock kept under the ground. Where the rock is thinner, the vault gets lower instead of breaking
	through, down to water right under the rock, so a tunnel never opens single columns to the sky: it only opens where its nodes do (see ShapeRiversJob).
	The cap of the nodes keeps the ground at least 2 voxels over the water, so the water itself is always covered.
	Over the last mouthLength blocks before its mouth, the vault flares like a cave mouth: it gets up to MOUTH_FLARE higher than its headroom, with a ceiling
	made uneven by mouthJitter blocks of noise, and the rock kept over it thins from roof to mouthRoof
	*/
	private void CarveTunnel(ref Field f, int x, int z, int i, int height){
		RiverTypeData type = types[f.riverType[i]];
		int row = Row(ref f, i);
		int roof = (int)math.ceil(type.tunnelRoof);
		int waterDepth, arch, bottom, top;
		float vault, flare;
		int worldX = pos.x*Chunk.chunkWidth + x;
		int worldZ = pos.z*Chunk.chunkWidth + z;
		byte biome;

		if(f.chamber[i] > 0f){
			waterDepth = math.max(1, (int)math.round(f.chamber[i]));
			arch = waterDepth;
		}
		else{
			waterDepth = WaterDepth(ref f, i);
			vault = f.headroom[i];

			// Near the mouth: from 0 deep in the tunnel to 1 at its edge
			if(f.mouth[i] >= 0f && f.mouth[i] < type.tunnelMouthLength){
				flare = 1f - f.mouth[i]/type.tunnelMouthLength;
				vault = vault*(1f + MOUTH_FLARE*flare) + flare*type.tunnelMouthJitter*math.clamp(TerrainNoise.Perlin2D(worldX*MOUTH_STEP + CEILING_NOISE_OFFSET, worldZ*MOUTH_STEP + CEILING_NOISE_OFFSET, patchNoise)*1.5f, -1f, 1f);
				roof = (int)math.ceil(math.lerp(type.tunnelRoof, type.tunnelMouthRoof, flare));
			}

			// A flat vault: nearly full height across most of the channel, curving down at its walls
			arch = math.max(1, (int)math.round(vault*math.sqrt(math.max(0f, 1f - f.ratio[i]*f.ratio[i]*f.ratio[i]*f.ratio[i]))));
		}

		bottom = math.max(1, row - waterDepth + 1);
		top = math.min(row + arch, height - 1 - roof);

		for(int y=bottom; y <= row; y++)
			blockData[Index(x, y, z)] = type.fluid;
		for(int y=row+1; y <= top; y++)
			blockData[Index(x, y, z)] = 0;

		biome = this.blendBiomes ? BiomeBlend.GetColumnBiome(worldX, worldZ, pos, in biomes, blendNoise) : biomes.xz;
		RiverBed.Apply(blockData, x, z, bottom-1, worldX, worldZ, biomeRiverBeds[biome*this.riverTypeCount + f.riverType[i]], in this.fluidFloor, patchNoise, type.fluid);
	}

	// Water over the bed of a channel column: full depth across most of the channel, rising to 1 at its sides. bedPower 2 is a round bowl, higher is flatter
	private int WaterDepth(ref Field f, int i){
		return math.max(1, (int)math.round(f.depth[i]*(1f - math.pow(f.ratio[i], f.bedPower[i]))));
	}

	// Fills a dry column up to a new height with the layer's stone. The decoration then gives it the biome's layers
	private void RaiseBank(int x, int z, int newHeight, int height){
		newHeight = math.min(newHeight, Chunk.chunkDepth);

		for(int y=math.max(0, height); y < newHeight; y++)
			blockData[Index(x, y, z)] = this.leveeBlock;

		heightMap[x*(Chunk.chunkWidth+1)+z] = newHeight;
		groundMap[x*(Chunk.chunkWidth+1)+z] = newHeight;
	}

	private void CutBank(int x, int z, int newHeight, int height){
		if(newHeight >= height)
			return;

		newHeight = math.max(1, newHeight);

		for(int y=newHeight; y < math.min(height, Chunk.chunkDepth); y++)
			blockData[Index(x, y, z)] = 0;

		heightMap[x*(Chunk.chunkWidth+1)+z] = newHeight;
		groundMap[x*(Chunk.chunkWidth+1)+z] = newHeight;
	}

	/*
	Steps
	*/

	// Directions of the step voxels and the flow over the lower water around them. Only reads the field, so the carve can keep room for them
	private void BuildSteps(ref Field f, NativeArray<sbyte> direction, NativeArray<ushort> lips){
		int cells = f.size*f.size;
		NativeArray<ushort> nextLips = new NativeArray<ushort>(cells, Allocator.Temp, NativeArrayOptions.UninitializedMemory);

		for(int i=0; i < cells; i++){
			direction[i] = -1;
			lips[i] = LiquidStateRules.NONE;
		}

		FindSteps(ref f, direction);
		DemoteSteps(ref f, direction);
		SpreadLips(ref f, direction, lips, nextLips);

		nextLips.Dispose();
	}

	// A water column with a straight water neighbour one row lower flows towards the first such neighbour (North, East, South, West)
	private void FindSteps(ref Field f, NativeArray<sbyte> direction){
		int i, n, row;

		for(int x=1; x < f.size-1; x++){
			for(int z=1; z < f.size-1; z++){
				i = x*f.size + z;

				// Water under a fall holds its curtain, and the water feeding the top of a fall stays Still 3
				if(f.kind[i] == DRY || f.fallTop[i] != int.MinValue || FeedsFall(ref f, x, z))
					continue;

				row = Row(ref f, i);

				for(int d=0; d < 8; d+=2){
					n = (x + LiquidStateRules.DIRECTION_X[d])*f.size + z + LiquidStateRules.DIRECTION_Z[d];

					if(f.kind[n] != DRY && Row(ref f, n) == row - 1){
						direction[i] = (sbyte)d;
						break;
					}
				}
			}
		}
	}

	// Whether a water column is next to the top of a waterfall at its own row
	private bool FeedsFall(ref Field f, int x, int z){
		int i = x*f.size + z;
		int row = Row(ref f, i);
		int n;

		for(int d=0; d < 8; d+=2){
			n = (x + LiquidStateRules.DIRECTION_X[d])*f.size + z + LiquidStateRules.DIRECTION_Z[d];

			if(f.fallTop[n] == row)
				return true;
		}

		return false;
	}

	/*
	The simulation keeps a directional Level 2 voxel only with a Still 3 voxel behind it to feed it, and turns it into Still 3 when 2 straight neighbours are Still 3.
	Turning one into Still 3 can do the same to its neighbours, so this repeats until nothing changes
	*/
	private void DemoteSteps(ref Field f, NativeArray<sbyte> direction){
		bool changed = true;
		int i, row, still, d;

		for(int pass=0; pass < MAX_DEMOTE_PASSES && changed; pass++){
			changed = false;

			for(int x=1; x < f.size-1; x++){
				for(int z=1; z < f.size-1; z++){
					i = x*f.size + z;
					d = direction[i];

					if(d < 0)
						continue;

					row = Row(ref f, i);
					still = 0;

					for(int s=0; s < 8; s+=2){
						if(IsStill3(ref f, x + LiquidStateRules.DIRECTION_X[s], z + LiquidStateRules.DIRECTION_Z[s], row, direction))
							still++;
					}

					if(still >= 2 || !IsStill3(ref f, x + LiquidStateRules.DIRECTION_X[(d+4)%8], z + LiquidStateRules.DIRECTION_Z[(d+4)%8], row, direction)){
						direction[i] = -1;
						changed = true;
					}
				}
			}
		}
	}

	/*
	Flow the simulation spreads from the steps, on the row above the water of the lower columns. Every voxel takes the strongest state its straight neighbours
	spread into it (GetNewState). States only get weaker as they spread, so this settles in a few passes
	*/
	private void SpreadLips(ref Field f, NativeArray<sbyte> direction, NativeArray<ushort> lips, NativeArray<ushort> nextLips){
		bool changed = true;
		int i, y, d;
		ushort best, source, candidate;

		for(int pass=0; pass < MAX_LIP_PASSES && changed; pass++){
			changed = false;

			for(int x=1; x < f.size-1; x++){
				for(int z=1; z < f.size-1; z++){
					i = x*f.size + z;
					best = LiquidStateRules.NONE;

					// The voxel over the water under a fall is its curtain
					if(f.kind[i] != DRY && f.fallTop[i] == int.MinValue){
						y = Row(ref f, i) + 1;

						// d is the way the liquid moves: from the neighbour behind, into this column
						for(d=0; d < 8; d+=2){
							source = StateAt(ref f, x - LiquidStateRules.DIRECTION_X[d], z - LiquidStateRules.DIRECTION_Z[d], y, direction, lips);

							if(source == LiquidStateRules.NONE || !LiquidStateRules.SpreadsTo(source, d))
								continue;

							candidate = LiquidStateRules.GetNewState(source, d);

							if(candidate != LiquidStateRules.NONE && (best == LiquidStateRules.NONE || LiquidStateRules.PRIORITY[candidate] > LiquidStateRules.PRIORITY[best]))
								best = candidate;
						}
					}

					nextLips[i] = best;
					changed |= best != lips[i];
				}
			}

			for(i=0; i < lips.Length; i++)
				lips[i] = nextLips[i];
		}
	}

	private void WriteStates(ref Field f, NativeArray<sbyte> direction, NativeArray<ushort> lips){
		int i, row, index;
		ushort fluid;

		for(int x=0; x < Chunk.chunkWidth; x++){
			for(int z=0; z < Chunk.chunkWidth; z++){
				i = (x + this.pad)*f.size + z + this.pad;

				if(f.kind[i] == DRY)
					continue;

				row = Row(ref f, i);
				fluid = types[f.riverType[i]].fluid;

				if(direction[i] >= 0 && row < Chunk.chunkDepth)
					fluidStates.Add(new int2(Index(x, row, z), LiquidStateRules.StraightLevel2(direction[i])));

				if(lips[i] != LiquidStateRules.NONE && row + 1 < Chunk.chunkDepth){
					index = Index(x, row + 1, z);

					if(blockData[index] != 0)
						continue;

					blockData[index] = fluid;
					fluidStates.Add(new int2(index, lips[i]));
				}
			}
		}
	}

	/*
	Ice: the top water voxel of an open river or lake column turns into the ice block of its column's biome where the patch noise is within the river or lake
	range. Only where the water is calm (every water column within CALM_RADIUS has its row, so no step or flow from one is near) and at least 2 voxels deep,
	so the flow of the steps and the liquid under the ice stay as they are, and the riverbed still finds its water. Ice is solid to the liquid simulation,
	so the water under it stays still. Water at the sea's surface is left to the sea's own ice (SEA_SURFACE)
	*/
	private void FreezeWater(ref Field f, NativeArray<sbyte> direction, NativeArray<ushort> lips){
		NativeArray<bool> calm = default;
		RiverIceData ice;
		float2 range;
		float noise;
		int i, row, worldX, worldZ;
		byte biome;

		for(int x=0; x < Chunk.chunkWidth; x++){
			for(int z=0; z < Chunk.chunkWidth; z++){
				i = (x + this.pad)*f.size + z + this.pad;

				if((f.kind[i] != OPEN && f.kind[i] != LAKE) || f.fallTop[i] != int.MinValue)
					continue;

				row = Row(ref f, i);

				if(row <= this.seaLevel || row >= Chunk.chunkDepth || row <= (int)heightMap[x*(Chunk.chunkWidth+1)+z] || direction[i] >= 0 || lips[i] != LiquidStateRules.NONE)
					continue;

				worldX = pos.x*Chunk.chunkWidth + x;
				worldZ = pos.z*Chunk.chunkWidth + z;
				biome = this.blendBiomes ? BiomeBlend.GetColumnBiome(worldX, worldZ, pos, in biomes, blendNoise) : biomes.xz;
				ice = biomeRiverIce[biome*this.riverTypeCount + f.riverType[i]];

				if(!ice.enabled)
					continue;

				range = f.kind[i] == LAKE ? ice.lakePatch : ice.riverPatch;
				noise = NoiseMaker.PatchNoise2D(worldX*ice.patchStep, worldZ*ice.patchStep, patchNoise);

				if(noise < range.x || noise > range.y)
					continue;

				if(!calm.IsCreated)
					calm = BuildCalm(ref f);

				if(!calm[i] || blockData[Index(x, row, z)] != types[f.riverType[i]].fluid)
					continue;

				blockData[Index(x, row, z)] = ice.block;
			}
		}

		if(calm.IsCreated)
			calm.Dispose();
	}

	// State of the liquid at a voxel of a column at height y: its top water voxel, the flow above it, or none
	private ushort StateAt(ref Field f, int x, int z, int y, NativeArray<sbyte> direction, NativeArray<ushort> lips){
		if(!Inside(ref f, x, z))
			return LiquidStateRules.NONE;

		int i = x*f.size + z;

		if(f.kind[i] == DRY)
			return LiquidStateRules.NONE;

		int row = Row(ref f, i);

		if(row == y)
			return direction[i] >= 0 ? LiquidStateRules.StraightLevel2(direction[i]) : LiquidStateRules.STILL3;
		if(row + 1 == y)
			return lips[i];

		return LiquidStateRules.NONE;
	}

	private bool IsStill3(ref Field f, int x, int z, int row, NativeArray<sbyte> direction){
		if(!Inside(ref f, x, z))
			return false;

		int i = x*f.size + z;

		return f.kind[i] != DRY && Row(ref f, i) == row && direction[i] < 0;
	}

	/*
	Helpers
	*/

	// Row of the top water voxel of a water column. Surfaces are never below endLevel, so they're never negative
	private int Row(ref Field f, int i){
		return f.surface[i] >> 2;
	}

	private bool Inside(ref Field f, int x, int z){
		return x >= 0 && z >= 0 && x < f.size && z < f.size;
	}

	private static bool InChunk(int x, int z){
		return x >= 0 && z >= 0 && x < Chunk.chunkWidth && z < Chunk.chunkWidth;
	}

	private static int Index(int x, int y, int z){
		return x*Chunk.chunkWidth*Chunk.chunkDepth + y*Chunk.chunkWidth + z;
	}
}
