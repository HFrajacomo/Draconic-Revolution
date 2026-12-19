using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

/*
A* over a snapshot of the voxels around an entity (see PathScheduler and Game Details/Entity_AI.md)
	Cells are indexed (x*size.y + y)*size.z + z, in window coordinates. A cell is where the lowest voxel of the body would be
	Standable cell: agentHeight free voxels (not solid, liquid nor avoided) for the agentWidth² footprint, over solid ground
	With enterLiquids, liquids are free voxels too, and a cell is standable with no liquid right above it (deeper, the body floats up), over
	solid ground (wading) or, when the cell is liquid, over more liquid (swimming at the surface). Steps with the body in a liquid cost liquidCost more
	Moves, given by the movement capabilities of the definition:
		Walk: the 8 neighbours on the same level. Diagonals need both cells beside them free, so corners are never cut
		Jump: up to jumpHeight levels onto the 4 straight neighbours, with headroom above the start
		Fall: down to fallHeight levels onto the 4 straight neighbours, never into liquids (unless enterLiquids)
	Costs: 1 straight, √2 diagonal, extra for jumps and falls, and more next to avoided blocks
	Slow voxels (VoxelMoveEffects path costs) multiply the step: moving onto a cell costs base × (1 + SlowPenalty), where the penalty is the
	extra cost of the ground under it plus that of each different voxel the body takes (in the footprint's first column). Never below base
	g, parent and stamp are never cleared: stamp[i] == generation means seen and generation+1 means closed, so a new search only raises generation
	The open set is a binary heap that may hold old copies of a node, skipped when popped (lazy deletion)
	Out of nodes or with a clamped goal, it returns the path to the reached node closest to the goal

	result: [0] status (0 failed, 1 reaches the goal, 2 only gets closer), [1] waypoints written to output, [2] nodes expanded
*/
[BurstCompile]
public struct FindPathJob : IJob{
	[ReadOnly] public NativeArray<ushort> snapshot;
	[ReadOnly] public NativeArray<byte> flags;
	[ReadOnly] public NativeArray<float2> moveCosts;
	public NativeArray<float> g;
	public NativeArray<int> parent;
	public NativeArray<int> stamp;
	public NativeArray<int> heapNode;
	public NativeArray<float> heapCost;
	public NativeArray<int> chain;
	public NativeArray<int3> output;
	public NativeArray<int> result;

	public int3 size;
	public int3 start;
	public int3 goal;
	public bool goalClamped;
	public int agentWidth;
	public int agentHeight;
	public bool enterLiquids;
	public float liquidCost;
	public int jumpHeight;
	public int fallHeight;
	public int maxNodes;
	public int generation;

	private int heapCount;
	private int3 goalCell;

	private const byte SOLID = 1;
	private const byte LIQUID = 2;
	private const byte BLOCKS_SWIMMER = 1 | 16; // SOLID | AVOID
	private const byte BLOCKS_BODY = 1 | 2 | 16; // SOLID | LIQUID | AVOID
	private const byte AVOID = 16;
	private const float DIAGONAL = 1.41421356f;
	private const float JUMP_COST = 0.5f;
	private const float FALL_COST = 0.5f;
	private const float AVOID_COST = 3f;


	public void Execute(){
		int3 startCell;
		int startIndex, goalIndex, node, bestNode, expanded = 0;
		float bestH, h;
		bool found = false;

		this.heapCount = 0;
		this.result[0] = 0;
		this.result[1] = 0;
		this.result[2] = 0;

		if(!SnapStart(this.start, out startCell))
			return;
		if(!SnapGoal(this.goal, out this.goalCell))
			return;

		startIndex = Index(startCell);
		goalIndex = Index(this.goalCell);

		this.g[startIndex] = 0f;
		this.parent[startIndex] = -1;
		this.stamp[startIndex] = this.generation;
		Push(startIndex, Heuristic(startCell));

		bestNode = startIndex;
		bestH = Heuristic(startCell);

		while(this.heapCount > 0 && expanded < this.maxNodes){
			node = Pop();

			if(this.stamp[node] == this.generation + 1)
				continue;

			this.stamp[node] = this.generation + 1;
			expanded++;

			if(node == goalIndex){
				found = true;
				bestNode = node;
				break;
			}

			int3 cell = Decode(node);
			h = Heuristic(cell);

			if(h < bestH){
				bestH = h;
				bestNode = node;
			}

			Expand(node, cell);
		}

		this.result[2] = expanded;

		if(!found && bestNode == startIndex)
			return;

		bool truncated = WritePath(bestNode, startIndex);

		// Already at the goal: an empty path that reaches it
		if(this.result[1] == 0)
			this.result[0] = found ? 1 : 0;
		else
			this.result[0] = found && !this.goalClamped && !truncated ? 1 : 2;
	}

	private void Expand(int node, int3 cell){
		int x = cell.x;
		int y = cell.y;
		int z = cell.z;
		int dx, dz, nx, nz;
		bool diagonal;

		for(int d=0; d < 8; d++){
			GetDirection(d, out dx, out dz);
			diagonal = dx != 0 && dz != 0;
			nx = x + dx;
			nz = z + dz;

			// Walk
			if(IsStandable(nx, y, nz)){
				if(diagonal && (!IsBodyFree(x + dx, y, z) || !IsBodyFree(x, y, z + dz)))
					continue;

				Relax(node, nx, y, nz, (diagonal ? DIAGONAL : 1f) * (1f + SlowPenalty(nx, y, nz)) + AvoidPenalty(nx, y, nz));
				continue;
			}

			if(diagonal)
				continue;

			// Jump onto the lowest ledge it can stand on
			bool jumped = false;

			for(int k=1; k <= this.jumpHeight; k++){
				if(!IsBodyFree(x, y + k, z))
					break;

				if(IsStandable(nx, y + k, nz)){
					Relax(node, nx, y + k, nz, 1f + SlowPenalty(nx, y + k, nz) + JUMP_COST * (k + 1) + AvoidPenalty(nx, y + k, nz));
					jumped = true;
					break;
				}
			}

			if(jumped || this.fallHeight <= 0)
				continue;

			// Fall into the first ground below the edge, if it's shallow enough
			if(!IsBodyFree(nx, y, nz))
				continue;

			for(int k=1; k <= this.fallHeight; k++){
				if(!IsPassable(nx, y - k, nz))
					break;

				if(IsStandable(nx, y - k, nz)){
					Relax(node, nx, y - k, nz, 1f + SlowPenalty(nx, y - k, nz) + FALL_COST * k + AvoidPenalty(nx, y - k, nz));
					break;
				}
			}
		}
	}

	private void Relax(int from, int x, int y, int z, float cost){
		int to = Index(x, y, z);
		float next = this.g[from] + cost;
		int seen = this.stamp[to];

		if(seen == this.generation + 1)
			return;
		if(seen == this.generation && next >= this.g[to])
			return;

		this.g[to] = next;
		this.parent[to] = from;
		this.stamp[to] = this.generation;
		Push(to, next + Heuristic(new int3(x, y, z)));
	}

	// Octile distance sideways plus a cheaper vertical part
	private float Heuristic(int3 cell){
		int3 d = math.abs(cell - this.goalCell);
		int high = math.max(d.x, d.z);
		int low = math.min(d.x, d.z);

		return high + (DIAGONAL - 1f) * low + 0.5f * d.y;
	}

	/*
	Writes the waypoints from the start (excluded) to end, dropping the ones in the middle of straight runs
		A path longer than the output keeps its first waypoints, and returns true: the entity asks for the rest when it gets there
		chain holds maxNodes + 1 entries, so a path (never longer than the expanded nodes) always fits
	*/
	private bool WritePath(int end, int startIndex){
		int length = 0;
		int node = end;
		int written = 0;
		int3 current, stepIn, stepOut;

		while(node != -1 && length < this.chain.Length){
			this.chain[length] = node;
			length++;

			if(node == startIndex)
				break;

			node = this.parent[node];
		}

		// chain goes from end to start: walk it backwards
		for(int i=length-2; i >= 0; i--){
			current = Decode(this.chain[i]);

			if(i > 0){
				stepIn = current - Decode(this.chain[i+1]);
				stepOut = Decode(this.chain[i-1]) - current;

				if(math.all(stepIn == stepOut))
					continue;
			}

			if(written == this.output.Length){
				this.result[1] = written;
				return true;
			}

			this.output[written] = current;
			written++;
		}

		this.result[1] = written;
		return false;
	}

	// The entity may be a little off the ground (falling, jumping, on an edge): the nearest standable cell around it is used
	private bool SnapStart(int3 cell, out int3 snapped){
		for(int dy=0; dy >= -3; dy--){
			if(IsStandable(cell.x, cell.y + dy, cell.z)){
				snapped = new int3(cell.x, cell.y + dy, cell.z);
				return true;
			}
		}

		for(int dy=1; dy >= -3; dy--){
			for(int dx=-1; dx <= 1; dx++){
				for(int dz=-1; dz <= 1; dz++){
					if(IsStandable(cell.x + dx, cell.y + dy, cell.z + dz)){
						snapped = new int3(cell.x + dx, cell.y + dy, cell.z + dz);
						return true;
					}
				}
			}
		}

		snapped = cell;
		return false;
	}

	// The nearest standable cell within 2 cells of the goal, or else the standable cell of its column nearest in height
	private bool SnapGoal(int3 cell, out int3 snapped){
		int bestDistance = int.MaxValue;
		int distance;

		snapped = cell;

		for(int dx=-2; dx <= 2; dx++){
			for(int dy=-2; dy <= 2; dy++){
				for(int dz=-2; dz <= 2; dz++){
					distance = dx*dx + dy*dy + dz*dz;

					if(distance >= bestDistance)
						continue;
					if(!IsStandable(cell.x + dx, cell.y + dy, cell.z + dz))
						continue;

					bestDistance = distance;
					snapped = new int3(cell.x + dx, cell.y + dy, cell.z + dz);
				}
			}
		}

		if(bestDistance != int.MaxValue)
			return true;

		for(int dy=1; dy < this.size.y; dy++){
			if(IsStandable(cell.x, cell.y - dy, cell.z)){
				snapped = new int3(cell.x, cell.y - dy, cell.z);
				return true;
			}
			if(IsStandable(cell.x, cell.y + dy, cell.z)){
				snapped = new int3(cell.x, cell.y + dy, cell.z);
				return true;
			}
		}

		return false;
	}

	private bool IsStandable(int x, int y, int z){
		if(!IsBodyFree(x, y, z))
			return false;
		if(!this.enterLiquids)
			return IsSolid(x, y - 1, z);

		// Deeper than this, the body would float up to the surface
		if(IsLiquid(x, y + 1, z))
			return false;

		return IsSolid(x, y - 1, z) || (IsLiquid(x, y, z) && IsLiquid(x, y - 1, z));
	}

	// The footprint is centered on the cell: widths 1 and 2 use offsets 0 and 0..1
	private bool IsBodyFree(int x, int y, int z){
		int low = -(this.agentWidth - 1) / 2;
		int high = this.agentWidth / 2;

		for(int fx=low; fx <= high; fx++){
			for(int fz=low; fz <= high; fz++){
				for(int k=0; k < this.agentHeight; k++){
					if(!IsPassable(x + fx, y + k, z + fz))
						return false;
				}
			}
		}

		return true;
	}

	private bool IsPassable(int x, int y, int z){
		if(!InBounds(x, y, z))
			return false;

		return (this.flags[this.snapshot[Index(x, y, z)]] & (this.enterLiquids ? BLOCKS_SWIMMER : BLOCKS_BODY)) == 0;
	}

	private bool IsLiquid(int x, int y, int z){
		if(!InBounds(x, y, z))
			return false;

		return (this.flags[this.snapshot[Index(x, y, z)]] & LIQUID) != 0;
	}

	private bool IsSolid(int x, int y, int z){
		if(!InBounds(x, y, z))
			return false;

		return (this.flags[this.snapshot[Index(x, y, z)]] & SOLID) != 0;
	}

	private float AvoidPenalty(int x, int y, int z){
		if(IsAvoided(x+1, y, z) || IsAvoided(x-1, y, z) || IsAvoided(x, y, z+1) || IsAvoided(x, y, z-1) ||
			IsAvoided(x+1, y-1, z) || IsAvoided(x-1, y-1, z) || IsAvoided(x, y-1, z+1) || IsAvoided(x, y-1, z-1))
			return AVOID_COST;

		return 0f;
	}

	// Extra share of a step onto a cell: the ground voxel's cost plus each different voxel of the body's first column, plus liquidCost in liquids
	private float SlowPenalty(int x, int y, int z){
		float penalty = 0f;
		ushort code, last = 0;
		bool inLiquid = false;

		if(InBounds(x, y - 1, z))
			penalty += this.moveCosts[this.snapshot[Index(x, y - 1, z)]].x;

		for(int k=0; k < this.agentHeight; k++){
			if(!InBounds(x, y + k, z))
				break;

			code = this.snapshot[Index(x, y + k, z)];

			if(k == 0 || code != last)
				penalty += this.moveCosts[code].y;

			inLiquid |= (this.flags[code] & LIQUID) != 0;
			last = code;
		}

		if(inLiquid)
			penalty += this.liquidCost;

		return penalty;
	}

	private bool IsAvoided(int x, int y, int z){
		if(!InBounds(x, y, z))
			return false;

		return (this.flags[this.snapshot[Index(x, y, z)]] & AVOID) != 0;
	}

	private bool InBounds(int x, int y, int z){
		return x >= 0 && y >= 0 && z >= 0 && x < this.size.x && y < this.size.y && z < this.size.z;
	}

	private int Index(int x, int y, int z){
		return (x * this.size.y + y) * this.size.z + z;
	}

	private int Index(int3 cell){
		return Index(cell.x, cell.y, cell.z);
	}

	private int3 Decode(int index){
		int z = index % this.size.z;
		int rest = index / this.size.z;
		int y = rest % this.size.y;
		int x = rest / this.size.y;

		return new int3(x, y, z);
	}

	// Straight directions first: 0-3 straight, 4-7 diagonal
	private static void GetDirection(int d, out int dx, out int dz){
		switch(d){
			case 0: dx = 1; dz = 0; return;
			case 1: dx = -1; dz = 0; return;
			case 2: dx = 0; dz = 1; return;
			case 3: dx = 0; dz = -1; return;
			case 4: dx = 1; dz = 1; return;
			case 5: dx = 1; dz = -1; return;
			case 6: dx = -1; dz = 1; return;
			default: dx = -1; dz = -1; return;
		}
	}

	// Binary heap ---------------------------------------------

	private void Push(int node, float cost){
		int i = this.heapCount;
		int up;

		if(i >= this.heapNode.Length)
			return;

		this.heapCount++;

		while(i > 0){
			up = (i - 1) >> 1;

			if(this.heapCost[up] <= cost)
				break;

			this.heapNode[i] = this.heapNode[up];
			this.heapCost[i] = this.heapCost[up];
			i = up;
		}

		this.heapNode[i] = node;
		this.heapCost[i] = cost;
	}

	private int Pop(){
		int top = this.heapNode[0];
		int last;
		float lastCost;
		int i = 0;
		int child;

		this.heapCount--;

		if(this.heapCount == 0)
			return top;

		last = this.heapNode[this.heapCount];
		lastCost = this.heapCost[this.heapCount];

		while(true){
			child = 2*i + 1;

			if(child >= this.heapCount)
				break;
			if(child + 1 < this.heapCount && this.heapCost[child + 1] < this.heapCost[child])
				child++;
			if(this.heapCost[child] >= lastCost)
				break;

			this.heapNode[i] = this.heapNode[child];
			this.heapCost[i] = this.heapCost[child];
			i = child;
		}

		this.heapNode[i] = last;
		this.heapCost[i] = lastCost;
		return top;
	}
}
