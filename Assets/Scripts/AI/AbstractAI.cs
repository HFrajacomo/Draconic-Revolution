using UnityEngine;
using Unity.Mathematics;

/*
A server entity, driven by its EntityDefinition (see Game Details/Entity_AI.md)
	The definition is shared by every entity of its kind and never changes. Everything an entity owns is the runtime state below
	Tick runs: events → body → perceptions → events → state action → movement → hooks, and then decides if the entity can sleep
	Death (Die): a killable MOB stops thinking and only runs TickDeath: it falls (its death animation, fallSeconds), lies (corpseSeconds),
	sinks into the ground (sinkSeconds) and is removed. Its body still moves while it falls and lies (knockback, gravity). See DeathSettings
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
	// Only used while brainState.dead
	public DeathState deathState;

	// Tick cache
	private Vector3 tickStartPosition;
	private Vector3 tickStartRotation;
	private bool tickStartResting;

	public static readonly ushort LIFESPAN_TIMER = ushort.MaxValue;
	// Wakes a dead entity when its death phase ends (it sleeps while it lies still)
	public static readonly ushort DEATH_TIMER = ushort.MaxValue - 1;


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

		if(this.brainState.dead){
			TickDeath();
			return;
		}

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
		if(this.brainState.dead)
			return ShouldDeathStayAwake();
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
		// The dead don't react to anything
		if(this.markedForDelete || this.brainState.dead)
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
		if(timerIndex == DEATH_TIMER){
			this.entityHandler.registry.Wake(this);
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
	// Where its attacks start (deliveries). The eyes, unless the entity aims from elsewhere (players: their camera). Perceptions use the eyes
	public virtual Vector3 GetAttackOrigin(){return GetEyePosition();}
	// How high its attacks start above the ground it stands on (the range of throws, AD_Projectile.GetLaunchSpeed)
	public virtual float GetThrowHeight(){return GetAttackOrigin().y - this.position.y;}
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

	/*
	Health reached 0 (CombatSystem). Entities that can't die with a death animation are removed at once
		MobAI starts its death instead (StartDeath). PlayerAI drops its inventory and waits to respawn (BeginDeath)
	*/
	public virtual void Die(){
		Despawn();
	}

	/*
	Starts the death of a killable entity: it stops thinking (its action ends, its target and events are dropped)
	and only runs TickDeath from its next tick. Can't be undone
	*/
	protected void StartDeath(){
		DeathSettings settings = this.definition.death;
		long now = this.entityHandler.currentTick;

		if(this.markedForDelete || this.brainState.dead)
			return;
		if(settings == null){
			Despawn();
			return;
		}

		BeginDeath(DeathPhase.FALL, now + settings.fallTicks);
	}

	/*
	What every death shares: the running action ends, the target and events are dropped, and the entity is dead until untilTick
		(when DEATH_TIMER wakes it). From its next tick it only runs TickDeath
	*/
	protected void BeginDeath(DeathPhase phase, long untilTick){
		this.definition.brain.OnDeath(this);
		this.brainState.ClearTarget();
		this.brainState.dead = true;
		this.events.Clear();
		this.bodyState.ClearIntent();

		this.deathState = new DeathState{phase = phase, untilTick = untilTick};
		ScheduleDeathTimer();
		this.entityHandler.registry.Wake(this);
	}

	// Brings a dead entity back (a player respawning). Its brain runs again from its next tick
	protected void EndDeath(){
		this.brainState.dead = false;
		this.events.Clear();
		this.entityHandler.registry.Wake(this);
	}

	/*
	The tick of a dead entity. No brain, perceptions or actions
		FALL and LIE: the body keeps stepping until it rests, so the killing blow still pushes it and it lands if it died in the air
		SINK: it slides down from sinkFrom to sinkTo (no body: it goes through the ground), then it's removed
	*/
	protected virtual void TickDeath(){
		DeathSettings settings = this.definition.death;
		long now = this.entityHandler.currentTick;
		float t;

		if(this.deathState.phase != DeathPhase.SINK){
			if(this.definition.body.IsActive(this))
				this.definition.body.Step(this);

			if(now >= this.deathState.untilTick){
				if(this.deathState.phase == DeathPhase.FALL){
					this.deathState.phase = DeathPhase.LIE;
					this.deathState.untilTick = now + settings.corpseTicks;
					ScheduleDeathTimer();
				}
				else{
					this.deathState.phase = DeathPhase.SINK;
					this.deathState.sinkStartTick = now;
					this.deathState.untilTick = now + settings.sinkTicks;
					this.deathState.sinkFrom = this.position.y;
					this.deathState.sinkTo = this.position.y - settings.sinkDepth;
				}
			}
		}
		else{
			if(now >= this.deathState.untilTick){
				Despawn();
				return;
			}

			t = (float)(now - this.deathState.sinkStartTick) / Mathf.Max(1, settings.sinkTicks);
			this.position.y = Mathf.Lerp(this.deathState.sinkFrom, this.deathState.sinkTo, t);
		}

		if(this.position != this.tickStartPosition || this.rotation != this.tickStartRotation || this.bodyState.resting != this.tickStartResting)
			ApplyMovement();
		if(this.markedForDelete)
			return;

		OnTickEnd();

		this.keepAwake = ShouldStayAwake();
	}

	// A dead entity sleeps while it lies still. DEATH_TIMER wakes it when its phase ends
	private bool ShouldDeathStayAwake(){
		if(this.deathState.phase == DeathPhase.SINK)
			return true;
		if(this.entityHandler.currentTick >= this.deathState.untilTick)
			return true;

		return this.definition.body.IsActive(this);
	}

	private void ScheduleDeathTimer(){
		long tick = System.Math.Max(this.deathState.untilTick, this.entityHandler.currentTick + 1);

		this.entityHandler.timers.Push(new EntityTimer(tick, this.slot, this.incarnation, this.timerVersion, DEATH_TIMER));
	}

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
