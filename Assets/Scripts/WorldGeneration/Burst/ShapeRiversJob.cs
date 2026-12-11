using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

/*
Turns the walked paths of rivers into finished rivers (see the Rivers section of World_Generation.md). Runs one river per index:
	1. Width and depth of every node, from the biome-blended shape there (see RiverNodeShape). The river noise picks the width between the shape's min and max,
	   the erosion spline and the growth along the river scale it, the source taper narrows the first reach (not one that starts in a lake), and the max width
	   caps it. Wider parts are deeper, and the river noise makes the bed uneven
	2. Lakes split the river into reaches (see SimulateRiverPathsJob). Each one ends at its "end level": the level of the lake it flows into, the surface of
	   the river it joins (joinLevels, see WorldGenerator.PlanRiver), or endLevel. The last node of a river that joins another one is at that river's surface,
	   whatever its cap, so it meets the water (see JoinTail).
	   They are shaped from the last one up, since the reach leaving a lake can lower it, which lowers the end of the reach before it. The surface of every node
	   of a reach, the height of its top water voxel:
		- Cap: two blocks under groundMin, the lowest terrain pivot under the node's channel and its rim. Generated columns interpolate the pivots, so they are never
		  below the lowest of their 4 pivots: the banks always rise at least 2 voxels over the water, which holds it even where the liquid simulation raises a step
		  by a block. Ocean pivots count as endLevel+1, the pivots under the water of the lake the reach leaves count as its spill height, and the surface never
		  goes below the end level, so rivers end level with the sea and their lakes
		- From the end up: a node is at most maxDrop per block above the next one, so the river cuts into a cliff top early instead of falling off it.
		  Except at waterfalls: where the terrain under a segment drops at least the shape's fallSlope per block, and the water at its top could stand at least
		  fallHeight over the next node, the top node gets the FALL flag and keeps the cap of its own channel and the node before it (capUp), so the river falls
		  there instead of cutting a trench up the slope. Going up, this places a fall wherever the trench would get deeper than fallHeight: a steep slope becomes
		  cascades, and a cliff one tall fall. The CarveRiversJob turns the segment into a curtain of falling water
		- From the start down: a node is never above the one before it, so rivers only flow downhill. Mountain sources start "startDepth" below their ground,
		  and a reach leaving a lake starts at most at its level. The lake is then lowered to at most lakeMaxOutletDrop over that start, so the step out of it
		  stays small
	3. Head of NORMAL rivers: the first nodes whose water would sit more than sourceSink deeper than 2 blocks under their ground are left out, so the river starts
	   where its water is near the ground instead of in a pit. The rest of the first reach is shaped again from the new head, so the taper starts there.
	   Narrower channels and the same downstream nodes can only raise the caps, so the new head still fits. When the whole first reach would be left out, the
	   river starts at the outlet of its first lake instead, which no river flows into anymore
	4. Mountain sources: SPRING nodes are tunnels while the rock above the water is more than roof + 2 voxels of air, and open from the first node where it isn't,
	   so the tunnel comes out of the hillside through a cave mouth (its vault gets lower as the rock thins and flares at the mouth, see CarveRiversJob.CarveTunnel).
	   GORGE nodes get the gorge's wall slope (and no bank curve) where the canyon is deep, easing into the shape's bank slope and curve as it gets shallower,
	   with a valley wide enough for the walls to reach the top
	5. Waterfalls whose drop ended up under fallHeight, or that touch a tunnel, lose their FALL flag
The nodes left are moved to the start of the river's stride, its count is updated, and so are the nodes its lakes point at
*/
[BurstCompile(FloatPrecision.Standard, FloatMode.Fast)]
public struct ShapeRiversJob : IJobParallelFor{
	public const int NO_JOIN = int.MinValue;				// joinLevels of a river that doesn't flow into another one
	public const float FLAT_BED_POWER = 16f;				// bedPower of a bedFlatness of 1. A flatness of 0 gives 2, a round bowl
	public const float MIN_FALL_HEIGHT = 3f;				// Smallest drop a waterfall can have. A shape's fallHeight under it turns waterfalls off
	private const float PORTAL_AIR = 2f;					// Voxels of air a spring tunnel keeps over its water up to its mouth, where it opens

	private static readonly float RIM = 2f;					// Blocks around the channel whose pivots set groundMin: its 1 block rim, and 1 more for the rounding of positions
	private static readonly float2 DEPTH_NOISE_OFFSET = new float2(91.37f, 37.11f);

	[ReadOnly]
	public NativeArray<RiverSite> sites;
	[ReadOnly]
	public NativeArray<RiverTypeData> types;
	[ReadOnly]
	public NativeArray<RiverPathNode> paths;
	[ReadOnly]
	public NativeArray<RiverNodeShape> shapes;
	[ReadOnly]
	public NativeArray<int> lakeCounts;
	[ReadOnly]
	public NativeArray<int> joinLevels;						// Surface of the river or lake every river flows into at its last node, or NO_JOIN
	[ReadOnly]
	public NativeArray<byte> lakeMask;

	public NativeArray<int> counts;							// Nodes of every river. Lowered when its head is left out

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

	public int stride;
	public int lakeStride;

	[NativeDisableParallelForRestriction]
	public NativeArray<RiverNode> nodes;
	[NativeDisableParallelForRestriction]
	public NativeArray<RiverLake> lakes;					// Lakes of every river, lakeStride per river. Their levels are lowered to their outlets, and their nodes moved with the head

	public void Execute(int index){
		int count = this.counts[index];

		if(count == 0)
			return;

		RiverSite site = this.sites[index];
		RiverTypeData data = this.types[site.type];
		int first = index*this.stride;
		int lakeFirst = index*this.lakeStride;
		int head = 0;
		int firstEnd = ReachEnd(first, 0, count);
		int tailLevel = this.joinLevels[index] != NO_JOIN ? this.joinLevels[index] : data.endLevel;
		int a, b, lake;
		RiverNode node;
		RiverLake entry;
		NativeHashMap<int2, float> pivots = new NativeHashMap<int2, float>(512, Allocator.Temp);
		NativeArray<float> surfaces = new NativeArray<float>(count, Allocator.Temp);
		NativeArray<float> capUp = new NativeArray<float>(count, Allocator.Temp);
		NativeArray<float> own = new NativeArray<float>(count, Allocator.Temp);

		BuildShape(in site, in data, first, 0, count, this.paths[first].lakeOut < 0 ? firstEnd+1 : 0);

		// Every reach after the first, from the last one up
		b = count-1;

		while(b > firstEnd){
			a = b;

			while(a-1 > firstEnd && this.paths[first + a-1].lakeIn < 0)
				a--;

			BuildCaps(in site, in data, first, lakeFirst, a, b, tailLevel, false, surfaces, capUp, own, pivots);
			JoinTail(index, b, count, surfaces);
			LimitDrops(in data, first, a, b, surfaces, capUp, own);
			BuildSurfaces(in site, in data, first, lakeFirst, a, b, tailLevel, false, surfaces);
			b = a-1;
		}

		// The first reach, whose head may be left out
		BuildCaps(in site, in data, first, lakeFirst, 0, firstEnd, tailLevel, true, surfaces, capUp, own, pivots);
		JoinTail(index, firstEnd, count, surfaces);
		LimitDrops(in data, first, 0, firstEnd, surfaces, capUp, own);

		if(site.mode == RiverSourceMode.NORMAL){
			head = FindHead(in data, first, firstEnd, surfaces);

			if(head > 0 && firstEnd - head + 1 >= 2){
				BuildShape(in site, in data, first, head, firstEnd+1, firstEnd+1);
				BuildCaps(in site, in data, first, lakeFirst, head, firstEnd, tailLevel, true, surfaces, capUp, own, pivots);
				JoinTail(index, firstEnd, count, surfaces);
				LimitDrops(in data, first, head, firstEnd, surfaces, capUp, own);
			}
			else if(head > 0){
				head = firstEnd+1;
			}
		}

		if(head <= firstEnd)
			BuildSurfaces(in site, in data, first, lakeFirst, head, firstEnd, tailLevel, true, surfaces);

		// Left out up to the outlet of the first lake, or all of it
		if(count - head < 2)
			head = count;

		BuildMountain(in site, in data, first, head, count);
		ValidateFalls(first, head, count);

		for(int n=head; n < count; n++){
			if(this.paths[first + n].lakeIn >= 0){
				node = this.nodes[first + n];
				node.flags |= RiverNode.REACH_END;
				this.nodes[first + n] = node;
			}
		}

		if(head > 0){
			for(int n=head; n < count; n++)
				this.nodes[first + n - head] = this.nodes[first + n];
		}

		this.counts[index] = count - head;

		// Nodes left out take the lakes' ends with them
		for(int i=0; i < this.lakeCounts[index]; i++){
			lake = lakeFirst + i;
			entry = this.lakes[lake];
			entry.inletNode = entry.inletNode >= head && entry.inletNode < count ? entry.inletNode - head : -1;
			entry.outletNode = entry.outletNode >= head && entry.outletNode < count ? entry.outletNode - head : -1;
			this.lakes[lake] = entry;
		}

		pivots.Dispose();
		surfaces.Dispose();
		capUp.Dispose();
		own.Dispose();
	}

	/*
	A river that joins another one (or its lake) ends level with that water: its last node sits on the other river's middle line, where the pivots are the ground
	the other river was cut into, so its cap can be far over the water there when that river runs in a trench. The drops before it then step down, or fall
	(see LimitDrops), to meet the water instead of ending over it, where the CarveRiversJob would dam it off
	*/
	private void JoinTail(int index, int b, int count, NativeArray<float> surfaces){
		if(b == count-1 && this.joinLevels[index] != NO_JOIN)
			surfaces[b] = this.joinLevels[index];
	}

	// Last node of the reach that starts at a node: the first one flowing into a lake, or the last one
	private int ReachEnd(int first, int a, int count){
		for(int n=a; n < count; n++){
			if(this.paths[first + n].lakeIn >= 0)
				return n;
		}

		return count-1;
	}

	// Shapes the nodes [from, to). Only nodes before taperTo get the source taper
	private void BuildShape(in RiverSite site, in RiverTypeData data, int first, int from, int to, int taperTo){
		RiverNodeShape shape;
		RiverPathNode path;
		float start = this.paths[first + from].distance;
		float phase = 0f;
		float width, width01, depth, depthT, along, progress, taper;

		for(int n=from; n < to; n++){
			shape = this.shapes[first + n];
			path = this.paths[first + n];
			along = path.distance - start;

			// The width noise moves along the river by the frequency of each stretch, so a frequency that changes at a biome border doesn't make the width jump
			if(n > from)
				phase += shape.widthStep * (path.distance - this.paths[first + n-1].distance);

			width01 = math.saturate(TerrainNoise.Perlin2D(phase + site.noiseOffset.y, site.noiseOffset.x, this.riverNoise)*0.75f + 0.5f);
			progress = math.saturate(along / math.max(site.length, 1f));
			taper = n < taperTo && data.sourceTaper > 0f ? math.lerp(data.sourceWidth, 1f, math.smoothstep(0f, data.sourceTaper, along)) : 1f;
			width = math.lerp(shape.widthMin, shape.widthMax, width01) * shape.widthMultiplier * (1f + shape.widthGrowth*progress) * taper;
			width = math.clamp(width, 1f, math.max(shape.widthMax, 1f));

			depthT = shape.widthMax > shape.widthMin ? math.saturate((width - shape.widthMin)/(shape.widthMax - shape.widthMin)) : 0.5f;
			depth = math.lerp(shape.depthMin, shape.depthMax, depthT) + shape.depthNoise*TerrainNoise.Perlin2D(phase*1.7f + DEPTH_NOISE_OFFSET.x, site.noiseOffset.x + DEPTH_NOISE_OFFSET.y, this.riverNoise);
			depth = math.clamp(depth, 1f, math.max(shape.depthMax, 1f));

			this.nodes[first + n] = new RiverNode{
				pos = path.pos,
				halfWidth = width*0.5f,
				shoreWander = math.min(shape.shoreWander, width*0.5f),
				depth = depth,
				bedPower = math.lerp(2f, FLAT_BED_POWER, math.saturate(shape.bedFlatness)),
				bankSlope = shape.bankSlope,
				bankCurve = shape.bankCurve,
				bankHeightMin = shape.bankHeightMin,
				bankHeightMax = shape.bankHeightMax,
				levelShore = shape.levelShore,
				fillSlope = shape.fillSlope,
				valleyWidth = math.min(shape.valleyWidth, ValleyLimit(in data)),
				type = site.type
			};
		}
	}

	/*
	Highest surface every node of the reach [a, b] can have: 2 blocks under the lowest pivot under its channel and rim, and the channels of the nodes next to it.
	capUp leaves the next node out and own keeps only the node's own channel, for the waterfalls (see LimitDrops): the top of a fall can't count the pivots
	at the bottom of the cliff
	*/
	private void BuildCaps(in RiverSite site, in RiverTypeData data, int first, int lakeFirst, int a, int b, int tailLevel, bool source, NativeArray<float> surfaces, NativeArray<float> capUp, NativeArray<float> own, NativeHashMap<int2, float> pivots){
		int startLake = this.paths[first + a].lakeOut;
		int endLevel = EndLevel(first, lakeFirst, b, tailLevel);
		float2 nodeMin, nodeMax, upMin, upMax, boxMin, boxMax, min, max;

		for(int n=a; n <= b; n++){
			NodeBox(in site, first, a, n, source, out nodeMin, out nodeMax);
			upMin = nodeMin;
			upMax = nodeMax;

			if(n > a){
				NodeBox(in site, first, a, n-1, source, out min, out max);
				upMin = math.min(upMin, min);
				upMax = math.max(upMax, max);
			}

			boxMin = upMin;
			boxMax = upMax;

			if(n < b){
				NodeBox(in site, first, a, n+1, source, out min, out max);
				boxMin = math.min(boxMin, min);
				boxMax = math.max(boxMax, max);
			}

			own[n] = Cap(GroundMin(nodeMin, nodeMax, startLake, lakeFirst, in data, pivots), endLevel, in data);
			capUp[n] = Cap(GroundMin(upMin, upMax, startLake, lakeFirst, in data, pivots), endLevel, in data);
			surfaces[n] = Cap(GroundMin(boxMin, boxMax, startLake, lakeFirst, in data, pivots), endLevel, in data);
		}
	}

	// Box of a node's channel and rim, with the shore at its widest. The flooded chamber of a spring is part of the source's channel
	private void NodeBox(in RiverSite site, int first, int a, int k, bool source, out float2 min, out float2 max){
		RiverNode node = this.nodes[first + k];
		float reach = node.halfWidth + node.shoreWander + RIM;

		if(source && k == a && site.mode == RiverSourceMode.SPRING)
			reach = math.max(reach, site.chamberRadius + RIM);

		min = node.pos - reach;
		max = node.pos + reach;
	}

	// Lowest pivot of a box. Every column of the box lies between the pivots at the multiples of 4 around it
	private float GroundMin(float2 boxMin, float2 boxMax, int startLake, int lakeFirst, in RiverTypeData data, NativeHashMap<int2, float> pivots){
		int2 p0 = (int2)math.floor(boxMin/4f)*4;
		int2 p1 = (int2)math.floor(boxMax/4f)*4 + 4;
		float groundMin = float.MaxValue;
		float height;
		int2 p;

		for(int x=p0.x; x <= p1.x; x+=4){
			for(int z=p0.y; z <= p1.y; z+=4){
				p = new int2(x, z);
				height = Pivot(p, in data, pivots);

				// The lake the reach leaves holds its own water
				if(startLake >= 0 && InLake(this.lakes[lakeFirst + startLake], p/4))
					height = math.max(height, this.lakes[lakeFirst + startLake].spill);

				groundMin = math.min(groundMin, height);
			}
		}

		return groundMin;
	}

	// Water at the end level only needs the 1 voxel of bank the seas, lakes and rivers it flows into have
	private static float Cap(float groundMin, int endLevel, in RiverTypeData data){
		int cap = (int)groundMin - 2;

		if(cap < endLevel)
			cap = endLevel;

		return math.min(cap, data.maxSurface);
	}

	/*
	From the end of the reach [a, b] up: a node is at most maxDrop per block above the next one, except at the top of a waterfall. A segment falls when the
	terrain under it drops at least the shape's fallSlope per block and the water at its top could stand at least fallHeight over the next node: the top keeps
	capUp, the cap without the pivots at the bottom of the cliff, and the limit starts over from there
	*/
	private void LimitDrops(in RiverTypeData data, int first, int a, int b, NativeArray<float> surfaces, NativeArray<float> capUp, NativeArray<float> own){
		RiverNodeShape shape;
		RiverNode node;
		float d;

		for(int n=b-1; n >= a; n--){
			node = this.nodes[first + n];
			shape = this.shapes[first + n];
			d = this.paths[first + n+1].distance - this.paths[first + n].distance;
			node.flags = (byte)(node.flags & ~RiverNode.FALL);

			if(shape.fallHeight >= MIN_FALL_HEIGHT && capUp[n] - surfaces[n+1] >= shape.fallHeight && own[n] - own[n+1] >= shape.fallSlope*d){
				node.flags |= RiverNode.FALL;
				surfaces[n] = capUp[n];
			}
			else{
				surfaces[n] = math.min(surfaces[n], surfaces[n+1] + data.maxDrop*d);
			}

			this.nodes[first + n] = node;
		}
	}

	// First node of the first reach whose water is at most sourceSink deeper than 2 blocks under the ground at its middle. firstEnd+1 when there is none
	private int FindHead(in RiverTypeData data, int first, int firstEnd, NativeArray<float> surfaces){
		for(int n=0; n <= firstEnd; n++){
			if((this.paths[first + n].ground - 2f) - surfaces[n] <= data.sourceSink)
				return n;
		}

		return firstEnd+1;
	}

	// Surfaces of the reach [a, b], from its start down. Lowers the lake it leaves to its start
	private void BuildSurfaces(in RiverSite site, in RiverTypeData data, int first, int lakeFirst, int a, int b, int tailLevel, bool source, NativeArray<float> surfaces){
		int startLake = this.paths[first + a].lakeOut;
		float start = surfaces[a];
		RiverNode node;
		RiverLake lake;

		if(source && (site.mode == RiverSourceMode.SPRING || site.mode == RiverSourceMode.GORGE))
			start = math.min(start, math.floor(site.sourceGround - site.startDepth));
		if(startLake >= 0)
			start = math.min(start, this.lakes[lakeFirst + startLake].level);

		start = math.max(start, EndLevel(first, lakeFirst, b, tailLevel));

		// From the start down: never rises
		surfaces[a] = math.min(surfaces[a], start);

		for(int n=a+1; n <= b; n++)
			surfaces[n] = math.min(surfaces[n], surfaces[n-1]);

		for(int n=a; n <= b; n++){
			node = this.nodes[first + n];
			node.surface = surfaces[n];
			this.nodes[first + n] = node;
		}

		if(startLake >= 0){
			lake = this.lakes[lakeFirst + startLake];
			lake.level = math.min(lake.level, (int)math.floor(surfaces[a]) + (int)data.lakeMaxOutletDrop);
			this.lakes[lakeFirst + startLake] = lake;
		}
	}

	// Level the reach ending at node b ends at: its lake's, or for the last reach, the river's it joins or the sea's (tailLevel)
	private int EndLevel(int first, int lakeFirst, int b, int tailLevel){
		int lake = this.paths[first + b].lakeIn;

		return lake >= 0 ? this.lakes[lakeFirst + lake].level : tailLevel;
	}

	// Whether a pivot, in pivot coordinates, is under the lake's water
	private bool InLake(in RiverLake lake, int2 p){
		int2 local = p - lake.boxMin;

		return math.all(local >= 0) && math.all(local < lake.boxSize) && this.lakeMask[lake.dataOffset + local.x*lake.boxSize.y + local.y] != 0;
	}

	// Only mountain sources change here, and their head is never left out
	private void BuildMountain(in RiverSite site, in RiverTypeData data, int first, int head, int count){
		RiverNode node;
		float cut, t;
		bool open = false;

		if(site.mode != RiverSourceMode.SPRING && site.mode != RiverSourceMode.GORGE)
			return;

		for(int n=head; n < count; n++){
			node = nodes[first + n];
			cut = (paths[first + n].ground - 1f) - node.surface;

			if(site.mode == RiverSourceMode.SPRING){
				// Once the tunnel opens, the rest of the river stays open
				if(!open && cut > data.tunnelRoof + PORTAL_AIR){
					node.flags |= RiverNode.TUNNEL;
					node.headroom = site.headroom;

					if(n == 0)
						node.chamberRadius = site.chamberRadius;
				}
				else{
					open = true;
				}
			}
			else{
				t = math.saturate((cut - 2f)/math.max(site.startDepth - 2f, 1f));
				node.bankSlope = math.lerp(node.bankSlope, data.gorgeWallSlope, t);
				node.bankCurve = math.lerp(node.bankCurve, 0f, t);
				node.valleyWidth = math.min(math.max(node.valleyWidth, cut/node.bankSlope + 1f), ValleyLimit(in data));
			}

			nodes[first + n] = node;
		}
	}

	// Waterfalls keep their flag only where the finished surfaces drop at least fallHeight across their segment, out in the open and inside a reach
	private void ValidateFalls(int first, int head, int count){
		RiverNode node, next;

		for(int n=head; n < count; n++){
			node = this.nodes[first + n];

			if((node.flags & RiverNode.FALL) == 0)
				continue;

			if(n+1 < count && this.paths[first + n].lakeIn < 0){
				next = this.nodes[first + n+1];

				if((node.flags & RiverNode.TUNNEL) == 0 && (next.flags & RiverNode.TUNNEL) == 0 && node.surface - next.surface >= math.max(this.shapes[first + n].fallHeight, MIN_FALL_HEIGHT))
					continue;
			}

			node.flags = (byte)(node.flags & ~RiverNode.FALL);
			this.nodes[first + n] = node;
		}
	}

	// Pivot height like the generation job makes it (see GenerateSurfaceChunkJob.GeneratePivots), without plateaus. Ocean pivots count as endLevel+1
	private float Pivot(int2 p, in RiverTypeData data, NativeHashMap<int2, float> pivots){
		float height;

		if(pivots.TryGetValue(p, out height))
			return height;

		height = math.ceil(TerrainShape.SampleSurface(p.x, p.y, in this.terrain, this.splines, this.baseNoise, this.erosionNoise, this.peakNoise, this.warpNoise).height);
		height = math.max(height, data.endLevel + 1f);
		pivots.TryAdd(p, height);

		return height;
	}

	// Widest valley the pad around chunks makes room for (see RiverTypeProfile.FinishReach)
	private static float ValleyLimit(in RiverTypeData data){
		return data.pad - RiverTypeProfile.STATE_MARGIN - 2;
	}
}
