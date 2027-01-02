using System.Collections.Generic;
using UnityEngine;

/*
Server only. Resolves every hit of the simulation, owned by the EntityHandler_Server
	During a tick, hits (monster attacks, players' PLAYERATTACK, console commands) only queue DamagePackets (Hit, Queue)
	At the end of the entity tick (Resolve) every packet is resolved in the order it was queued, so results never depend on which
	entity ticked first. Then each target that was hit is finished once: its knockback, its HURT and STAGGER events, and its death
	Packets queued while resolving (a death action that attacks) wait for the next tick
	Voxels: an attack that hit no entity hands its voxel to HitVoxel. Its VOXEL packets are applied after every entity packet
	(VoxelDamageApplier). Monsters' ones are dropped while the world rule mobVoxelDamage is false

	Poise: a DAMAGE packet takes its poise from the target's poise bar. Poise refills poiseRegenPerSecond after poiseRegenDelaySeconds
	without hits (COMBAT.json). At 0 it refills at once and a non-player target is staggered (AIBrain.Stagger)
	Durability: what a player's attack deals, before the target's defenses and the block multipliers, is taken from the weapon in its main hand, once per
	target it damaged. It's added up during Resolve and taken at its end (Server.WearWeapon). A broken weapon adds no damage and isn't a tool
	Death: a target whose health reaches 0 dies (AbstractAI.Die): a MOB falls, lies and sinks into the ground (AbstractAI.TickDeath),
	a player drops its inventory and lies until it respawns (PlayerAI.Die, playerRespawnSeconds), anything else is despawned.
	An immortal target's health stops at 1
	Bars: every entity whose health or poise changed (hits, heals, poise regen) gets SendBars at the end of Resolve, awake or asleep,
	so clients' health bars and the HUD follow. An entity whose message was held back (poise alone, throttled) is tried again next tick
	See Game Details/Combat.md
*/
public class CombatSystem{
	private EntityHandler_Server handler;

	private List<DamagePacket> queued = new List<DamagePacket>();
	private List<DamagePacket> resolving = new List<DamagePacket>();
	private List<DamagePacket> voxelPackets = new List<DamagePacket>();
	private List<HitSummary> summaries = new List<HitSummary>();
	private Dictionary<AbstractAI, int> summaryIndexes = new Dictionary<AbstractAI, int>();
	private List<PoiseRegen> poiseRegens = new List<PoiseRegen>();
	private Dictionary<AbstractAI, int> poiseIndexes = new Dictionary<AbstractAI, int>();
	// Entities whose bars changed and still have to be sent
	private List<AbstractAI> barsChanged = new List<AbstractAI>();
	private HashSet<AbstractAI> barsChangedSet = new HashSet<AbstractAI>();

	// Durability taken from the weapon of each player in this Resolve
	private Dictionary<ulong, uint> weaponWear = new Dictionary<ulong, uint>();
	private SerialMining serialMining = new SerialMining();

	// SeeHitArea: account IDs of the players shown the area of every attack resolved near them (HITAREA)
	private HashSet<ulong> hitAreaViewers = new HashSet<ulong>();
	private List<ulong> leftViewers = new List<ulong>();
	// Blocks. Attacks farther than this from a viewer aren't sent to it
	private static readonly float HIT_AREA_VIEW_DISTANCE = 128f;
	// Most hit points sent in one HITAREA
	public static readonly int MAX_HIT_AREA_POINTS = 32;

	// What happened to one target during a Resolve
	private struct HitSummary{
		public AbstractAI target;
		public AbstractAI attacker;
		public uint attackerIncarnation;
		public bool hit;
		public bool healed;
		public bool staggered;
		public int damage;
		public Vector3 knockback;
	}

	// A target whose poise is refilling
	private struct PoiseRegen{
		public AbstractAI target;
		public uint incarnation;
		public long lastHitTick;
		public float carry;
	}


	public CombatSystem(EntityHandler_Server handler){
		this.handler = handler;
	}

	// Hits -------------------------------------------------

	// One target hit by an attack: every effect of the attack makes its packet now (the attacker's stats at this moment)
	public void Hit(in AttackHit hit){
		DamagePacket packet;
		AttackEffect[] effects = hit.attack.effects;
		bool damages = false;

		for(int i=0; i < effects.Length; i++){
			if(effects[i].Build(in hit, out packet)){
				this.queued.Add(packet);
				damages |= packet.kind == DamagePacketKind.DAMAGE;
			}
		}

		if(damages)
			SendAttackHit(hit.attack, hit.target.chunkPos, hit.hitPoint, false);
	}

	// A voxel hit by an attack that hit no entity: every effect that reaches voxels makes its packet now
	public void HitVoxel(in VoxelHit hit){
		DamagePacket packet;
		AttackEffect[] effects;
		ChunkLoader_Server cl;
		bool damages = false;
		bool brokenTool;

		if(hit.attack == null || !hit.attack.damagesVoxels || !hit.voxel.active)
			return;

		if(hit.attackerType != EntityType.PLAYER){
			cl = this.handler.GetChunkLoader();

			if(cl == null || cl.worldRules == null || !cl.worldRules.mobVoxelDamage)
				return;
		}

		effects = hit.attack.effects;
		brokenTool = hit.attacker != null && hit.attackerType == EntityType.PLAYER && BattleStyleDeterminator.IsMainWeaponBroken(hit.attacker.GetChunkLoader(), hit.attacker.entityCode);

		for(int i=0; i < effects.Length; i++){
			if(effects[i].BuildVoxel(in hit, out packet)){
				// Only the Strength bonus is left, and it breaks voxels like any weapon that isn't a tool
				if(brokenTool && packet.element == Element.VOXEL_BREAK)
					packet.element = Element.NONE;

				this.queued.Add(packet);
				damages = true;
			}
		}

		if(damages)
			SendAttackHit(hit.attack, hit.voxel.GetChunkPos(), hit.hitPoint, true);
	}

	// Tells the clients that see the chunk that an attack did damage there, so they play its hit sound
	private void SendAttackHit(AttackDefinition attack, ChunkPos pos, Vector3 hitPoint, bool isVoxel){
		ChunkLoader_Server cl = this.handler.GetChunkLoader();
		NetMessage message;

		if(cl == null || cl.server == null)
			return;

		message = new NetMessage(NetCode.ATTACKHIT);
		message.AttackHit((ushort)attack.code, isVoxel, hitPoint);
		cl.server.SendToClients(pos, message);
	}

	// Queues a packet made outside of attacks (console commands)
	public void Queue(DamagePacket packet){
		this.queued.Add(packet);
	}

	// Damage with no attacker, through the whole pipeline (console commands)
	public void QueueDamage(AbstractAI target, float amount, AttackType type, Element element){
		DamagePacket packet = new DamagePacket(DamagePacketKind.DAMAGE, null, target, -1, target.GetCenterPosition());

		packet.amount = amount;
		packet.attackType = type;
		packet.element = element;
		this.queued.Add(packet);
	}

	public void QueueHeal(AbstractAI target, float amount){
		DamagePacket packet = new DamagePacket(DamagePacketKind.HEAL, null, target, -1, target.GetCenterPosition());

		packet.amount = amount;
		this.queued.Add(packet);
	}

	// Kills an entity at once, whatever its health floor (console commands: Kill, Die)
	public bool KillNow(AbstractAI target){
		CreatureSheet sheet;

		if(target == null || !TargetResolver.IsHittable(target))
			return false;

		sheet = target.GetSheet();
		sheet.GetHealth().Subtract(sheet.GetHealth().GetCurrentValue());
		MarkBarsChanged(target);

		if(target.type == EntityType.PLAYER)
			this.handler.MarkSheetDirty(target.entityCode);

		Kill(target);
		return true;
	}

	// Bars -------------------------------------------------

	// Its health or poise changed: SendBars runs for it at the end of this tick's Resolve
	public void MarkBarsChanged(AbstractAI ai){
		if(this.barsChangedSet.Add(ai))
			this.barsChanged.Add(ai);
	}

	// Entities whose message was held back stay for the next tick
	private void SendBars(){
		long tick = this.handler.currentTick;
		AbstractAI ai;
		int last;

		for(int i=this.barsChanged.Count-1; i >= 0; i--){
			ai = this.barsChanged[i];

			if(!ai.markedForDelete && !ai.SendBars(tick))
				continue;

			this.barsChangedSet.Remove(ai);
			last = this.barsChanged.Count - 1;
			this.barsChanged[i] = this.barsChanged[last];
			this.barsChanged.RemoveAt(last);
		}
	}

	// SeeHitArea ---------------------------------------------

	public void SetHitAreaViewer(ulong accountID, bool viewing){
		if(viewing)
			this.hitAreaViewers.Add(accountID);
		else
			this.hitAreaViewers.Remove(accountID);
	}

	public bool IsHitAreaViewer(ulong accountID){return this.hitAreaViewers.Contains(accountID);}

	// Deliveries ask before collecting what SendHitArea needs, so nothing is done while nobody watches
	public bool HasHitAreaViewers(){return this.hitAreaViewers.Count > 0;}

	// Sends the attack that was just executed from origin (absolute) toward yaw and pitch, and the points it hit, to the viewers near it
	public void SendHitArea(AttackDefinition attack, Vector3 origin, float yaw, float pitch, List<Vector3> points){
		NetMessage message = new NetMessage(NetCode.HITAREA);
		float maxSqr = HIT_AREA_VIEW_DISTANCE * HIT_AREA_VIEW_DISTANCE;
		ChunkLoader_Server cl = null;
		AbstractAI player;

		message.HitArea((ushort)attack.code, origin, yaw, pitch, points, MAX_HIT_AREA_POINTS);
		this.leftViewers.Clear();

		foreach(ulong viewer in this.hitAreaViewers){
			// Left the world: stops watching
			if(!this.handler.registry.TryGet(new EntityKey(EntityType.PLAYER, viewer), out player) || player.markedForDelete){
				this.leftViewers.Add(viewer);
				continue;
			}

			if((player.position - origin).sqrMagnitude > maxSqr)
				continue;

			cl = player.GetChunkLoader();
			cl.server.Send(message.GetMessage(), message.size, viewer);
		}

		for(int i=0; i < this.leftViewers.Count; i++)
			this.hitAreaViewers.Remove(this.leftViewers[i]);
	}

	// Resolution -------------------------------------------

	// Once per tick, after every awake entity ticked
	public void Resolve(){
		List<DamagePacket> swap;
		ushort broken;

		RegenPoise();

		if(this.queued.Count > 0){
			swap = this.resolving;
			this.resolving = this.queued;
			this.queued = swap;

			for(int i=0; i < this.resolving.Count; i++){
				if(this.resolving[i].kind == DamagePacketKind.VOXEL)
					this.voxelPackets.Add(this.resolving[i]);
				else
					ResolvePacket(this.resolving[i]);
			}

			this.resolving.Clear();

			for(int i=0; i < this.summaries.Count; i++)
				Finish(this.summaries[i]);

			this.summaries.Clear();
			this.summaryIndexes.Clear();

			for(int i=0; i < this.voxelPackets.Count; i++){
				if(!VoxelDamageApplier.Apply(this.handler.GetChunkLoader(), this.voxelPackets[i], out broken))
					continue;

				AddWeaponWear(this.voxelPackets[i]);

				if(broken != 0 && (this.voxelPackets[i].flags & DamagePacket.FLAG_SERIAL_MINING) != 0)
					MineSerially(this.voxelPackets[i], broken);
			}

			this.voxelPackets.Clear();

			if(this.weaponWear.Count > 0)
				WearWeapons();
		}

		if(this.barsChanged.Count > 0)
			SendBars();
	}

	// A hit of a player damaged something: its raw amount is taken from the weapon, unless the attack didn't use it (wearsWeapon)
	private void AddWeaponWear(in DamagePacket packet){
		uint wear;

		if(packet.attackerType != EntityType.PLAYER || packet.amount <= 0f || !packet.IsAttackerValid())
			return;
		if(AttackLoader.IsValidCode(packet.attackCode) && !AttackLoader.Get(packet.attackCode).wearsWeapon)
			return;

		this.weaponWear.TryGetValue(packet.attacker.entityCode, out wear);
		this.weaponWear[packet.attacker.entityCode] = wear + (uint)Mathf.Max(1, Mathf.RoundToInt(packet.amount));
	}

	// Breaks the voxels connected to the one a player just broke. Their durability is taken with the one of the hit, which is already counted
	private void MineSerially(in DamagePacket packet, ushort block){
		uint wear;

		if(packet.attackerType != EntityType.PLAYER || !packet.IsAttackerValid())
			return;

		this.weaponWear.TryGetValue(packet.attacker.entityCode, out wear);
		wear += this.serialMining.Mine(this.handler.GetChunkLoader(), in packet, block, wear);

		if(wear > 0)
			this.weaponWear[packet.attacker.entityCode] = wear;
	}

	// Once per player, whatever the amount of targets
	private void WearWeapons(){
		ChunkLoader_Server cl = this.handler.GetChunkLoader();

		if(cl != null && cl.server != null){
			foreach(KeyValuePair<ulong, uint> entry in this.weaponWear)
				cl.server.WearWeapon(entry.Key, entry.Value);
		}

		this.weaponWear.Clear();
	}

	private void ResolvePacket(DamagePacket packet){
		CreatureSheet sheet;
		HitSummary summary;
		int index;

		if(!packet.IsTargetValid())
			return;

		// Being invulnerable only stops what harms the target: heals just need it alive
		if(packet.kind == DamagePacketKind.HEAL ? !TargetResolver.IsAlive(packet.target) : !TargetResolver.IsHittable(packet.target))
			return;

		sheet = packet.target.GetSheet();
		index = GetSummary(packet.target);
		summary = this.summaries[index];

		switch(packet.kind){
			case DamagePacketKind.DAMAGE:
				summary.damage += ApplyDamage(in packet, sheet);
				summary.hit = true;
				AddWeaponWear(in packet);

				if(packet.poise > 0f && ApplyPoise(packet.target, sheet, packet.poise))
					summary.staggered = true;
				break;
			case DamagePacketKind.HEAL:
				sheet.GetHealth().Add((ushort)Mathf.Min(DamageResolver.ResolveHeal(in packet), ushort.MaxValue));
				summary.healed = true;
				break;
			case DamagePacketKind.KNOCKBACK:
				summary.knockback += packet.vector;
				break;
		}

		if(packet.kind != DamagePacketKind.KNOCKBACK)
			MarkBarsChanged(packet.target);

		if(packet.kind != DamagePacketKind.HEAL && packet.IsAttackerValid()){
			summary.attacker = packet.attacker;
			summary.attackerIncarnation = packet.attackerIncarnation;
		}

		this.summaries[index] = summary;
	}

	// Stage 5 of the DamageResolver: lowers the health down to the target's floor. Returns the health it took
	private int ApplyDamage(in DamagePacket packet, CreatureSheet sheet){
		DepletableAttribute health = sheet.GetHealth();
		int damage = DamageResolver.Resolve(in packet, packet.target, sheet);
		int floor = GetHealthFloor(packet.target, sheet);
		int current = health.GetCurrentValue();
		int taken = Mathf.Clamp(current - floor, 0, damage);

		if(taken > 0)
			health.Subtract((ushort)taken);

		return taken;
	}

	// Immortal targets never die
	private static int GetHealthFloor(AbstractAI target, CreatureSheet sheet){
		if(sheet.IsImortal())
			return 1;

		return 0;
	}

	// Takes poise. True when it broke (it refills at once)
	private bool ApplyPoise(AbstractAI target, CreatureSheet sheet, float amount){
		DepletableAttribute poise = sheet.GetPoise();
		ushort max = poise.GetMaximumValue();

		if(max == 0)
			return false;

		StartPoiseRegen(target);

		if(!poise.Subtract((ushort)Mathf.Min(Mathf.CeilToInt(amount), ushort.MaxValue)))
			return false;

		poise.Add(max);
		return true;
	}

	private int GetSummary(AbstractAI target){
		int index;

		if(this.summaryIndexes.TryGetValue(target, out index))
			return index;

		index = this.summaries.Count;
		this.summaries.Add(new HitSummary{target = target});
		this.summaryIndexes.Add(target, index);
		return index;
	}

	// What a target does after its packets of this tick were resolved
	private void Finish(HitSummary summary){
		AbstractAI target = summary.target;
		AbstractAI attacker = null;
		CreatureSheet sheet;
		EntityEvent hurt;

		if(target.markedForDelete || target.brainState.dead)
			return;

		if(summary.attacker != null && summary.attacker.incarnation == summary.attackerIncarnation && !summary.attacker.markedForDelete)
			attacker = summary.attacker;

		// Players: their client moves them, and the Server keeps their sheet
		if(target.type == EntityType.PLAYER){
			if(summary.hit || summary.healed)
				this.handler.MarkSheetDirty(target.entityCode);

			sheet = target.GetSheet();

			if(sheet != null && sheet.GetHealth().GetCurrentValue() == 0 && GetHealthFloor(target, sheet) == 0){
				Kill(target);
				return;
			}

			if(summary.damage > 0)
				SendPlayerHurt(target, false);

			if(summary.knockback != Vector3.zero)
				SendPlayerKnockback(target, summary.knockback);
			return;
		}

		if(summary.knockback != Vector3.zero)
			target.definition.body.AddImpulse(target, summary.knockback);

		sheet = target.GetSheet();

		if(sheet.GetHealth().GetCurrentValue() == 0 && GetHealthFloor(target, sheet) == 0){
			Kill(target);
			return;
		}

		if(summary.hit){
			if(attacker != null)
				hurt = new EntityEvent(EntityEventType.HURT, attacker, summary.knockback, summary.damage, 0);
			else
				hurt = new EntityEvent(EntityEventType.HURT, summary.knockback, summary.damage);

			target.PostEvent(hurt);
		}

		if(summary.staggered){
			target.definition.brain.Stagger(target, this.handler.currentTick + AttackLoader.GetConfig().staggerTicks);
			target.PostEvent(new EntityEvent(EntityEventType.STAGGER));
		}

		// Knockback wakes the body even without events
		this.handler.registry.Wake(target);
	}

	// The entity dies: a MOB starts its death (AbstractAI.TickDeath), a player drops its inventory and waits to respawn (PlayerAI.Die), anything else is despawned. Loot will drop here
	private void Kill(AbstractAI target){
		if(target.type == EntityType.PLAYER)
			SendPlayerHurt(target, true);

		target.Die();
	}

	// Tells the clients that see a player that it lost health, or died, so they play its hurt or death sound. MOBs don't need it: clients get their health
	private void SendPlayerHurt(AbstractAI player, bool died){
		ChunkLoader_Server cl = this.handler.GetChunkLoader();
		NetMessage message;

		if(cl == null || cl.server == null)
			return;

		message = new NetMessage(NetCode.PLAYERHURT);
		message.PlayerHurt(player.entityCode, died);
		cl.server.SendToClients(player.chunkPos, message);
	}

	private void SendPlayerKnockback(AbstractAI player, Vector3 velocity){
		ChunkLoader_Server cl = player.GetChunkLoader();
		NetMessage message = new NetMessage(NetCode.PLAYERKNOCKBACK);

		message.PlayerKnockback(velocity);
		cl.server.Send(message.GetMessage(), message.size, player.entityCode);
	}

	// Poise ------------------------------------------------

	private void StartPoiseRegen(AbstractAI target){
		int index;
		PoiseRegen regen;

		if(this.poiseIndexes.TryGetValue(target, out index)){
			regen = this.poiseRegens[index];

			if(regen.incarnation == target.incarnation){
				regen.lastHitTick = this.handler.currentTick;
				this.poiseRegens[index] = regen;
				return;
			}

			RemovePoiseRegen(index);
		}

		this.poiseIndexes[target] = this.poiseRegens.Count;
		this.poiseRegens.Add(new PoiseRegen{target = target, incarnation = target.incarnation, lastHitTick = this.handler.currentTick});
	}

	// Refills the poise of every target that wasn't hit for poiseRegenDelaySeconds
	private void RegenPoise(){
		CombatConfig config = AttackLoader.GetConfig();
		long now = this.handler.currentTick;
		PoiseRegen regen;
		CreatureSheet sheet;
		int amount;

		for(int i=this.poiseRegens.Count-1; i >= 0; i--){
			regen = this.poiseRegens[i];

			if(regen.target.incarnation != regen.incarnation || regen.target.markedForDelete || regen.target.brainState.dead){
				RemovePoiseRegen(i);
				continue;
			}

			if(now - regen.lastHitTick < config.poiseRegenDelayTicks)
				continue;

			sheet = regen.target.GetSheet();

			if(sheet == null){
				RemovePoiseRegen(i);
				continue;
			}

			regen.carry += config.poiseRegenPerTick;
			amount = Mathf.FloorToInt(regen.carry);

			if(amount > 0){
				regen.carry -= amount;
				MarkBarsChanged(regen.target);

				if(sheet.GetPoise().Add((ushort)Mathf.Min(amount, ushort.MaxValue))){
					RemovePoiseRegen(i);
					continue;
				}
			}

			this.poiseRegens[i] = regen;
		}
	}

	// Swap-removes an entry and fixes the index of the one moved into its place
	private void RemovePoiseRegen(int index){
		int last = this.poiseRegens.Count - 1;
		PoiseRegen removed = this.poiseRegens[index];

		if(this.poiseIndexes.TryGetValue(removed.target, out int stored) && stored == index)
			this.poiseIndexes.Remove(removed.target);

		if(index != last){
			this.poiseRegens[index] = this.poiseRegens[last];
			this.poiseIndexes[this.poiseRegens[index].target] = index;
		}

		this.poiseRegens.RemoveAt(last);
	}
}
