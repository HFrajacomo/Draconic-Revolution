using UnityEngine;
using Unity.Mathematics;

/*
A server entity, driven by its EntityDefinition (see Game Details/Entity_AI.md)
	The definition is shared by every entity of its kind and never changes. Everything an entity owns is the runtime state below
	Tick runs: events → body → perceptions → events → state action → movement → hooks, and then decides if the entity can sleep
	Subclasses only add the data of their kind (an ItemStack, an inventory) and react to the hooks
*/
public abstract class AbstractAI
{
	// References
	protected EntityHandler_Server entityHandler;
	protected ChunkLoader_Server cl;
	public EntityDefinition definition;

	// Identity
	public ulong entityCode;
	public EntityType type;

	// Transform
	public Vector3 position;
	public Vector3 rotation;
	protected CastCoord coords;
	private Vector3 coordsPosition;

	// Registry bookkeeping. Only EntityRegistry changes these
	public int slot = -1;
	public uint incarnation;
	public ChunkPos chunkPos;
	public int chunkIndex;
	public bool isActive;
	public bool keepAwake;
	public bool markedForDelete = false;
	// Far from every player (EntityHandler_Server.UpdateDormancy): it sleeps and can't be woken until a player comes close. Timers still fire
	public bool dormant;

	// Combat. invulnerable: takes no damage at all, set at runtime (God command, spawn protection). See TargetResolver
	public bool invulnerable;
	// Tick each attack (by its code) can be used again, allocated by the first attack
	private long[] attackReadyTicks;

	// Age, in ticks of EntityHandler_Server.currentTick. timerVersion discards timers of a previous age
	public long spawnTick;
	public uint timerVersion;

	// Runtime state of the definition's components
	public EntityEventQueue events;
	public BodyState bodyState;
	public BrainState brainState;
	public ActionContext actionContext;

	// Tick cache
	private Vector3 tickStartPosition;
	private Vector3 tickStartRotation;
	private bool tickStartResting;

	public static readonly ushort LIFESPAN_TIMER = ushort.MaxValue;


	protected void Construct(EntityDefinition definition, EntityType t, ulong code, EntityHandler_Server handler, ChunkLoader_Server cl){
		this.definition = definition;
		this.type = t;
		this.entityCode = code;
		this.entityHandler = handler;
		this.cl = cl;
	}

	public EntityHandler_Server GetHandler(){return this.entityHandler;}
	public ChunkLoader_Server GetChunkLoader(){return this.cl;}

	public void Tick(){
		AIBrain brain = this.definition.brain;
		uint perceptionMask;

		this.tickStartPosition = this.position;
		this.tickStartRotation = this.rotation;
		this.tickStartResting = this.bodyState.resting;

		// Events posted since the last tick (by other entities, timers or block changes)
		brain.ProcessEvents(this);
		if(this.markedForDelete)
			return;

		if(brain.IsBodyEnabled(this))
			this.definition.body.Step(this);

		perceptionMask = brain.GetPerceptionMask(this);

		if(perceptionMask != 0)
			Perceive(perceptionMask);

		// Events of the body and perceptions
		brain.ProcessEvents(this);
		if(this.markedForDelete)
			return;

		brain.TickAction(this);
		if(this.markedForDelete)
			return;

		if(this.position != this.tickStartPosition || this.rotation != this.tickStartRotation || this.bodyState.resting != this.tickStartResting)
			ApplyMovement();
		// Moving can remove it (a MOB that fell out of the world)
		if(this.markedForDelete)
			return;

		OnTickEnd();

		this.keepAwake = ShouldStayAwake();
	}

	// An entity sleeps when nothing would happen in its next tick
	public bool ShouldStayAwake(){
		if(this.dormant)
			return false;
		if(this.events.Count > 0)
			return true;

		AIBrain brain = this.definition.brain;

		if(brain.HasActiveWork(this))
			return true;
		if(brain.IsBodyEnabled(this) && this.definition.body.IsActive(this))
			return true;

		return false;
	}

	// Adds an event and wakes the entity
	public void PostEvent(EntityEvent e){
		if(this.markedForDelete)
			return;

		this.events.Push(e);
		this.entityHandler.registry.Wake(this);
	}

	// Makes the body re-check the terrain around it (a block changed in its chunk)
	public void SetRefreshVision(){
		this.bodyState.refresh = true;
		this.entityHandler.registry.Wake(this);
	}

	public void OnTimer(ushort timerIndex){
		if(timerIndex == LIFESPAN_TIMER){
			Despawn();
			return;
		}

		PostEvent(new EntityEvent(EntityEventType.TIMER, timerIndex));
	}

	// Removes the entity from the world and from every client
	public virtual void Despawn(){
		if(this.markedForDelete)
			return;

		this.cl.server.SendEntityDelete(this.type, this.entityCode, this.chunkPos);
		this.entityHandler.registry.Kill(this);
	}

	// Removes the entity without telling clients
	public void Discard(){
		this.entityHandler.registry.Kill(this);
	}

	// Age ---------------------------------------------------

	public int GetAge(){
		return (int)(this.entityHandler.currentTick - this.spawnTick);
	}

	// Sets the age, rescheduling the lifespan and every age timer
	public void SetAge(int age){
		this.spawnTick = this.entityHandler.currentTick - age;
		this.timerVersion++;
		ScheduleTimers();
	}

	/*
	Schedules the lifespan and the age timers of the definition from spawnTick
		An expired lifespan fires in the next tick. Age timers that were already passed don't fire
	*/
	public void ScheduleTimers(){
		EntityTimerQueue timers = this.entityHandler.timers;
		long now = this.entityHandler.currentTick;
		long tick;

		if(this.definition.lifespanTicks > 0){
			tick = this.spawnTick + this.definition.lifespanTicks;

			if(tick <= now)
				tick = now + 1;

			timers.Push(new EntityTimer(tick, this.slot, this.incarnation, this.timerVersion, LIFESPAN_TIMER));
		}

		for(int i=0; i < this.definition.ageTimerTicks.Length; i++){
			tick = this.spawnTick + this.definition.ageTimerTicks[i];

			if(tick <= now)
				continue;

			timers.Push(new EntityTimer(tick, this.slot, this.incarnation, this.timerVersion, (ushort)i));
		}
	}

	// Transform ---------------------------------------------

	// Used in the constructor of every child, before the entity is added to the registry
	protected void SetInitialPosition(float3 pos, float3 rot){
		this.position = new Vector3(pos.x, pos.y, pos.z);
		this.rotation = new Vector3(rot.x, rot.y, rot.z);
		RefreshCoords();
	}

	// Sets the transform from outside the simulation (players). The entity changes chunk right away
	public void SetTransform(Vector3 pos, Vector3 rot){
		this.position = pos;
		this.rotation = rot;
		RefreshCoords();

		if(this.slot >= 0)
			this.entityHandler.registry.UpdateChunk(this, this.coords.GetChunkPos());
	}

	// Recalculates the voxel coordinates of the position, if it moved since the last time
	public void RefreshCoords(){
		if(this.coordsPosition == this.position && this.coords.active)
			return;

		this.coords = new CastCoord(this.position);
		this.coordsPosition = this.position;
	}

	public CastCoord GetCoords(){
		RefreshCoords();
		return this.coords;
	}

	public Vector3 GetPosition(){return this.position;}
	public Vector3 GetRotation(){return this.rotation;}
	public Vector3 GetEyePosition(){return this.position + this.definition.eyeOffset;}
	// Middle of the hitbox. Positions are at the feet of walking entities and players
	public Vector3 GetCenterPosition(){return new Vector3(this.position.x, this.position.y + this.definition.hitbox.y * 0.5f, this.position.z);}
	public ChunkPos GetChunkPos(){return this.coords.GetChunkPos();}
	public EntityKey GetKey(){return new EntityKey(this.type, this.entityCode);}
	public EntityID GetID(){return new EntityID(this.type, this.coords.GetChunkPos(), this.entityCode);}

	private void ApplyMovement(){
		ChunkPos previous = this.chunkPos;

		RefreshCoords();
		this.entityHandler.registry.UpdateChunk(this, this.coords.GetChunkPos());

		OnMoved(previous);
	}

	private void Perceive(uint mask){
		PerceptionProfile[] perception = this.definition.perception;

		for(int i=0; i < perception.Length; i++){
			if((mask & (1u << i)) == 0)
				continue;

			perception[i].Scan(this, i);
		}
	}

	// Hooks -------------------------------------------------

	// The entity moved (or started/stopped resting) during its tick. previousChunk is where it was before
	protected virtual void OnMoved(ChunkPos previousChunk){}

	// Last step of every tick
	protected virtual void OnTickEnd(){}

	// The entity left the world (despawned, discarded or unloaded with its chunk). Called once, by EntityRegistry.Kill
	public virtual void OnRemoved(){}

	/*
	Sends its health and poise to the clients that show them (health bars), if they changed since the last time
		Returns false when a change was held back (poise alone changes at most every BAR_POISE_TICKS ticks): call it again on a later tick
		CombatSystem calls it for every entity whose bars changed, awake or asleep
	*/
	public virtual bool SendBars(long tick){return true;}

	// Stats -------------------------------------------------

	// Stats of the entity: a CharacterSheet for players, a MonsterSheet for MOBs. Null for entities without stats (dropped items)
	public virtual CreatureSheet GetSheet(){return null;}

	// Combat ------------------------------------------------

	public bool IsDead(){return this.brainState.dead;}

	// Whether the attack's cooldown passed for this entity
	public bool IsAttackReady(AttackDefinition attack){
		if(this.attackReadyTicks == null || attack.code >= this.attackReadyTicks.Length)
			return true;

		return this.entityHandler.currentTick >= this.attackReadyTicks[attack.code];
	}

	// Ticks left before the attack can be used again (0 when ready)
	public long GetAttackCooldownLeft(AttackDefinition attack){
		if(this.attackReadyTicks == null || attack.code >= this.attackReadyTicks.Length)
			return 0;

		return System.Math.Max(0L, this.attackReadyTicks[attack.code] - this.entityHandler.currentTick);
	}

	// The attack can't be used again for this many ticks
	public void StartAttackCooldown(AttackDefinition attack, int ticks){
		if(ticks <= 0)
			return;

		if(this.attackReadyTicks == null || this.attackReadyTicks.Length < AttackLoader.GetCount())
			this.attackReadyTicks = new long[AttackLoader.GetCount()];

		this.attackReadyTicks[attack.code] = this.entityHandler.currentTick + ticks;
	}

	// Network -----------------------------------------------

	// Message that spawns the entity in clients. False if clients don't show this kind of entity
	public virtual bool TryBuildSpawnMessage(out NetMessage message){
		message = default(NetMessage);
		return false;
	}

	// Persistence -------------------------------------------

	public virtual byte GetState(){return 0;}
	public virtual void LoadState(byte state){}
}
