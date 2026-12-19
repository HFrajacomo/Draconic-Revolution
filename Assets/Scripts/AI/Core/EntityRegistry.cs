using System.Collections.Generic;

/*
Storage of every server entity
	Entities live in slots of a flat array. Each one is also listed in the ChunkEntities of the chunk it's in, and is found by its EntityKey
	Chunk changes are applied right away (UpdateChunk), since ticking walks the active lists and never the chunk lists
	Only awake entities are in the active lists. Entities that have nothing to do sleep and cost nothing until woken (see AbstractAI.ShouldStayAwake)
	Killed entities leave the lookup and their chunk at once, but their slot (and code) is only freed by Sweep, so references to them stay valid until the end of the tick
*/
public class EntityRegistry{
	// Amount of values in EntityType
	public static readonly int TYPE_COUNT = 6;
	// Players tick first: picking items up relies on it
	private static readonly EntityType[] TICK_ORDER = {EntityType.PLAYER, EntityType.NPC, EntityType.MOB, EntityType.OBJECT, EntityType.DROP};

	private AbstractAI[] slots = new AbstractAI[256];
	private uint[] slotIncarnations = new uint[256];
	private int highWater = 0;
	private Stack<int> freeSlots = new Stack<int>();
	private Dictionary<EntityKey, int> lookup = new Dictionary<EntityKey, int>();
	private Dictionary<ChunkPos, ChunkEntities> chunks = new Dictionary<ChunkPos, ChunkEntities>();
	private Stack<ChunkEntities> chunkPool = new Stack<ChunkEntities>();
	private List<int>[] active = new List<int>[TYPE_COUNT];
	private List<int> pendingFree = new List<int>();
	private int[] typeCounts = new int[TYPE_COUNT];

	// Entity codes of the types the Server numbers itself. Players use their account ID
	private AvailabilityQueue[] codes = new AvailabilityQueue[TYPE_COUNT];


	public EntityRegistry(){
		for(int i=0; i < TYPE_COUNT; i++)
			this.active[i] = new List<int>();

		this.codes[(int)EntityType.NPC] = new AvailabilityQueue();
		this.codes[(int)EntityType.MOB] = new AvailabilityQueue();
		this.codes[(int)EntityType.OBJECT] = new AvailabilityQueue();
		this.codes[(int)EntityType.DROP] = new AvailabilityQueue();
	}

	public int Count{get{return this.lookup.Count;}}

	public int ActiveCount(EntityType type){return this.active[(int)type].Count;}

	// Living entities of a type
	public int CountOf(EntityType type){return this.typeCounts[(int)type];}

	public ulong AllocateCode(EntityType type){
		return this.codes[(int)type].Pop();
	}

	// Places an entity in a free slot and in its chunk. Its code must already be set
	public void Add(AbstractAI ai){
		int slot;

		if(this.freeSlots.Count > 0){
			slot = this.freeSlots.Pop();
		}
		else{
			if(this.highWater == this.slots.Length){
				System.Array.Resize(ref this.slots, this.slots.Length * 2);
				System.Array.Resize(ref this.slotIncarnations, this.slotIncarnations.Length * 2);
			}

			slot = this.highWater;
			this.highWater++;
		}

		this.slotIncarnations[slot]++;
		this.slots[slot] = ai;
		ai.slot = slot;
		ai.incarnation = this.slotIncarnations[slot];
		ai.isActive = false;
		ai.keepAwake = false;

		this.lookup.Add(new EntityKey(ai.type, ai.entityCode), slot);
		this.typeCounts[(int)ai.type]++;
		AddToChunk(ai, ai.GetChunkPos());
	}

	public AbstractAI Get(int slot){
		return this.slots[slot];
	}

	// Gets a slot's entity only if it's still the given incarnation and alive
	public AbstractAI Get(int slot, uint incarnation){
		if(slot < 0 || slot >= this.highWater)
			return null;

		AbstractAI ai = this.slots[slot];

		if(ai == null || ai.incarnation != incarnation || ai.markedForDelete)
			return null;

		return ai;
	}

	public bool TryGet(EntityKey key, out AbstractAI ai){
		int slot;

		if(this.lookup.TryGetValue(key, out slot)){
			ai = this.slots[slot];
			return true;
		}

		ai = null;
		return false;
	}

	public bool Contains(EntityKey key){
		return this.lookup.ContainsKey(key);
	}

	// Moves an entity to the lists of another chunk
	public void UpdateChunk(AbstractAI ai, ChunkPos newPos){
		if(ai.markedForDelete || ai.chunkPos == newPos)
			return;

		RemoveFromChunk(ai);
		AddToChunk(ai, newPos);
	}

	// Takes an entity out of the world. Its slot is freed by Sweep
	public void Kill(AbstractAI ai){
		if(ai.markedForDelete)
			return;

		ai.markedForDelete = true;
		this.lookup.Remove(new EntityKey(ai.type, ai.entityCode));
		this.typeCounts[(int)ai.type]--;
		RemoveFromChunk(ai);
		this.pendingFree.Add(ai.slot);
		ai.OnRemoved();
	}

	// Puts an entity in the active list of its type, so it ticks from the next pass over that list. Dormant entities stay asleep
	public void Wake(AbstractAI ai){
		if(ai.markedForDelete || ai.slot < 0 || ai.dormant)
			return;

		ai.keepAwake = true;

		if(ai.isActive)
			return;

		ai.isActive = true;
		this.active[(int)ai.type].Add(ai.slot);
	}

	/*
	Ticks every awake entity, type by type
		Entities added to a list during its pass run from the next tick on
		After each pass, entities that died or fell asleep leave the list, keeping the order of the rest
	*/
	public void TickActive(){
		List<int> list;
		AbstractAI ai;
		int count, write;

		for(int t=0; t < TICK_ORDER.Length; t++){
			list = this.active[(int)TICK_ORDER[t]];
			count = list.Count;

			for(int i=0; i < count; i++){
				ai = this.slots[list[i]];

				if(ai.markedForDelete)
					continue;

				ai.Tick();
			}

			write = 0;

			for(int i=0; i < list.Count; i++){
				ai = this.slots[list[i]];

				if(ai.markedForDelete || !ai.keepAwake){
					ai.isActive = false;
					continue;
				}

				list[write] = list[i];
				write++;
			}

			list.RemoveRange(write, list.Count - write);
		}
	}

	// Frees the slots and codes of killed entities that already left their active list
	public void Sweep(){
		AbstractAI ai;
		AvailabilityQueue queue;
		int write = 0;

		for(int i=0; i < this.pendingFree.Count; i++){
			ai = this.slots[this.pendingFree[i]];

			if(ai.isActive){
				this.pendingFree[write] = this.pendingFree[i];
				write++;
				continue;
			}

			queue = this.codes[(int)ai.type];

			if(queue != null)
				queue.Add(ai.entityCode);

			this.slots[ai.slot] = null;
			this.freeSlots.Push(ai.slot);
			ai.slot = -1;
		}

		this.pendingFree.RemoveRange(write, this.pendingFree.Count - write);
	}

	// Returns the slots of a type in a chunk, or null if there are none. The list must not be changed
	public List<int> GetChunkSlots(ChunkPos pos, EntityType type){
		ChunkEntities entities;

		if(this.chunks.TryGetValue(pos, out entities))
			return entities.Get(type);

		return null;
	}

	// Kills every entity of a chunk that isn't a player, without telling clients. Used when the chunk is unloaded (its entities were saved)
	public void KillChunk(ChunkPos pos){
		ChunkEntities entities;
		List<int> list;

		if(!this.chunks.TryGetValue(pos, out entities))
			return;

		for(int t=0; t < TYPE_COUNT; t++){
			if(t == (int)EntityType.PLAYER)
				continue;

			list = entities.Get((EntityType)t);

			if(list == null)
				continue;

			// Kill() removes the entity from this list (swap-remove from the end is safe backwards)
			for(int i=list.Count-1; i >= 0; i--){
				if(i >= list.Count)
					continue;

				Kill(this.slots[list[i]]);
			}
		}
	}

	private void AddToChunk(AbstractAI ai, ChunkPos pos){
		ChunkEntities entities;
		List<int> list;

		if(!this.chunks.TryGetValue(pos, out entities)){
			entities = this.chunkPool.Count > 0 ? this.chunkPool.Pop() : new ChunkEntities();
			this.chunks.Add(pos, entities);
		}

		list = entities.GetOrCreate(ai.type);
		ai.chunkPos = pos;
		ai.chunkIndex = list.Count;
		list.Add(ai.slot);
		entities.total++;
	}

	private void RemoveFromChunk(AbstractAI ai){
		ChunkEntities entities;

		if(!this.chunks.TryGetValue(ai.chunkPos, out entities))
			return;

		List<int> list = entities.Get(ai.type);
		int last = list.Count - 1;
		int movedSlot = list[last];

		list[ai.chunkIndex] = movedSlot;
		this.slots[movedSlot].chunkIndex = ai.chunkIndex;
		list.RemoveAt(last);
		entities.total--;

		if(entities.total == 0){
			this.chunks.Remove(ai.chunkPos);
			this.chunkPool.Push(entities);
		}
	}
}
