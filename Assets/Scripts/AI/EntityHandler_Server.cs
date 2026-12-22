using System.Collections.Generic;
using UnityEngine;
using Unity.Mathematics;

/*
Owns the server entity simulation and the CharacterSheets of online players
	Entities are stored in the EntityRegistry, ticked by RunEntities (TimeOfDay, at TimeOfDay.tickRate) and woken by timers and events
	Paths are searched off the main thread by the PathScheduler: started at the end of a tick and delivered at the start of the next one
	MOBs far from every player are dormant (UpdateDormancy) and cost nothing until a player comes close
	Hits made during a tick are resolved once, after every awake entity ticked (CombatSystem, see Game Details/Combat.md)
	See Game Details/Entity_AI.md
*/
public class EntityHandler_Server
{
	private ChunkLoader_Server cl;
	public Dictionary<ulong, CharacterSheet> playerSheet;
	public Dictionary<ulong, Dictionary<int, float>> playerAnimatorParameters;

	// Simulation
	public EntityRegistry registry;
	public EntityTimerQueue timers;
	public TerrainReader terrain;
	// Natural spawning. Made on the first tick after the world is initialized, since its regions come from the world seed
	public SpawnScheduler spawner;
	public PathScheduler paths;
	public CombatSystem combat;
	// Projectiles in flight (AD_Projectile). Stepped after the entities, before combat resolves
	public ProjectileSystem projectiles;
	// Debug: admins with SeeHitboxes both, sent the Server's hitboxes at the end of each tick
	public HitboxViewers hitboxes;
	// Ticks simulated since the Server started. Ages and timers count in it
	public long currentTick = 0;

	// Every MOB (for dormancy) and every player
	private List<MobAI> mobs = new List<MobAI>();
	private List<AbstractAI> players = new List<AbstractAI>();
	private int dormantMobs = 0;

	// Ticks between two passes of UpdateDormancy
	private static readonly int DORMANCY_INTERVAL = 20;

	private EntityDefinition dropDefinition;
	private EntityDefinition playerDefinition;

	// Sheets changed in memory that still have to be written to disk
	private HashSet<ulong> dirtySheets;
	private List<ulong> cachedSheetCodes;

	// Cache
	private List<AbstractAI> cachedEntities = new List<AbstractAI>();


	public EntityHandler_Server(){
		this.playerSheet = new Dictionary<ulong, CharacterSheet>();
		this.playerAnimatorParameters = new Dictionary<ulong, Dictionary<int, float>>();
		this.dirtySheets = new HashSet<ulong>();
		this.cachedSheetCodes = new List<ulong>();
		this.registry = new EntityRegistry();
		this.timers = new EntityTimerQueue();
		this.terrain = new TerrainReader(null);
		this.paths = new PathScheduler(this.terrain);
		this.combat = new CombatSystem(this);
		this.projectiles = new ProjectileSystem(this);
		this.hitboxes = new HitboxViewers(this);
	}

	public ChunkLoader_Server GetChunkLoader(){return this.cl;}

	public void SetChunkLoader(ChunkLoader_Server cl){
		this.cl = cl;
		this.projectiles.Clear();
		this.terrain.SetChunkLoader(cl);
		this.spawner = null;
	}

	// Simulation --------------------------------------------

	/*
	Runs one simulation tick: delivers the paths found since the last tick, fires due timers, updates dormancy,
	ticks awake entities, frees the ones that died and starts the path searches asked for in this tick
	*/
	public void RunEntities(){
		EntityTimer timer;
		AbstractAI ai;

		this.currentTick++;
		this.terrain.Invalidate();
		this.paths.Complete();

		while(this.timers.TryPopDue(this.currentTick, out timer)){
			ai = this.registry.Get(timer.slot, timer.incarnation);

			if(ai == null || ai.timerVersion != timer.version)
				continue;

			ai.OnTimer(timer.timerIndex);
		}

		if(this.currentTick % DORMANCY_INTERVAL == 0)
			UpdateDormancy();

		this.registry.TickActive();
		this.projectiles.Step();
		this.combat.Resolve();
		this.registry.Sweep();
		this.hitboxes.Tick(this.currentTick);

		if(this.spawner == null && this.cl != null && this.cl.INITIALIZEDWORLD)
			this.spawner = new SpawnScheduler(this.cl, this);
		if(this.spawner != null)
			this.spawner.Tick();

		this.paths.Dispatch();
	}

	// Stops the path jobs and frees their memory. Called by the Server when it closes
	public void Dispose(){
		this.paths.Dispose();
	}

	/*
	MOBs with an activationRadius stop (dormant) while no player is that close, and wake up when one is
		Dormant MOBs are asleep: they aren't ticked and events don't wake them. Their timers (lifespan) still fire
	*/
	private void UpdateDormancy(){
		MobAI mob;
		float radius, dx, dy, dz;
		bool near;

		this.dormantMobs = 0;

		for(int i=0; i < this.mobs.Count; i++){
			mob = this.mobs[i];
			radius = mob.definition.activationRadius;
			near = radius <= 0f;

			for(int p=0; !near && p < this.players.Count; p++){
				dx = this.players[p].position.x - mob.position.x;
				dy = this.players[p].position.y - mob.position.y;
				dz = this.players[p].position.z - mob.position.z;
				near = dx*dx + dy*dy + dz*dz <= radius*radius;
			}

			if(near && mob.dormant){
				mob.dormant = false;
				this.registry.Wake(mob);
			}
			else if(!near && !mob.dormant){
				mob.dormant = true;
			}

			if(mob.dormant)
				this.dormantMobs++;
		}
	}

	public int GetDormantMobCount(){return this.dormantMobs;}

	public List<MobAI> GetMobs(){return this.mobs;}
	public List<AbstractAI> GetPlayers(){return this.players;}

	// Adds a new entity to the world and starts it. initialAge is in ticks
	private void Spawn(AbstractAI ai, int initialAge){
		this.registry.Add(ai);
		ai.spawnTick = this.currentTick - initialAge;
		ai.timerVersion = 0;
		ai.ScheduleTimers();
		ai.definition.brain.Initialize(ai);
		this.registry.Wake(ai);
	}

	private EntityDefinition GetDropDefinition(){
		if(this.dropDefinition == null)
			this.dropDefinition = EntityLoader.GetDefinition(DroppedItemAI.DEFINITION_NAME);

		return this.dropDefinition;
	}

	private EntityDefinition GetPlayerDefinition(){
		if(this.playerDefinition == null)
			this.playerDefinition = EntityLoader.GetDefinition(PlayerAI.DEFINITION_NAME);

		return this.playerDefinition;
	}

	// Lifespan of dropped items in ticks, used to discard expired items when their chunk is loaded
	public int GetDropLifespanTicks(){
		return GetDropDefinition().lifespanTicks;
	}

	// Chunks ------------------------------------------------

	// Removes every entity of a chunk that isn't a player. Their data was already saved
	public void UnloadChunk(ChunkPos pos){
		this.registry.KillChunk(pos);

		if(this.spawner != null)
			this.spawner.ForgetChunk(pos);
	}

	// Gets all entities of a chunk that are saved with it (players are not). The list is reused by the next call
	public List<AbstractAI> GetEntitiesInChunk(ChunkPos pos){
		this.cachedEntities.Clear();

		for(int t=0; t < EntityRegistry.TYPE_COUNT; t++){
			if(t == (int)EntityType.PLAYER)
				continue;

			AddChunkEntities(pos, (EntityType)t, this.cachedEntities);
		}

		return this.cachedEntities;
	}

	// Gets the living entities of a chunk that clients see through chunk messages (dropped items and MOBs). Players are synchronized on their own
	public void GetNetworkedEntitiesInChunk(ChunkPos pos, List<AbstractAI> output){
		output.Clear();
		AddChunkEntities(pos, EntityType.DROP, output);
		AddChunkEntities(pos, EntityType.MOB, output);
	}

	private void AddChunkEntities(ChunkPos pos, EntityType type, List<AbstractAI> output){
		List<int> slots = this.registry.GetChunkSlots(pos, type);
		AbstractAI ai;

		if(slots == null)
			return;

		for(int i=0; i < slots.Count; i++){
			ai = this.registry.Get(slots[i]);

			if(!ai.markedForDelete)
				output.Add(ai);
		}
	}

	// Makes the entities of a chunk re-check the terrain around them, since a voxel changed in it
	public void SetRefreshVision(ChunkPos pos){
		List<int> slots;

		for(int t=0; t < EntityRegistry.TYPE_COUNT; t++){
			if(t == (int)EntityType.PLAYER)
				continue;

			slots = this.registry.GetChunkSlots(pos, (EntityType)t);

			if(slots == null)
				continue;

			for(int i=0; i < slots.Count; i++)
				this.registry.Get(slots[i]).SetRefreshVision();
		}
	}

	public bool Contains(EntityType type, ulong code){
		return this.registry.Contains(new EntityKey(type, code));
	}

	// Players -----------------------------------------------

	// Places a player, creating its entity the first time. Players change chunk right away
	public void SetPlayerPosition(ulong code, float3 pos, float3 dir){
		AbstractAI ai;
		Vector3 eulerDirection = new Vector3(dir.x, dir.y, dir.z);

		if(this.registry.TryGet(new EntityKey(EntityType.PLAYER, code), out ai)){
			ai.SetTransform(new Vector3(pos.x, pos.y, pos.z), eulerDirection);
			return;
		}

		PlayerAI player = new PlayerAI(GetPlayerDefinition(), pos, dir, code, this, this.cl);

		Spawn(player, 0);
		this.players.Add(player);
	}

	// The entity of a connected player, or null
	public PlayerAI FindPlayer(ulong code){
		AbstractAI ai;

		if(this.registry.TryGet(new EntityKey(EntityType.PLAYER, code), out ai))
			return ai as PlayerAI;

		return null;
	}

	// Whether the player is connected and dead (waiting to respawn)
	public bool IsPlayerDead(ulong code){
		PlayerAI player = FindPlayer(code);

		return player != null && player.IsDead();
	}

	// Dead players come back at the world spawn with full bars, without telling their clients. Used when the Server closes
	public void RespawnDeadPlayers(){
		PlayerAI player;

		for(int i=0; i < this.players.Count; i++){
			player = this.players[i] as PlayerAI;

			if(player != null && player.IsDead())
				player.Respawn(false);
		}
	}

	// Removes the entity of a player that left. The CharacterSheet is handled by RemoveSheet
	public void RemovePlayer(ulong code){
		AbstractAI ai;

		if(this.registry.TryGet(new EntityKey(EntityType.PLAYER, code), out ai)){
			ai.Discard();
			this.players.Remove(ai);
		}

		this.playerAnimatorParameters.Remove(code);
	}

	// Dropped items -----------------------------------------

	// Issued by a player dropping an item. The new item is spawned for the clients that have its chunk
	public ulong AddItem(float3 pos, float3 rot, float3 move, ushort itemCode, byte amount, ulong playerCode, ChunkLoader_Server cl){
		return AddDrop(pos, rot, move, new ItemStack(itemCode, amount), playerCode, 0, true);
	}

	// Issued from EntityFileHandler. age is in ticks. Clients receive it when they receive its chunk
	public ulong AddItem(float3 pos, Item item, byte amount, byte state, int age, ChunkLoader_Server cl){
		ulong code = AddDrop(pos, new float3(0,0,0), new float3(0,0,0), new ItemStack(item, amount), ulong.MaxValue, age, false);
		AbstractAI ai;

		if(this.registry.TryGet(new EntityKey(EntityType.DROP, code), out ai))
			ai.LoadState(state);

		return code;
	}

	// Issued from blocks being broken and containers. The new item is spawned for the clients that have its chunk
	public ulong AddItem(float3 pos, float3 move, Item item, byte amount, ChunkLoader_Server cl){
		return AddDrop(pos, new float3(0,0,0), move, new ItemStack(item, amount), ulong.MaxValue, 0, true);
	}

	private ulong AddDrop(float3 pos, float3 rot, float3 move, ItemStack its, ulong playerCode, int age, bool broadcast){
		ulong code = this.registry.AllocateCode(EntityType.DROP);
		DroppedItemAI ai = new DroppedItemAI(GetDropDefinition(), pos, rot, move, code, its, playerCode, this, this.cl);

		Spawn(ai, age);

		if(broadcast)
			this.cl.server.BroadcastEntitySpawn(ai);

		return code;
	}

	// MOBs ---------------------------------------------------

	/*
	Adds a MOB of a definition. pos is its feet and yaw its facing in degrees. age is in ticks
		broadcast spawns it in the clients that have its chunk. MOBs loaded with their chunk reach clients with the chunk instead
		bars are the current bars of a saved MOB. Without them it starts with full bars
	*/
	public MobAI SpawnMob(EntityDefinition definition, float3 pos, float yaw, int age, bool broadcast, MonsterBars? bars = null){
		if(definition.type != EntityType.MOB)
			throw new System.ArgumentException("[EntityHandler_Server] " + definition.name + " isn't a MOB");

		ulong code = this.registry.AllocateCode(EntityType.MOB);
		MobAI ai = new MobAI(definition, pos, yaw, code, this, this.cl);

		if(bars.HasValue)
			ai.GetMonsterSheet().LoadBars(bars.Value);

		Spawn(ai, age);
		ai.MarkSpawnSent();

		ai.mobIndex = this.mobs.Count;
		this.mobs.Add(ai);

		if(broadcast)
			this.cl.server.BroadcastEntitySpawn(ai);

		return ai;
	}

	// Called by MobAI.OnRemoved when it leaves the world
	public void RemoveMob(MobAI ai){
		int index = ai.mobIndex;
		int last = this.mobs.Count - 1;

		if(index < 0 || index > last || this.mobs[index] != ai)
			return;

		this.mobs[index] = this.mobs[last];
		this.mobs[index].mobIndex = index;
		this.mobs.RemoveAt(last);
		ai.mobIndex = -1;
	}

	// Character Sheets --------------------------------------

	// Retrieves the CharacterSheet, keeping it in memory
	public CharacterSheet GetSheet(ulong code){
		if(!ContainsSheet(code)){
			AddPlayerSheet(code, this.cl.characterFileHandler.LoadCharacterSheet(code));
		}

		return this.playerSheet[code];
	}

	// Retrieves a CharacterSheet without keeping it in memory if it isn't already. Returns null if the character doesn't exist
	public CharacterSheet FindSheet(ulong code){
		CharacterSheet sheet;

		if(this.playerSheet.TryGetValue(code, out sheet))
			return sheet;

		return this.cl.characterFileHandler.LoadCharacterSheet(code);
	}

	// Checks if EntityHandler has the player sheet loaded
	public bool ContainsSheet(ulong code){
		return this.playerSheet.ContainsKey(code);
	}

	// Replaces a sheet kept in memory
	public void ReplaceSheet(ulong code, CharacterSheet sheet){
		this.playerSheet[code] = sheet;
		MarkSheetDirty(code);
	}

	// Sheets are written to disk periodically (FlushSheets) and when they leave memory, instead of on every change
	public void MarkSheetDirty(ulong code){
		if(this.playerSheet.ContainsKey(code))
			this.dirtySheets.Add(code);
	}

	// Writes a changed sheet to disk
	public void FlushSheet(ulong code){
		CharacterSheet sheet;

		if(!this.dirtySheets.Remove(code))
			return;

		if(this.playerSheet.TryGetValue(code, out sheet) && sheet != null)
			this.cl.characterFileHandler.SaveCharacterSheet(code, sheet);
	}

	// Writes every changed sheet to disk
	public void FlushSheets(){
		if(this.dirtySheets.Count == 0 || this.cl == null || this.cl.characterFileHandler == null)
			return;

		this.cachedSheetCodes.Clear();
		this.cachedSheetCodes.AddRange(this.dirtySheets);

		for(int i=0; i < this.cachedSheetCodes.Count; i++)
			FlushSheet(this.cachedSheetCodes[i]);
	}

	// Creates a Player Sheet reference
	public void AddPlayerSheet(ulong code, CharacterSheet sheet){
		if(!this.playerSheet.ContainsKey(code)){
			this.playerSheet.Add(code, sheet);
		}
	}

	// Only removes the CharacterSheet of an entity (only supports players for now). Called on user disconnect
	public void RemoveSheet(ulong code){
		FlushSheet(code);
		this.playerSheet.Remove(code);
	}

	// Change character's BattleStyle
	public void ChangeBattleStyle(ulong code, int style){
		this.playerSheet[code].SetBattleStyleCode(style);
	}

	// Add an animator parameter information. Parameters are identified by Animator.StringToHash
	public void AddParameterValue(ulong code, int parameterHash, float val){
		Dictionary<int, float> parameters;

		if(!this.playerAnimatorParameters.TryGetValue(code, out parameters)){
			parameters = new Dictionary<int, float>();
			this.playerAnimatorParameters.Add(code, parameters);
		}

		parameters[parameterHash] = val;
	}

	// Get method for Dict of Parameters. Returns null if the player has none
	public Dictionary<int, float> GetParameterValues(ulong code){
		Dictionary<int, float> parameters;

		if(this.playerAnimatorParameters.TryGetValue(code, out parameters))
			return parameters;
		return null;
	}
}
