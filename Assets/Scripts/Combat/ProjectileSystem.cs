using System.Collections.Generic;
using UnityEngine;

/*
Server only. Flies every projectile (AD_Projectile), owned by the EntityHandler_Server and stepped once per entity tick, after the entities
ticked and before the CombatSystem resolves (so a hit lands in the same tick)
	Each tick a projectile falls with its gravity, then moves along a segment. The first solid voxel on the segment (CombatSight) is where
	it would stop. Hitboxes it passes within its radius before that voxel are hit, nearest first, through the same CombatSystem.Hit as
	melee, until it runs out of targets. When it hit no entity, the voxel it stopped on gets CombatSystem.HitVoxel
	It also ends after maxDistance, in an unloaded chunk or below the world. The thrower is never hit by its own projectile
	Projectiles are plain structs, never entities, and are never saved
	Clients see them through PROJSPAWN (launch point and velocity: they fly it themselves, see ProjectileVisuals) and PROJEND, both sent
	to the clients that have the launch chunk
*/
public class ProjectileSystem{
	private EntityHandler_Server handler;
	private List<Projectile> projectiles = new List<Projectile>();
	private List<Candidate> candidates = new List<Candidate>();
	private uint nextID = 1;

	private static readonly float TICK_SECONDS = 1f / TimeOfDay.tickRate;
	// Hitboxes are found in the chunks around the segment, grown by this many blocks so big entities in a neighbor chunk aren't missed
	private static readonly float QUERY_MARGIN = 1.5f;
	private static readonly int WORLD_TOP = Chunk.chunkDepth * (Chunk.chunkMaxY + 1) - 1;
	private static readonly ByTime BY_TIME = new ByTime();

	private struct Projectile{
		public uint id;
		public AttackDefinition attack;
		public AD_Projectile delivery;
		public AbstractAI attacker;
		public uint attackerIncarnation;
		public int attackerFaction;
		public EntityType attackerType;
		public Vector3 position;
		public Vector3 velocity;
		public float distanceLeft;
		public int targetsLeft;
		public bool hitEntity;
		public float[] snapshot;
		// Entities already hit (only kept by projectiles that hit more than one)
		public List<AbstractAI> alreadyHit;
		public ChunkPos launchChunk;
	}

	private struct Candidate{
		public AbstractAI target;
		public float time;
	}

	private class ByTime : IComparer<Candidate>{
		public int Compare(Candidate a, Candidate b){return a.time.CompareTo(b.time);}
	}


	public ProjectileSystem(EntityHandler_Server handler){
		this.handler = handler;
	}

	public int Count(){return this.projectiles.Count;}

	// Starts a projectile at origin (absolute), with its launch velocity in blocks/s. snapshot: the effects' amounts at launch
	// thrownItem: the item it's drawn as, for attacks with thrownItem (0 for the others)
	public void Launch(AttackDefinition attack, AD_Projectile delivery, AbstractAI attacker, Vector3 origin, Vector3 velocity, float[] snapshot, ushort thrownItem){
		Projectile projectile = new Projectile();
		ushort block;

		projectile.id = this.nextID++;
		projectile.attack = attack;
		projectile.delivery = delivery;
		projectile.attacker = attacker;
		projectile.attackerIncarnation = attacker.incarnation;
		projectile.attackerFaction = attacker.definition.factionIndex;
		projectile.attackerType = attacker.type;
		projectile.position = origin;
		projectile.velocity = velocity;
		projectile.distanceLeft = delivery.maxDistance;
		projectile.targetsLeft = delivery.maxTargets > 0 ? delivery.maxTargets : int.MaxValue;
		projectile.snapshot = snapshot;
		projectile.alreadyHit = delivery.maxTargets == 1 ? null : new List<AbstractAI>();
		projectile.launchChunk = VoxelDamageApplier.ToCoord(Round(origin.x), Mathf.Clamp(Round(origin.y), 0, WORLD_TOP), Round(origin.z)).GetChunkPos();

		if(this.nextID == 0)
			this.nextID = 1;

		SendSpawn(in projectile, thrownItem);

		// Launched inside a wall (the thrower faces it): it hits that wall at once
		if(!this.handler.terrain.TryGetBlock(Round(origin.x), Round(origin.y), Round(origin.z), out block)){
			SendEnd(in projectile, origin, false);
			return;
		}
		if(CombatSight.IsBlocker(block)){
			HitVoxel(ref projectile, Round(origin.x), Round(origin.y), Round(origin.z), origin);
			SendEnd(in projectile, origin, true);
			return;
		}

		this.projectiles.Add(projectile);
	}

	// Once per entity tick
	public void Step(){
		Projectile projectile;

		for(int i=this.projectiles.Count-1; i >= 0; i--){
			projectile = this.projectiles[i];

			if(StepProjectile(ref projectile)){
				this.projectiles[i] = projectile;
				continue;
			}

			RemoveAt(i);
		}
	}

	// Ends every projectile without hitting anything (the session ended)
	public void Clear(){
		this.projectiles.Clear();
		this.candidates.Clear();
	}

	// Moves one projectile through one tick. False when it ended
	private bool StepProjectile(ref Projectile projectile){
		Vector3 start = projectile.position;
		Vector3 delta;
		Vector3 end, point;
		float length, voxelTime;
		bool unloaded;
		int voxelX, voxelY, voxelZ;
		AbstractAI attacker;

		projectile.velocity.y -= projectile.delivery.gravity * TICK_SECONDS;
		delta = projectile.velocity * TICK_SECONDS;
		length = delta.magnitude;

		if(length <= 0f)
			return true;

		if(length > projectile.distanceLeft){
			delta *= projectile.distanceLeft / length;
			length = projectile.distanceLeft;
		}

		end = start + delta;
		voxelTime = FindVoxel(start, delta, out voxelX, out voxelY, out voxelZ, out unloaded);
		attacker = GetAttacker(in projectile);

		// Hitboxes before the voxel (or the end of the segment), nearest first
		FindCandidates(in projectile, start, end, delta, voxelTime);

		for(int i=0; i < this.candidates.Count; i++){
			Candidate candidate = this.candidates[i];

			if(!TargetResolver.CanHit(projectile.attack, attacker, projectile.attackerFaction, candidate.target))
				continue;

			point = start + delta * candidate.time;
			this.handler.combat.Hit(new AttackHit(projectile.attack, attacker, candidate.target, AD_Melee.ClosestPoint(candidate.target, point), GetPush(projectile.velocity), projectile.snapshot));

			projectile.hitEntity = true;
			projectile.targetsLeft--;

			if(projectile.alreadyHit != null)
				projectile.alreadyHit.Add(candidate.target);

			if(projectile.targetsLeft <= 0){
				this.candidates.Clear();
				SendEnd(in projectile, point, true);
				return false;
			}
		}

		this.candidates.Clear();

		if(voxelTime <= 1f){
			point = start + delta * voxelTime;

			if(!unloaded)
				HitVoxel(ref projectile, voxelX, voxelY, voxelZ, point);

			SendEnd(in projectile, point, !unloaded);
			return false;
		}

		projectile.position = end;
		projectile.distanceLeft -= length;

		if(projectile.distanceLeft <= 0.0001f || end.y < -0.5f){
			SendEnd(in projectile, end, false);
			return false;
		}

		return true;
	}

	// A projectile that hit no entity damages the voxel it stopped on
	private void HitVoxel(ref Projectile projectile, int x, int y, int z, Vector3 point){
		if(projectile.hitEntity || !projectile.attack.damagesVoxels)
			return;

		this.handler.combat.HitVoxel(new VoxelHit(projectile.attack, GetAttacker(in projectile), projectile.attackerType, VoxelDamageApplier.ToCoord(x, y, z), point, projectile.snapshot));
	}

	// The thrower, while it's still the same living entity. null once it's gone (its faction is kept in the projectile)
	private static AbstractAI GetAttacker(in Projectile projectile){
		AbstractAI attacker = projectile.attacker;

		if(attacker == null || attacker.incarnation != projectile.attackerIncarnation || attacker.markedForDelete)
			return null;

		return attacker;
	}

	/*
	Voxel walk (Amanatides & Woo) along the segment start + delta·t, t from 0 to 1. Returns the t where it enters the first solid voxel,
	or 2 when there is none. The voxel it starts in is skipped: it was checked when the projectile entered it
	An unloaded chunk or the bottom of the world ends it too (unloaded true)
	*/
	private float FindVoxel(Vector3 start, Vector3 delta, out int voxelX, out int voxelY, out int voxelZ, out bool unloaded){
		TerrainReader terrain = this.handler.terrain;
		float ox = start.x + 0.5f, oy = start.y + 0.5f, oz = start.z + 0.5f;
		int x = Mathf.FloorToInt(ox), y = Mathf.FloorToInt(oy), z = Mathf.FloorToInt(oz);
		int stepX = delta.x > 0f ? 1 : -1, stepY = delta.y > 0f ? 1 : -1, stepZ = delta.z > 0f ? 1 : -1;
		float deltaX = delta.x != 0f ? Mathf.Abs(1f / delta.x) : float.PositiveInfinity;
		float deltaY = delta.y != 0f ? Mathf.Abs(1f / delta.y) : float.PositiveInfinity;
		float deltaZ = delta.z != 0f ? Mathf.Abs(1f / delta.z) : float.PositiveInfinity;
		float maxX = delta.x != 0f ? (delta.x > 0f ? (x + 1 - ox) : (ox - x)) * deltaX : float.PositiveInfinity;
		float maxY = delta.y != 0f ? (delta.y > 0f ? (y + 1 - oy) : (oy - y)) * deltaY : float.PositiveInfinity;
		float maxZ = delta.z != 0f ? (delta.z > 0f ? (z + 1 - oz) : (oz - z)) * deltaZ : float.PositiveInfinity;
		float t;
		ushort block;

		unloaded = false;
		voxelX = x;
		voxelY = y;
		voxelZ = z;

		while(true){
			if(maxX < maxY && maxX < maxZ){
				t = maxX;
				x += stepX;
				maxX += deltaX;
			}
			else if(maxY < maxZ){
				t = maxY;
				y += stepY;
				maxY += deltaY;
			}
			else{
				t = maxZ;
				z += stepZ;
				maxZ += deltaZ;
			}

			if(t > 1f)
				return 2f;

			voxelX = x;
			voxelY = y;
			voxelZ = z;

			if(!terrain.TryGetBlock(x, y, z, out block)){
				unloaded = true;
				return t;
			}

			if(CombatSight.IsBlocker(block))
				return t;
		}
	}

	// Fills candidates with the hitboxes the segment passes within radius of, before maxTime, sorted by when it reaches them
	private void FindCandidates(in Projectile projectile, Vector3 start, Vector3 end, Vector3 delta, float maxTime){
		EntityRegistry registry = this.handler.registry;
		AttackDefinition attack = projectile.attack;
		float margin = projectile.delivery.radius + QUERY_MARGIN;
		int minX = ChunkOf(Mathf.Min(start.x, end.x) - margin);
		int maxX = ChunkOf(Mathf.Max(start.x, end.x) + margin);
		int minZ = ChunkOf(Mathf.Min(start.z, end.z) - margin);
		int maxZ = ChunkOf(Mathf.Max(start.z, end.z) + margin);
		int minY = LayerOf(Mathf.Min(start.y, end.y) - margin);
		int maxY = LayerOf(Mathf.Max(start.y, end.y) + margin);
		List<int> slots;
		AbstractAI other;
		float time;

		for(int x=minX; x <= maxX; x++){
			for(int z=minZ; z <= maxZ; z++){
				for(int y=minY; y <= maxY; y++){
					for(int t=0; t < attack.targetTypes.Length; t++){
						slots = registry.GetChunkSlots(new ChunkPos(x, z, y), attack.targetTypes[t]);

						if(slots == null)
							continue;

						for(int i=0; i < slots.Count; i++){
							other = registry.Get(slots[i]);

							if(other == null || other.markedForDelete || other == projectile.attacker)
								continue;
							if(projectile.alreadyHit != null && projectile.alreadyHit.Contains(other))
								continue;
							if(!SegmentHitsHitbox(other, start, delta, projectile.delivery.radius, out time) || time > maxTime)
								continue;

							this.candidates.Add(new Candidate{target = other, time = time});
						}
					}
				}
			}
		}

		if(this.candidates.Count > 1)
			this.candidates.Sort(BY_TIME);
	}

	// Slab test of the segment start + delta·t (t from 0 to 1) against the entity's hitbox grown by radius. time: where it enters
	private static bool SegmentHitsHitbox(AbstractAI entity, Vector3 start, Vector3 delta, float radius, out float time){
		Vector3 feet = entity.position;
		Vector3 size = entity.definition.hitbox;
		Vector3 min = new Vector3(feet.x - size.x * 0.5f - radius, feet.y - radius, feet.z - size.z * 0.5f - radius);
		Vector3 max = new Vector3(feet.x + size.x * 0.5f + radius, feet.y + size.y + radius, feet.z + size.z * 0.5f + radius);
		float near = 0f;
		float far = 1f;
		float inverse, t1, t2, swap;

		time = 0f;

		for(int axis=0; axis < 3; axis++){
			if(Mathf.Abs(delta[axis]) < 1e-8f){
				if(start[axis] < min[axis] || start[axis] > max[axis])
					return false;
				continue;
			}

			inverse = 1f / delta[axis];
			t1 = (min[axis] - start[axis]) * inverse;
			t2 = (max[axis] - start[axis]) * inverse;

			if(t1 > t2){
				swap = t1;
				t1 = t2;
				t2 = swap;
			}

			near = Mathf.Max(near, t1);
			far = Mathf.Min(far, t2);

			if(near > far)
				return false;
		}

		time = near;
		return true;
	}

	// Hits push along where the projectile flies, sideways
	private static Vector3 GetPush(Vector3 velocity){
		Vector3 push = new Vector3(velocity.x, 0f, velocity.z);

		return push.sqrMagnitude > 0.0001f ? push.normalized : Vector3.forward;
	}

	private void RemoveAt(int index){
		int last = this.projectiles.Count - 1;

		this.projectiles[index] = this.projectiles[last];
		this.projectiles.RemoveAt(last);
	}

	// Network ----------------------------------------------

	private void SendSpawn(in Projectile projectile, ushort thrownItem){
		ChunkLoader_Server cl = this.handler.GetChunkLoader();
		NetMessage message;

		if(cl == null || cl.server == null)
			return;

		message = new NetMessage(NetCode.PROJSPAWN);
		message.ProjSpawn(projectile.id, (ushort)projectile.attack.code, projectile.position, projectile.velocity, NetMessage.GetTimestamp(), thrownItem);
		cl.server.SendToClients(projectile.launchChunk, message);
	}

	private void SendEnd(in Projectile projectile, Vector3 point, bool hit){
		ChunkLoader_Server cl = this.handler.GetChunkLoader();
		NetMessage message;

		if(cl == null || cl.server == null)
			return;

		message = new NetMessage(NetCode.PROJEND);
		message.ProjEnd(projectile.id, point, hit);
		cl.server.SendToClients(projectile.launchChunk, message);
	}

	// Helpers ----------------------------------------------

	private static int Round(float value){
		return Mathf.FloorToInt(value + 0.5f);
	}

	// Chunk of a world coordinate (voxels are centered on integers)
	private static int ChunkOf(float value){
		return Mathf.FloorToInt((value + 0.5f) / Chunk.chunkWidth);
	}

	private static int LayerOf(float value){
		int y = Mathf.FloorToInt(value + 0.5f);

		if(y < 0)
			return 0;
		if(y > WORLD_TOP)
			return Chunk.chunkMaxY;

		return y / Chunk.chunkDepth;
	}
}
