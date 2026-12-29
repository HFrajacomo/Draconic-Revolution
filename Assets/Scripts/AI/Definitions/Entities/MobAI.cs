using UnityEngine;
using Unity.Mathematics;

/*
A monster. Generic for every MOB definition: its body, perceptions and behaviour all come from its JSON (see Resources/Entities/Goblin.json)
	This class only adds what a walking entity owns: its path, and what clients are told about it
	Spawned by EntityHandler_Server.SpawnMob (console commands, saves). Saved with the chunk it's in (see EntityFileHandler)
	Despawned as soon as its feet go below MIN_WORLD_Y (out of the world)

	Network flags (MOBSPAWN and ENTITYUPDATES), used by clients to animate it:
	1: grounded   2: moving sideways   4: jumping   8: dead (clients play its death animation, then hold its fallen pose)
	Death (Die): every MOB dies the same way, see AbstractAI.TickDeath and its definition's death block
	Its brain state is sent in MOBSPAWN and, when it changes, in MOBSTATE: clients show the state's stance and expression
	Its stats are a MonsterSheet built from the definition's stats. Its health and poise are sent in MOBSPAWN and, when they change, in MOBHEALTH
		(SendBars: poise alone is sent at most every BAR_POISE_TICKS ticks, since its regen changes it a little every tick)
	The player it targets is sent in MOBSPAWN and, when it changes, in MOBTARGET: clients show the bar of a MOB that targets them
	Animator states played once (attacks, AA_Attack) are sent in MOBANIM to the clients that have its chunk
*/
public class MobAI : AbstractAI
{
	public EntityPath path = new EntityPath();
	// Index in EntityHandler_Server's list of MOBs
	public int mobIndex = -1;

	private MonsterSheet sheet;
	private byte lastSentFlags = byte.MaxValue;
	private int lastSentState = -1;
	private ushort lastSentHealth;
	private ushort lastSentMaxHealth;
	private ushort lastSentPoise;
	private ushort lastSentMaxPoise;
	private long lastBarsTick = long.MinValue;
	private ulong lastSentTarget;

	public static readonly byte FLAG_GROUNDED = 1;
	public static readonly byte FLAG_MOVING = 2;
	public static readonly byte FLAG_JUMPING = 4;
	public static readonly byte FLAG_DEAD = 8;
	// MOBs whose feet go below this world height left the world and are despawned (also skipped when loaded from a save)
	public static readonly float MIN_WORLD_Y = 0f;
	// Least ticks between two MOBHEALTH messages that only change poise
	public static readonly int BAR_POISE_TICKS = 4;


	public MobAI(EntityDefinition definition, float3 pos, float yaw, ulong code, EntityHandler_Server handler, ChunkLoader_Server cl){
		this.Construct(definition, EntityType.MOB, code, handler, cl);
		this.SetInitialPosition(pos, new float3(0f, yaw, 0f));
		this.sheet = MonsterSheet.Create(definition);

		definition.body.Initialize(this, Vector3.zero);
	}

	public override CreatureSheet GetSheet(){return this.sheet;}

	// Falls, lies and sinks into the ground before it's removed (AbstractAI.TickDeath). Clients see the dead flag
	public override void Die(){
		this.path.Clear();
		StartDeath();
	}
	public MonsterSheet GetMonsterSheet(){return this.sheet;}

	public byte GetNetworkFlags(){
		byte flags = 0;

		if(this.bodyState.resting)
			flags |= FLAG_GROUNDED;
		if(this.bodyState.moving)
			flags |= FLAG_MOVING;
		if(this.bodyState.jumping)
			flags |= FLAG_JUMPING;
		if(this.brainState.dead)
			flags |= FLAG_DEAD;

		return flags;
	}

	protected override void OnMoved(ChunkPos previousChunk){
		// Clients that can only see one of the chunks spawn or delete it
		if(previousChunk != this.chunkPos)
			this.cl.server.MoveEntityBetweenChunks(this, previousChunk);

		// Fell out of the world: removed from every client that has its chunk
		if(this.position.y < MIN_WORLD_Y){
			Despawn();
			return;
		}

		this.lastSentFlags = GetNetworkFlags();
		this.cl.server.MarkEntityMoved(this);
	}

	// The state, bars and target its spawn message carried, so they aren't sent again
	public void MarkSpawnSent(){
		this.lastSentState = this.brainState.state;
		this.lastSentHealth = this.sheet.GetHealth().GetCurrentValue();
		this.lastSentMaxHealth = this.sheet.GetHealth().GetMaximumValue();
		this.lastSentPoise = this.sheet.GetPoise().GetCurrentValue();
		this.lastSentMaxPoise = this.sheet.GetPoise().GetMaximumValue();
		this.lastSentTarget = GetTargetAccount();
	}

	// AccountID of the player it targets, 0 when it targets nothing or something else
	public ulong GetTargetAccount(){
		AbstractAI target = this.brainState.target;

		if(target == null || target.markedForDelete || target.incarnation != this.brainState.targetIncarnation || target.type != EntityType.PLAYER)
			return 0;

		return target.entityCode;
	}

	public override bool SendBars(long tick){
		DepletableAttribute health = this.sheet.GetHealth();
		DepletableAttribute poise = this.sheet.GetPoise();
		bool healthChanged = health.GetCurrentValue() != this.lastSentHealth || health.GetMaximumValue() != this.lastSentMaxHealth;
		bool poiseChanged = poise.GetCurrentValue() != this.lastSentPoise || poise.GetMaximumValue() != this.lastSentMaxPoise;

		if(!healthChanged && !poiseChanged)
			return true;
		if(!healthChanged && tick - this.lastBarsTick < BAR_POISE_TICKS)
			return false;

		NetMessage message = new NetMessage(NetCode.MOBHEALTH);

		this.lastSentHealth = health.GetCurrentValue();
		this.lastSentMaxHealth = health.GetMaximumValue();
		this.lastSentPoise = poise.GetCurrentValue();
		this.lastSentMaxPoise = poise.GetMaximumValue();
		this.lastBarsTick = tick;
		message.MobHealth((uint)this.entityCode, this.lastSentHealth, this.lastSentMaxHealth, this.lastSentPoise, this.lastSentMaxPoise);
		this.cl.server.SendToClients(this.chunkPos, message);
		return true;
	}

	// Clients that see it play an animator state once, then go back to the stance of its brain state
	public void SendAnimation(int stateHash){
		NetMessage message = new NetMessage(NetCode.MOBANIM);

		message.MobAnim((uint)this.entityCode, stateHash, NetMessage.GetTimestamp());
		this.cl.server.SendToClients(this.chunkPos, message);
	}

	public byte GetNetworkState(){
		return (byte)Mathf.Clamp(this.brainState.state, 0, byte.MaxValue);
	}

	// Stopping or landing in place changes the flags without moving. A new brain state or target changes how clients show it
	protected override void OnTickEnd(){
		ulong target = GetTargetAccount();

		if(this.brainState.state != this.lastSentState){
			NetMessage stateMessage = new NetMessage(NetCode.MOBSTATE);

			this.lastSentState = this.brainState.state;
			stateMessage.MobState((uint)this.entityCode, GetNetworkState());
			this.cl.server.SendToClients(this.chunkPos, stateMessage);
		}

		if(target != this.lastSentTarget){
			NetMessage targetMessage = new NetMessage(NetCode.MOBTARGET);

			this.lastSentTarget = target;
			targetMessage.MobTarget((uint)this.entityCode, target);
			this.cl.server.SendToClients(this.chunkPos, targetMessage);
		}

		// Changes held back are sent by CombatSystem on a later tick
		if(!SendBars(this.entityHandler.currentTick))
			this.entityHandler.combat.MarkBarsChanged(this);

		byte flags = GetNetworkFlags();

		if(flags == this.lastSentFlags)
			return;

		this.lastSentFlags = flags;
		this.cl.server.MarkEntityMoved(this);
	}

	public override bool TryBuildSpawnMessage(out NetMessage message){
		message = new NetMessage(NetCode.MOBSPAWN);
		message.MobSpawn((uint)this.entityCode, this.definition.id, this.position, this.rotation.y, GetNetworkFlags(), GetNetworkState(),
			this.sheet.GetHealth().GetCurrentValue(), this.sheet.GetHealth().GetMaximumValue(),
			this.sheet.GetPoise().GetCurrentValue(), this.sheet.GetPoise().GetMaximumValue(), GetTargetAccount(), this.cl.time.GetEntityTimestamp());
		return true;
	}

	public override void OnRemoved(){
		this.path.Clear();
		this.entityHandler.RemoveMob(this);
	}
}
