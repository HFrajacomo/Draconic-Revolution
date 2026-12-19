using System;
using System.Collections.Generic;
using Unity.Mathematics;

/*
Natural spawning on the Server, ticked by EntityHandler_Server after the entities
	Active cells are the spawn cells at most playerRadiusCells from the cell of a player (on the player's layer) with a chunk that some
	client has loaded, rebuilt once per second. Far loaded chunks (big render distances) never spawn
	Each category earns attempts at attemptsPerCellPerMinute for each active cell of a layer that has tables of the category,
	and at most maxAttemptsPerTick attempts run in a tick, taken from the categories in turn
	An attempt picks an active cell and a loaded chunk in it, stops if the category is at its cap there, picks a column and the table
	of its region (blended near borders), a rule by weight, checks the rule's cap, looks for a spot that fits its placement,
	keeps away from players, tests the conditions and spawns the group around the spot
	Nothing here allocates per attempt: the context, lists and random are reused
	See Game Details/Entity_Spawning.md
*/
public class SpawnScheduler{
	private ChunkLoader_Server cl;
	private EntityHandler_Server handler;
	private TerrainReader terrain;
	private SpawningConfig config;
	private SpawnRegions regions;
	private SpawnLight light;
	private SpawnContext context;
	private System.Random random;

	// Active cells by key, and the lists of each layer
	private Dictionary<long, SpawnCell> cells = new Dictionary<long, SpawnCell>();
	private List<SpawnCell>[] layerCells;
	private Stack<SpawnCell> cellPool = new Stack<SpawnCell>();
	private List<long> staleCells = new List<long>();
	private int rebuildVersion = 0;

	// Whether a layer has tables of a category (attempts aren't earned where nothing can spawn)
	private bool[,] layerHasTables;
	private float[] owedAttempts;
	private int nextCategory = 0;
	private int ticksToRebuild = 0;

	// Attempts and spawns of the last STATS_SECONDS seconds, per category (SpawnInfo)
	private int[,] attemptStats;
	private int[,] spawnStats;
	private int statsBucket = 0;

	private static readonly int LAYER_COUNT = Chunk.chunkMaxY + 1;
	private static readonly int REBUILD_TICKS = TimeOfDay.tickRate;
	public static readonly int STATS_SECONDS = 60;
	// Ground spots are searched down from a random height, at most this far
	private static readonly int GROUND_SEARCH = 16;
	// AIR spots can be this far above the highest voxel of their column
	private static readonly int AIR_ABOVE_TOP = 16;
	// Group members look for a spot this far above and below the first MOB of the group
	private static readonly int GROUP_SEARCH_UP = 2;
	private static readonly int GROUP_SEARCH_DOWN = 4;
	private static readonly int GROUP_TRIES_PER_MEMBER = 3;


	public SpawnScheduler(ChunkLoader_Server cl, EntityHandler_Server handler){
		this.cl = cl;
		this.handler = handler;
		this.terrain = handler.terrain;
		this.config = SpawnLoader.GetConfig();
		this.regions = new SpawnRegions(this.config, SpawnLoader.GetTables(), cl.worldSeed);
		this.light = new SpawnLight(cl);
		this.context = new SpawnContext(this.light);
		this.random = new System.Random(cl.worldSeed ^ Environment.TickCount);
		this.layerCells = new List<SpawnCell>[LAYER_COUNT];
		this.layerHasTables = new bool[LAYER_COUNT, SpawningConfig.CATEGORY_COUNT];
		this.owedAttempts = new float[SpawningConfig.CATEGORY_COUNT];
		this.attemptStats = new int[SpawningConfig.CATEGORY_COUNT, STATS_SECONDS];
		this.spawnStats = new int[SpawningConfig.CATEGORY_COUNT, STATS_SECONDS];

		for(int l=0; l < LAYER_COUNT; l++)
			this.layerCells[l] = new List<SpawnCell>();

		foreach(SpawnTable table in SpawnLoader.GetTables()){
			if(!table.IsEmpty())
				this.layerHasTables[(int)table.layerType, (int)table.categoryType] = true;
		}
	}

	public SpawnRegions GetRegions(){return this.regions;}
	public SpawnLight GetLight(){return this.light;}
	public SpawningConfig GetConfig(){return this.config;}
	public int GetActiveCells(){return this.cells.Count;}

	public void ForgetChunk(ChunkPos pos){
		this.light.ForgetChunk(pos);
	}

	public void Tick(){
		SpawnCategoryDef def;
		int budget = this.config.maxAttemptsPerTick;
		int category, idle;

		if(this.ticksToRebuild <= 0){
			RebuildCells();
			AdvanceStats();
			this.ticksToRebuild = REBUILD_TICKS;
		}

		this.ticksToRebuild--;

		for(int c=0; c < SpawningConfig.CATEGORY_COUNT; c++){
			def = this.config.byCategory[c];

			if(def == null || def.capPerCell == 0)
				continue;

			this.owedAttempts[c] += CountSpawnableCells((SpawnCategory)c) * def.attemptsPerCellPerMinute / (60f * TimeOfDay.tickRate);

			if(this.owedAttempts[c] > budget)
				this.owedAttempts[c] = budget;
		}

		idle = 0;

		while(budget > 0 && idle < SpawningConfig.CATEGORY_COUNT){
			category = this.nextCategory;
			this.nextCategory = (this.nextCategory + 1) % SpawningConfig.CATEGORY_COUNT;

			if(this.owedAttempts[category] < 1f){
				idle++;
				continue;
			}

			idle = 0;
			this.owedAttempts[category] -= 1f;
			budget--;
			this.attemptStats[category, this.statsBucket]++;
			this.spawnStats[category, this.statsBucket] += Attempt((SpawnCategory)category);
		}
	}

	// MOBs of a category in a cell, and of one definition (-1: none)
	public int CountInCell(ChunkDepthID layer, int cellX, int cellZ, SpawnCategory category, int definitionID, out int ofDefinition){
		List<int> slots;
		AbstractAI ai;
		int count = 0;
		int chunkX = cellX * this.config.cellChunks;
		int chunkZ = cellZ * this.config.cellChunks;

		ofDefinition = 0;

		for(int x=0; x < this.config.cellChunks; x++){
			for(int z=0; z < this.config.cellChunks; z++){
				slots = this.handler.registry.GetChunkSlots(new ChunkPos(chunkX + x, chunkZ + z, (int)layer), EntityType.MOB);

				if(slots == null)
					continue;

				for(int i=0; i < slots.Count; i++){
					ai = this.handler.registry.Get(slots[i]);

					if(ai == null || ai.markedForDelete || !ai.definition.hasSpawnCategory || ai.definition.spawnCategoryType != category)
						continue;

					count++;

					if(ai.definition.id == definitionID)
						ofDefinition++;
				}
			}
		}

		return count;
	}

	// Attempts and spawns of a category over the last STATS_SECONDS seconds
	public void GetStats(SpawnCategory category, out int attempts, out int spawns){
		attempts = 0;
		spawns = 0;

		for(int i=0; i < STATS_SECONDS; i++){
			attempts += this.attemptStats[(int)category, i];
			spawns += this.spawnStats[(int)category, i];
		}
	}

	public int GetCellChunks(){return this.config.cellChunks;}

	// One spawn attempt. Returns how many MOBs spawned
	private int Attempt(SpawnCategory category){
		SpawnCategoryDef def = this.config.Get(category);
		SpawnCell cell = PickCell(category);
		SpawnTable table;
		SpawnRule rule;
		ChunkPos chunkPos;
		Chunk chunk;
		int inCell, ofRule, x, z, top, feetY, groupSize, spawned;
		ushort ground;

		if(cell == null || cell.chunks.Count == 0)
			return 0;

		inCell = CountInCell(cell.layer, cell.cellX, cell.cellZ, category, -1, out ofRule);

		if(inCell >= def.capPerCell)
			return 0;

		chunkPos = cell.chunks[this.random.Next(cell.chunks.Count)];

		if(!this.cl.TryGetChunk(chunkPos, out chunk))
			return 0;

		x = chunkPos.x * Chunk.chunkWidth + this.random.Next(Chunk.chunkWidth);
		z = chunkPos.z * Chunk.chunkWidth + this.random.Next(Chunk.chunkWidth);
		table = this.regions.GetBlendedTable(cell.layer, category, x, z, this.random);

		if(table == null)
			return 0;

		rule = table.PickRule(this.random);

		if(rule == null)
			return 0;

		if(rule.capPerCell > 0){
			CountInCell(cell.layer, cell.cellX, cell.cellZ, category, rule.definition.id, out ofRule);

			if(ofRule >= rule.capPerCell)
				return 0;
		}

		if(rule.placementType == SpawnPlacement.SURFACE){
			if(!FindSurfaceSpot(rule, chunk, chunkPos, x, z, out feetY, out ground))
				return 0;
		}
		else{
			top = FindColumnTop(chunk, x - chunkPos.x * Chunk.chunkWidth, z - chunkPos.z * Chunk.chunkWidth);

			if(top < 0)
				return 0;
			if(!FindSpot(rule, (int)cell.layer, x, z, top, out feetY, out ground))
				return 0;
		}
		if(!TestSpot(rule, x, feetY, z, chunk, ground))
			return 0;

		groupSize = this.random.Next(rule.groupMin, rule.groupMax + 1);
		groupSize = Math.Min(groupSize, def.capPerCell - inCell);

		if(rule.capPerCell > 0)
			groupSize = Math.Min(groupSize, rule.capPerCell - ofRule);

		Spawn(rule, x, feetY, z);
		spawned = 1;

		for(int i=1; i < groupSize; i++){
			if(SpawnMember(rule, x, feetY, z))
				spawned++;
		}

		return spawned;
	}

	// A group member: a random spot within groupRadius of the first MOB, near its height, that passes the rule too
	private bool SpawnMember(SpawnRule rule, int leaderX, int leaderY, int leaderZ){
		ChunkPos chunkPos;
		Chunk chunk;
		double angle, radius;
		int x, z, feetY;
		ushort ground;

		for(int t=0; t < GROUP_TRIES_PER_MEMBER; t++){
			angle = this.random.NextDouble() * Math.PI * 2.0;
			radius = Math.Sqrt(this.random.NextDouble()) * this.config.groupRadius;
			x = leaderX + (int)Math.Round(Math.Cos(angle) * radius);
			z = leaderZ + (int)Math.Round(Math.Sin(angle) * radius);

			if(!FindNearSpot(rule, x, leaderY, z, out feetY, out ground))
				continue;
			if(!this.terrain.TryGetChunkAt(x, feetY, z, out chunk, out chunkPos))
				continue;
			if(!TestSpot(rule, x, feetY, z, chunk, ground))
				continue;

			Spawn(rule, x, feetY, z);
			return true;
		}

		return false;
	}

	// Away from players, and the rule's conditions pass
	private bool TestSpot(SpawnRule rule, int x, int y, int z, Chunk chunk, ushort ground){
		List<AbstractAI> players = this.handler.GetPlayers();
		float minDistance = this.config.minPlayerDistance;
		float dx, dy, dz;

		for(int i=0; i < players.Count; i++){
			dx = players[i].position.x - x;
			dy = players[i].position.y - y;
			dz = players[i].position.z - z;

			if(dx*dx + dy*dy + dz*dz < minDistance*minDistance)
				return false;
		}

		this.context.Set(x, y, z, chunk, ground, rule.placementType, this.cl.time.hours * 60 + this.cl.time.minutes);
		return rule.Test(this.context);
	}

	// Feet near the middle of the voxel, with a random offset that keeps the hitbox clear of the voxels around it
	private void Spawn(SpawnRule rule, int x, int y, int z){
		EntityDefinition definition = rule.definition;
		float jitter = Math.Max(0f, 0.5f - Math.Max(definition.hitbox.x, definition.hitbox.z) * 0.5f - 0.01f);
		float offsetX = (float)(this.random.NextDouble() * 2.0 - 1.0) * jitter;
		float offsetZ = (float)(this.random.NextDouble() * 2.0 - 1.0) * jitter;
		float yaw = (float)(this.random.NextDouble() * 360.0);

		this.handler.SpawnMob(definition, new float3(x + offsetX, y - 0.5f + 0.001f, z + offsetZ), yaw, 0, true);
	}

	/*
	A spot for the rule in a column, as the voxel the feet are in
		GROUND: from a random height up to one above the column's top, down at most GROUND_SEARCH, the first solid voxel with room above
		AIR: a random height up to AIR_ABOVE_TOP over the top, with room for the body and nothing solid right under it
		LIQUID: from a random height up to the top, down at most GROUND_SEARCH, the first spot where the whole body is in liquid
		A top level Height condition of the rule limits the heights
		SURFACE spots don't search: they use FindSurfaceSpot
	*/
	private bool FindSpot(SpawnRule rule, int layer, int x, int z, int top, out int feetY, out ushort ground){
		int layerBase = layer * Chunk.chunkDepth;
		int highest = rule.placementType == SpawnPlacement.AIR ? top + AIR_ABOVE_TOP : top + 1;
		int maxY = Math.Min(rule.maxLayerY, Math.Min(highest, Chunk.chunkDepth - 1));
		int minY = rule.minLayerY;
		int start;

		feetY = 0;
		ground = 0;

		if(maxY < minY)
			return false;

		start = layerBase + this.random.Next(minY, maxY + 1);

		if(rule.placementType == SpawnPlacement.AIR){
			if(!IsAirSpot(x, start, z, rule.bodyCells))
				return false;

			feetY = start;
			return true;
		}

		for(int y=start; y >= Math.Max(layerBase + minY, start - GROUND_SEARCH); y--){
			if(IsSpot(rule, x, y, z, out ground)){
				feetY = y;
				return true;
			}
		}

		return false;
	}

	/*
	A SURFACE spot: the feet right above the highest opaque solid voxel of the column (the top of the terrain), with room for the body
		Leaves (not solid) and see-through solids (glass, ice) are skipped as ground, so a column under a tree gives the ground under it,
		and IsSpot then fails if the leaves leave no room. Water over the ground fails too (the body would be in liquid)
	*/
	private bool FindSurfaceSpot(SpawnRule rule, Chunk chunk, ChunkPos chunkPos, int x, int z, out int feetY, out ushort ground){
		int groundY = FindGroundTop(chunk, x - chunkPos.x * Chunk.chunkWidth, z - chunkPos.z * Chunk.chunkWidth);

		feetY = 0;
		ground = 0;

		if(groundY < 0 || groundY + 1 < rule.minLayerY || groundY + 1 > rule.maxLayerY)
			return false;

		feetY = chunkPos.y * Chunk.chunkDepth + groundY + 1;
		return IsSpot(rule, x, feetY, z, out ground);
	}

	// A spot for a group member, around the height of the first MOB
	private bool FindNearSpot(SpawnRule rule, int x, int leaderY, int z, out int feetY, out ushort ground){
		Chunk chunk;
		ChunkPos chunkPos;

		if(rule.placementType == SpawnPlacement.SURFACE){
			ground = 0;
			feetY = 0;

			if(!this.terrain.TryGetChunkAt(x, leaderY, z, out chunk, out chunkPos))
				return false;
			if(!FindSurfaceSpot(rule, chunk, chunkPos, x, z, out feetY, out ground))
				return false;

			return feetY <= leaderY + GROUP_SEARCH_UP && feetY >= leaderY - GROUP_SEARCH_DOWN;
		}

		for(int y=leaderY + GROUP_SEARCH_UP; y >= leaderY - GROUP_SEARCH_DOWN; y--){
			if(rule.placementType == SpawnPlacement.AIR){
				ground = 0;

				if(IsAirSpot(x, y, z, rule.bodyCells)){
					feetY = y;
					return true;
				}
			}
			else if(IsSpot(rule, x, y, z, out ground)){
				feetY = y;
				return true;
			}
		}

		feetY = 0;
		ground = 0;
		return false;
	}

	private bool IsSpot(SpawnRule rule, int x, int y, int z, out ushort ground){
		ushort block;

		ground = 0;

		if(rule.placementType == SpawnPlacement.LIQUID){
			for(int k=0; k < rule.bodyCells; k++){
				if(!this.terrain.TryGetBlock(x, y + k, z, out block) || !NavTables.IsLiquid(block))
					return false;
			}

			return true;
		}

		if(!this.terrain.TryGetBlock(x, y - 1, z, out ground) || !NavTables.IsSolid(ground))
			return false;

		return IsFree(x, y, z, rule.bodyCells);
	}

	private bool IsAirSpot(int x, int y, int z, int bodyCells){
		ushort below;

		if(!this.terrain.TryGetBlock(x, y - 1, z, out below) || NavTables.IsSolid(below))
			return false;

		return IsFree(x, y, z, bodyCells);
	}

	// No solid nor liquid voxel, and loaded
	private bool IsFree(int x, int y, int z, int cells){
		ushort block;

		for(int k=0; k < cells; k++){
			if(!this.terrain.TryGetBlock(x, y + k, z, out block) || NavTables.IsSolid(block) || NavTables.IsLiquid(block))
				return false;
		}

		return true;
	}

	// Highest voxel of a column that is solid or liquid, as a height inside the layer. -1 if the column is empty
	private static int FindColumnTop(Chunk chunk, int localX, int localZ){
		ushort[] data = chunk.data.GetData();
		int columnBase = localX * Chunk.chunkWidth * Chunk.chunkDepth + localZ;
		ushort code;

		for(int y=Chunk.chunkDepth - 1; y >= 0; y--){
			code = data[columnBase + y * Chunk.chunkWidth];

			if(code != 0 && (NavTables.IsSolid(code) || NavTables.IsLiquid(code)))
				return y;
		}

		return -1;
	}

	// Highest voxel of a column that is solid and opaque (the ground SURFACE spots stand on), as a height inside the layer. -1 if there's none
	private static int FindGroundTop(Chunk chunk, int localX, int localZ){
		ushort[] data = chunk.data.GetData();
		int columnBase = localX * Chunk.chunkWidth * Chunk.chunkDepth + localZ;
		ushort code;

		for(int y=Chunk.chunkDepth - 1; y >= 0; y--){
			code = data[columnBase + y * Chunk.chunkWidth];

			if(NavTables.IsSolid(code) && NavTables.IsOpaque(code))
				return y;
		}

		return -1;
	}

	// A random active cell of a layer that has tables of the category
	private SpawnCell PickCell(SpawnCategory category){
		int total = CountSpawnableCells(category);
		int index;

		if(total == 0)
			return null;

		index = this.random.Next(total);

		for(int l=0; l < LAYER_COUNT; l++){
			if(!this.layerHasTables[l, (int)category])
				continue;
			if(index < this.layerCells[l].Count)
				return this.layerCells[l][index];

			index -= this.layerCells[l].Count;
		}

		return null;
	}

	private int CountSpawnableCells(SpawnCategory category){
		int total = 0;

		for(int l=0; l < LAYER_COUNT; l++){
			if(this.layerHasTables[l, (int)category])
				total += this.layerCells[l].Count;
		}

		return total;
	}

	/*
	The cells at most playerRadiusCells from each player's cell (a square of cells, on the player's layer) that have a chunk a client
	has loaded, and those chunks. Players close together share cells, which are only filled once per rebuild
	*/
	private void RebuildCells(){
		List<AbstractAI> players = this.handler.GetPlayers();
		int radius = this.config.playerRadiusCells;
		int layer, centerX, centerZ;

		this.rebuildVersion++;

		for(int i=0; i < players.Count; i++){
			if(players[i] == null || players[i].markedForDelete)
				continue;

			layer = TerrainReader.FloorDiv((int)Math.Floor(players[i].position.y + 0.5f), Chunk.chunkDepth);

			if(layer < 0 || layer >= LAYER_COUNT)
				continue;

			centerX = TerrainReader.FloorDiv(TerrainReader.FloorDiv((int)Math.Floor(players[i].position.x + 0.5f), Chunk.chunkWidth), this.config.cellChunks);
			centerZ = TerrainReader.FloorDiv(TerrainReader.FloorDiv((int)Math.Floor(players[i].position.z + 0.5f), Chunk.chunkWidth), this.config.cellChunks);

			for(int cellX=centerX - radius; cellX <= centerX + radius; cellX++){
				for(int cellZ=centerZ - radius; cellZ <= centerZ + radius; cellZ++)
					ActivateCell((ChunkDepthID)layer, cellX, cellZ);
			}
		}

		this.staleCells.Clear();

		foreach(KeyValuePair<long, SpawnCell> entry in this.cells){
			if(entry.Value.version != this.rebuildVersion)
				this.staleCells.Add(entry.Key);
		}

		foreach(long stale in this.staleCells){
			this.cellPool.Push(this.cells[stale]);
			this.cells.Remove(stale);
		}

		for(int l=0; l < LAYER_COUNT; l++)
			this.layerCells[l].Clear();

		foreach(SpawnCell active in this.cells.Values)
			this.layerCells[(int)active.layer].Add(active);
	}

	// Fills a cell with its loaded chunks and marks it active. Cells with no loaded chunk stay inactive
	private void ActivateCell(ChunkDepthID layer, int cellX, int cellZ){
		long key = SpawnCell.Key(layer, cellX, cellZ);
		int size = this.config.cellChunks;
		HashSet<ulong> clients;
		SpawnCell cell;
		ChunkPos pos;
		bool isNew = false;

		if(this.cells.TryGetValue(key, out cell)){
			if(cell.version == this.rebuildVersion)
				return;

			cell.chunks.Clear();
		}
		else{
			cell = this.cellPool.Count > 0 ? this.cellPool.Pop() : new SpawnCell();
			cell.Set(layer, cellX, cellZ);
			isNew = true;
		}

		for(int x=0; x < size; x++){
			for(int z=0; z < size; z++){
				pos = new ChunkPos(cellX * size + x, cellZ * size + z, (int)layer);

				if(this.cl.loadedChunks.TryGetValue(pos, out clients) && clients != null && clients.Count > 0)
					cell.chunks.Add(pos);
			}
		}

		// An old cell left with no chunk keeps its old version, so the rebuild drops it as stale
		if(cell.chunks.Count == 0){
			if(isNew)
				this.cellPool.Push(cell);

			return;
		}

		cell.version = this.rebuildVersion;

		if(isNew)
			this.cells.Add(key, cell);
	}

	private void AdvanceStats(){
		this.statsBucket = (this.statsBucket + 1) % STATS_SECONDS;

		for(int c=0; c < SpawningConfig.CATEGORY_COUNT; c++){
			this.attemptStats[c, this.statsBucket] = 0;
			this.spawnStats[c, this.statsBucket] = 0;
		}
	}
}
