using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

/*
Walks the paths of rivers over the predicted terrain (see the Rivers section of World_Generation.md). Runs one river per entry of "active". From its source, at every step:
	- It records a node: its position, the height and erosion of the terrain there and how far along the path it is
	- It tests "candidates" headings spread over [-maxTurn, maxTurn] around its current heading, "lookahead" blocks ahead, and takes the one with the lowest score:
	  the terrain height there, plus "momentum" for turning away from the current heading, minus the meander noise for turning to its side
	- Where the terrain ahead rises more than lakeTrigger over the lowest ground it passed, the river is in a basin: it fills it from its lowest pivot (see Flood).
	  A basin big and deep enough is a lake candidate, which the main thread decides with the biome there (see WorldGenerator.DecideRiverLake). While it is
	  undecided, the walk stops and the river is pending: it is walked again once the main thread decided. Accepted, the reach ends with a node in the water, and
	  the next reach starts with a node in the water next to the spill point and a node on the rim there. Rejected, the river carries on, as without lakes
	- It stops "mouthExtension" nodes after reaching the sea (ground at or below endLevel), when its length runs out, or when the terrain ahead keeps rising more
	  than maxClimb above the lowest ground it passed (a dead end). reachedSea tells whether it reached the sea. Paths are never cut here, since a river that
	  stops before the sea may still flow into another river on its way (see WorldGenerator.PlanRiver, which applies mustReachSea)
LAKE sources start with the basin around them instead, and only walk a river when the main thread gave that lake an outlet.
The first heading of other sources looks around the whole source, so rivers leave downhill. Terrain heights come from TerrainShape.SampleSurface without plateaus,
which are far above every river's surface and lake (see RiverTypeData.maxSurface). Every choice comes from the river's seed and the decisions, so a path only depends
on the world seed and its cell.
Nodes are written into a block of "stride" entries per river, and counts holds how many each river has. Lakes go into a block of lakeStride entries per river, and
the pivots of each lake into a block of lakeBudget entries
*/
[BurstCompile(FloatPrecision.Standard, FloatMode.Fast)]
public struct SimulateRiverPathsJob : IJobParallelFor{
	// Decisions of the lake candidates (see WorldGenerator.DecideRiverLake)
	public const byte UNDECIDED = 0;
	public const byte ACCEPT = 1;				// A lake with an outlet: the river goes on from its spill point
	public const byte REJECT = 2;
	public const byte TERMINAL = 3;				// A standalone lake that doesn't overflow

	private static readonly int START_HEADINGS = 16;		// Headings the source looks at to pick its first one
	private static readonly int CLIMB_LIMIT = 3;			// Steps in a row the terrain ahead may climb past maxClimb before the river ends

	[ReadOnly]
	public NativeArray<RiverSite> sites;
	[ReadOnly]
	public NativeArray<RiverTypeData> types;
	[ReadOnly]
	public NativeArray<int> active;				// Sites this round walks
	[ReadOnly]
	public NativeArray<byte> decisions;			// Decision of every lake candidate of every site, decisionStride per site, in the order the walk meets them

	public SurfaceTerrainData terrain;
	[ReadOnly]
	public NativeArray<float> splines;
	[ReadOnly]
	public NativeArray<byte> baseNoise;
	[ReadOnly]
	public NativeArray<byte> erosionNoise;
	[ReadOnly]
	public NativeArray<byte> peakNoise;
	[ReadOnly]
	public NativeArray<byte> warpNoise;
	[ReadOnly]
	public NativeArray<byte> riverNoise;

	public int stride;							// Entries of nodes per river
	public int lakeStride;						// Entries of lakes per river
	public int decisionStride;					// Entries of decisions per river
	public int lakeBudget;						// Entries of the pivot buffers per lake

	[NativeDisableParallelForRestriction]
	public NativeArray<RiverPathNode> nodes;
	[NativeDisableParallelForRestriction]
	public NativeArray<int> counts;
	[NativeDisableParallelForRestriction]
	public NativeArray<byte> reachedSea;		// 1 for the rivers whose path reached the sea
	[NativeDisableParallelForRestriction]
	public NativeArray<RiverLake> lakes;
	[NativeDisableParallelForRestriction]
	public NativeArray<int> lakeCounts;			// Finished lakes of every river. A pending candidate is in the entry right after them
	[NativeDisableParallelForRestriction]
	public NativeArray<int> pending;			// Index of the candidate every river waits on, -1 when its walk is done
	[NativeDisableParallelForRestriction]
	public NativeArray<ushort> lakePivots;
	[NativeDisableParallelForRestriction]
	public NativeArray<byte> lakeMask;

	// What a fill found (see Flood)
	private struct Basin{
		public int spill;
		public int level;
		public int pitHeight;
		public int area;
		public int2 pit;
		public int2 boxMin;			// Box of the lake's pivots, ring included
		public int2 boxMax;
		public int2 spillPivot;		// First pivot past the rim, lower than it
		public int2 rimPivot;		// Lowest filled pivot next to the spill pivot
	}

	// Scratch of one river. Kept out of the job's fields, since the job system checks every container a job holds when it is scheduled
	private struct Scratch{
		public NativeHashMap<int2, int> pivots;		// Height of every pivot sampled
		public NativeList<int3> heap;				// Fill frontier: (height, x, z), lowest first
		public NativeHashMap<int2, byte> visited;	// 1 queued, 2 filled
		public NativeList<int3> filled;				// Pivots in the order they were filled
		public NativeHashSet<int2> tried;			// Pivots already filled from, or under the water of a basin already decided
	}

	public void Execute(int index){
		int s = this.active[index];
		RiverSite site = this.sites[s];
		RiverTypeData data = this.types[site.type];
		Scratch scratch = new Scratch{
			pivots = new NativeHashMap<int2, int>(1024, Allocator.Temp),
			heap = new NativeList<int3>(256, Allocator.Temp),
			visited = new NativeHashMap<int2, byte>(1024, Allocator.Temp),
			filled = new NativeList<int3>(256, Allocator.Temp),
			tried = new NativeHashSet<int2>(64, Allocator.Temp)
		};

		Walk(s, in site, in data, ref scratch);

		scratch.pivots.Dispose();
		scratch.heap.Dispose();
		scratch.visited.Dispose();
		scratch.filled.Dispose();
		scratch.tried.Dispose();
	}

	private void Walk(int s, in RiverSite site, in RiverTypeData data, ref Scratch scratch){
		int first = s*this.stride;
		int lakeFirst = s*this.lakeStride;
		int decisionFirst = s*this.decisionStride;
		int maxNodes = math.min(data.maxNodes, this.stride);
		int maxLakes = math.min(data.lakeMaxPerRiver, this.lakeStride);
		int maxCandidates = math.min(2*maxLakes, this.decisionStride);
		float2 pos = site.start;
		float heading;
		float distance = 0f;
		float lowest = float.MaxValue;
		int climbing = 0;
		int extra = -1;
		int count = 0;
		int lakeCount = 0;
		int candidate = 0;
		byte decision;
		TerrainSample sample;
		Basin basin;
		int2 pit;
		float2 inlet;
		float ground, meander, f, angle, height, score, bestScore, bestHeight, bestAngle;

		this.pending[s] = -1;
		this.lakeCounts[s] = 0;
		this.counts[s] = 0;
		this.reachedSea[s] = 0;

		if(site.mode == RiverSourceMode.LAKE){
			if(maxLakes == 0 || maxCandidates == 0 || maxNodes < 2)
				return;

			pit = Descend(LowestAround(site.start, data.lakeSearch, ref scratch), in data, ref scratch);

			if(!Flood(pit, in data, ref scratch, out basin))
				return;

			decision = this.decisions[decisionFirst];

			if(decision == UNDECIDED){
				WriteLake(lakeFirst, in basin, in site, -1, -1, ref scratch);
				this.pending[s] = 0;
				return;
			}
			if(decision == REJECT)
				return;

			lakeCount = 1;
			candidate = 1;

			if(decision == TERMINAL){
				WriteLake(lakeFirst, in basin, in site, -1, -1, ref scratch);
				this.lakeCounts[s] = 1;
				return;
			}

			WriteLake(lakeFirst, in basin, in site, -1, 0, ref scratch);
			MarkTried(in basin, ref scratch);
			StartOutlet(first, 0, in basin, (float2)(basin.pit*4), ref count, ref distance, out pos, out heading, ref scratch);
		}
		else{
			heading = StartHeading(pos, in data, site.yaw);
		}

		while(count < maxNodes){
			sample = Sample(pos);
			ground = math.ceil(sample.height);

			this.nodes[first + count] = new RiverPathNode{pos = pos, ground = ground, erosion = sample.erosion, distance = distance, lakeIn = -1, lakeOut = -1};
			count++;
			lowest = math.min(lowest, ground);

			// Past the coast, the river only keeps going for its mouth
			if(extra >= 0){
				extra++;

				if(extra > data.mouthExtension)
					break;
			}
			else if(ground - 1f <= data.endLevel){
				extra = 0;

				if(data.mouthExtension == 0)
					break;
			}
			else if(distance + data.step > site.length){
				break;
			}

			meander = TerrainNoise.Perlin2D(distance*data.meanderStep + site.noiseOffset.x, site.noiseOffset.y, this.riverNoise);
			bestScore = float.MaxValue;
			bestHeight = 0f;
			bestAngle = heading;

			for(int c=0; c < data.candidates; c++){
				f = (c/(float)(data.candidates-1))*2f - 1f;
				angle = heading + f*data.maxTurn;
				height = Sample(pos + Direction(angle)*data.lookahead).height;
				score = height + data.momentum*math.abs(f) - data.meanderTurn*meander*f;

				if(score < bestScore){
					bestScore = score;
					bestHeight = height;
					bestAngle = angle;
				}
			}

			// The river is in a basin: fill it, unless it was already tried
			if(extra < 0 && lakeCount < maxLakes && candidate < maxCandidates && bestHeight - (lowest - 1f) > data.lakeTrigger){
				pit = Descend(PivotOf(pos), in data, ref scratch);

				// Back in one of its own lakes, the river has nowhere else to go
				if(InLake(pit, lakeFirst, lakeCount))
					break;

				if(!scratch.tried.Contains(pit)){
					scratch.tried.Add(pit);

					// A river only flows down into its next lake
					if(Flood(pit, in data, ref scratch, out basin) && (lakeCount == 0 || basin.level < this.lakes[lakeFirst + lakeCount-1].level)){
						decision = this.decisions[decisionFirst + candidate];

						if(decision == UNDECIDED){
							WriteLake(lakeFirst + lakeCount, in basin, in site, -1, -1, ref scratch);
							this.pending[s] = candidate;
							this.lakeCounts[s] = lakeCount;
							this.counts[s] = count;
							return;
						}

						candidate++;
						MarkTried(in basin, ref scratch);

						// The inlet node, and the 2 nodes the outlet starts with
						if(decision != REJECT && count + 3 <= maxNodes){
							inlet = NearestLakePivot(pos, in basin, ref scratch);

							sample = Sample(inlet);
							distance += math.distance(pos, inlet);
							this.nodes[first + count] = new RiverPathNode{pos = inlet, ground = math.ceil(sample.height), erosion = sample.erosion, distance = distance, lakeIn = lakeCount, lakeOut = -1};
							count++;

							WriteLake(lakeFirst + lakeCount, in basin, in site, count-1, count, ref scratch);
							StartOutlet(first, lakeCount, in basin, inlet, ref count, ref distance, out pos, out heading, ref scratch);
							lakeCount++;
							lowest = float.MaxValue;
							climbing = 0;
							continue;
						}
					}
				}
			}

			// The surface can't be above the lowest ground the river passed, so ground ahead far above it is a ridge the river would have to cut through
			if(extra < 0 && bestHeight - (lowest - 1f) > data.maxClimb){
				climbing++;

				if(climbing >= CLIMB_LIMIT)
					break;
			}
			else{
				climbing = 0;
			}

			heading = bestAngle;
			pos += Direction(heading)*data.step;
			distance += data.step;
		}

		// extra only starts counting once the path reaches the sea
		this.reachedSea[s] = (byte)(extra >= 0 ? 1 : 0);
		this.counts[s] = count;
		this.lakeCounts[s] = lakeCount;
	}

	/*
	Lakes
	*/

	/*
	Writes the first node of the reach leaving a lake: in the water, at the lake pivot closest to the rim pivot. The walk goes on from the rim pivot towards the
	spill pivot, so the channel between those 2 nodes cuts through the rim where the lake would spill. Only right after the Flood of that lake
	*/
	private void StartOutlet(int first, int lakeIndex, in Basin basin, float2 from, ref int count, ref float distance, out float2 pos, out float heading, ref Scratch scratch){
		float2 rim = (float2)(basin.rimPivot*4);
		float2 mouth = NearestLakePivot(rim, in basin, ref scratch);
		TerrainSample sample = Sample(mouth);

		distance += math.distance(from, mouth);
		this.nodes[first + count] = new RiverPathNode{pos = mouth, ground = math.ceil(sample.height), erosion = sample.erosion, distance = distance, lakeIn = -1, lakeOut = lakeIndex};
		count++;

		distance += math.distance(mouth, rim);
		pos = rim;
		heading = Heading(rim, (float2)(basin.spillPivot*4));
	}

	/*
	Fills a basin from its lowest pivot (8 neighbours), lowest pivot first, raising the level to every pivot it fills. Until then, every pivot it fills is at least as
	high as the one before, so the first one lower than the level is past the rim: the spill pivot. The lake's pivots are the filled ones under the spill height S.
	They were all filled before the first pivot of height S, while every pivot waiting next to them was at least S (or it would have been filled first), so every
	pivot next to the lake that isn't in it is at least S: 2 over the water at S-2. That is what holds the lake.
	It is no lake when it reaches the sea, grows wider than lakeMaxPivots, holds a pivot above maxSurface (whose plateaus would change it) or is too small or shallow.
	Ties of height fill x first, then z, so the same basin always fills the same way
	*/
	private bool Flood(int2 pit, in RiverTypeData data, ref Scratch scratch, out Basin basin){
		int3 e;
		int2 p, n, fillMin, fillMax;
		int level = int.MinValue;
		int lakePivots = 0;
		int bestRim = int.MaxValue;
		int height;
		bool spilled = false;

		basin = new Basin();
		scratch.heap.Clear();
		scratch.visited.Clear();
		scratch.filled.Clear();

		Push(ref scratch, new int3(Pivot(pit, ref scratch), pit.x, pit.y));
		scratch.visited[pit] = 1;
		fillMin = pit;
		fillMax = pit;

		while(scratch.heap.Length > 0){
			e = Pop(ref scratch);
			p = e.yz;

			if(e.x < level){
				basin.spillPivot = p;
				spilled = true;
				break;
			}

			// Ground at the sea's surface is the coast, and plateaus would change the pivots
			if(e.x - 1 <= data.endLevel || e.x > data.maxSurface)
				return false;

			level = e.x;
			scratch.filled.Add(e);
			scratch.visited[p] = 2;
			fillMin = math.min(fillMin, p);
			fillMax = math.max(fillMax, p);

			if(math.any(fillMax - fillMin + 1 > data.lakeMaxPivots))
				return false;

			for(int dx=-1; dx <= 1; dx++){
				for(int dz=-1; dz <= 1; dz++){
					n = p + new int2(dx, dz);

					if((dx == 0 && dz == 0) || scratch.visited.ContainsKey(n))
						continue;

					scratch.visited[n] = 1;
					Push(ref scratch, new int3(Pivot(n, ref scratch), n.x, n.y));
				}
			}
		}

		if(!spilled)
			return false;

		basin.spill = level;
		basin.level = level - 2;
		basin.pit = pit;
		basin.pitHeight = scratch.filled[0].x;
		basin.boxMin = new int2(int.MaxValue);
		basin.boxMax = new int2(int.MinValue);

		for(int i=0; i < scratch.filled.Length; i++){
			if(scratch.filled[i].x >= basin.spill)
				continue;

			lakePivots++;
			basin.boxMin = math.min(basin.boxMin, scratch.filled[i].yz);
			basin.boxMax = math.max(basin.boxMax, scratch.filled[i].yz);
		}

		basin.area = lakePivots*16;

		if(lakePivots == 0 || basin.area < data.lakeMinArea || basin.level - basin.pitHeight + 1 < data.lakeMinDepth)
			return false;

		basin.boxMin -= 1;
		basin.boxMax += 1;

		// Every pivot of the box decides the height of columns of the lake, so none may be changed by a plateau
		for(int x=basin.boxMin.x; x <= basin.boxMax.x; x++){
			for(int z=basin.boxMin.y; z <= basin.boxMax.y; z++){
				if(Pivot(new int2(x, z), ref scratch) > data.maxSurface)
					return false;
			}
		}

		// The pivot that queued the spill pivot was filled at the spill height or above it
		for(int dx=-1; dx <= 1; dx++){
			for(int dz=-1; dz <= 1; dz++){
				n = basin.spillPivot + new int2(dx, dz);

				if((dx == 0 && dz == 0) || !IsFilled(n, ref scratch))
					continue;

				height = Pivot(n, ref scratch);

				if(height >= basin.spill && height < bestRim){
					bestRim = height;
					basin.rimPivot = n;
				}
			}
		}

		return bestRim != int.MaxValue;
	}

	// Writes a lake into its entry, with the heights and mask of the pivots of its box. Only right after its Flood
	private void WriteLake(int entry, in Basin basin, in RiverSite site, int inletNode, int outletNode, ref Scratch scratch){
		int2 size = basin.boxMax - basin.boxMin + 1;
		int offset = entry*this.lakeBudget;
		int2 p;
		int height;

		for(int x=0; x < size.x; x++){
			for(int z=0; z < size.y; z++){
				p = basin.boxMin + new int2(x, z);
				height = Pivot(p, ref scratch);

				this.lakePivots[offset + x*size.y + z] = (ushort)math.clamp(height, 0, ushort.MaxValue);
				this.lakeMask[offset + x*size.y + z] = (byte)(IsFilled(p, ref scratch) && height < basin.spill ? 1 : 0);
			}
		}

		this.lakes[entry] = new RiverLake{
			level = basin.level,
			spill = basin.spill,
			pit = basin.pit,
			pitHeight = basin.pitHeight,
			boxMin = basin.boxMin,
			boxSize = size,
			dataOffset = offset,
			area = basin.area,
			erosion = Sample((float2)(basin.pit*4)).erosion,
			inletNode = inletNode,
			outletNode = outletNode,
			type = site.type
		};
	}

	// Keeps the walk from filling a basin it already decided again, from another of its lowest pivots. Only right after its Flood
	private static void MarkTried(in Basin basin, ref Scratch scratch){
		for(int i=0; i < scratch.filled.Length; i++){
			if(scratch.filled[i].x < basin.spill)
				scratch.tried.Add(scratch.filled[i].yz);
		}
	}

	// Whether a pivot is under the water of one of the river's finished lakes
	private bool InLake(int2 p, int lakeFirst, int lakeCount){
		RiverLake lake;
		int2 local;

		for(int i=0; i < lakeCount; i++){
			lake = this.lakes[lakeFirst + i];
			local = p - lake.boxMin;

			if(math.all(local >= 0) && math.all(local < lake.boxSize) && this.lakeMask[lake.dataOffset + local.x*lake.boxSize.y + local.y] != 0)
				return true;
		}

		return false;
	}

	// Lake pivot closest to a position, in world X and Z. Only right after the Flood of that lake
	private static float2 NearestLakePivot(float2 pos, in Basin basin, ref Scratch scratch){
		float2 best = (float2)(basin.pit*4);
		float bestDistance = float.MaxValue;
		float2 p;
		float d;

		for(int i=0; i < scratch.filled.Length; i++){
			if(scratch.filled[i].x >= basin.spill)
				continue;

			p = (float2)(scratch.filled[i].yz*4);
			d = math.distancesq(p, pos);

			if(d < bestDistance){
				bestDistance = d;
				best = p;
			}
		}

		return best;
	}

	// Follows the steepest way down over the pivots, at most lakeMaxPivots steps
	private int2 Descend(int2 p, in RiverTypeData data, ref Scratch scratch){
		int2 best, n;
		int bestHeight, height;

		for(int step=0; step < data.lakeMaxPivots; step++){
			best = p;
			bestHeight = Pivot(p, ref scratch);

			for(int dx=-1; dx <= 1; dx++){
				for(int dz=-1; dz <= 1; dz++){
					n = p + new int2(dx, dz);
					height = Pivot(n, ref scratch);

					if(height < bestHeight){
						bestHeight = height;
						best = n;
					}
				}
			}

			if(best.Equals(p))
				break;

			p = best;
		}

		return p;
	}

	// Lowest pivot within a radius in blocks of a position. Ties keep the first one, x first
	private int2 LowestAround(float2 pos, float radius, ref Scratch scratch){
		int2 center = PivotOf(pos);
		int r = (int)math.ceil(radius/4f);
		int2 best = center;
		int bestHeight = Pivot(center, ref scratch);
		int2 p;
		int height;

		for(int dx=-r; dx <= r; dx++){
			for(int dz=-r; dz <= r; dz++){
				if(dx*dx + dz*dz > r*r)
					continue;

				p = center + new int2(dx, dz);
				height = Pivot(p, ref scratch);

				if(height < bestHeight){
					bestHeight = height;
					best = p;
				}
			}
		}

		return best;
	}

	private static bool IsFilled(int2 p, ref Scratch scratch){
		byte state;

		return scratch.visited.TryGetValue(p, out state) && state == 2;
	}

	// Pivot height like the generation job makes it (see GenerateSurfaceChunkJob.GeneratePivots), without plateaus. p is in pivot coordinates (world / 4)
	private int Pivot(int2 p, ref Scratch scratch){
		int height;

		if(scratch.pivots.TryGetValue(p, out height))
			return height;

		height = (int)math.ceil(Sample((float2)(p*4)).height);
		scratch.pivots.TryAdd(p, height);

		return height;
	}

	private static int2 PivotOf(float2 pos){
		return (int2)math.round(pos/4f);
	}

	// Binary heap ordered by height, then x, then z
	private static void Push(ref Scratch scratch, int3 e){
		int i = scratch.heap.Length;
		int parent;

		scratch.heap.Add(e);

		while(i > 0){
			parent = (i-1)/2;

			if(!Less(scratch.heap[i], scratch.heap[parent]))
				break;

			Swap(ref scratch, i, parent);
			i = parent;
		}
	}

	private static int3 Pop(ref Scratch scratch){
		int3 top = scratch.heap[0];
		int last = scratch.heap.Length-1;
		int i = 0;
		int left, right, smallest;

		scratch.heap[0] = scratch.heap[last];
		scratch.heap.RemoveAtSwapBack(last);

		while(true){
			left = 2*i + 1;
			right = left + 1;
			smallest = i;

			if(left < scratch.heap.Length && Less(scratch.heap[left], scratch.heap[smallest]))
				smallest = left;
			if(right < scratch.heap.Length && Less(scratch.heap[right], scratch.heap[smallest]))
				smallest = right;
			if(smallest == i)
				break;

			Swap(ref scratch, i, smallest);
			i = smallest;
		}

		return top;
	}

	private static bool Less(int3 a, int3 b){
		return a.x < b.x || (a.x == b.x && (a.y < b.y || (a.y == b.y && a.z < b.z)));
	}

	private static void Swap(ref Scratch scratch, int a, int b){
		int3 t = scratch.heap[a];
		scratch.heap[a] = scratch.heap[b];
		scratch.heap[b] = t;
	}

	/*
	Path
	*/

	// Heading towards the lowest terrain around the source. Ties keep the earliest heading from the source's own yaw
	private float StartHeading(float2 pos, in RiverTypeData data, float yaw){
		float best = yaw;
		float bestHeight = float.MaxValue;
		float angle, height;

		for(int i=0; i < START_HEADINGS; i++){
			angle = yaw + i*(2f*math.PI/START_HEADINGS);
			height = Sample(pos + Direction(angle)*data.lookahead).height;

			if(height < bestHeight){
				bestHeight = height;
				best = angle;
			}
		}

		return best;
	}

	private TerrainSample Sample(float2 p){
		return TerrainShape.SampleSurface(p.x, p.y, in this.terrain, this.splines, this.baseNoise, this.erosionNoise, this.peakNoise, this.warpNoise);
	}

	private static float2 Direction(float angle){
		return new float2(math.cos(angle), math.sin(angle));
	}

	private static float Heading(float2 from, float2 to){
		return math.atan2(to.y - from.y, to.x - from.x);
	}
}
