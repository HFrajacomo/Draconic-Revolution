using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

/*
A slash in front of the attacker (type "Melee"), from its eyes along where it aims (yaw and pitch: a player's look direction,
a monster's aim at its target)
	The slash is a thin slice of a sphere: within reach of the eyes, inside angle (degrees) around the aim, and at most height away
	from the plane of the slash (the plane through the aim that is level with the attacker's sides). So looking up or down tilts it
	A target is hit when its hitbox enters that slice. The point of its hitbox tested is the one closest to the eyes inside the slab
	requireSight: a voxel ray from the eyes must reach that point (or the target's middle), so swings don't hit through walls
	The nearest maxTargets are hit (0: every one). Each hit pushes away from the attacker
	Voxels: when it hits no entity, it damages a voxel within reach (attacks with voxelDamage FALLBACK). Players: the voxel of their
	crosshair (AttackAim.voxel), checked here: loaded, not air or liquid, within reach (+VOXEL_REACH_SLACK) and not behind a wall.
	Monsters: the first voxel along their aim (CombatSight.FindVoxel)
*/
[AIDoc("A slash in front of the attacker along where it aims: hits what enters a thin slice of a sphere around its eyes")]
[Serializable]
public class AD_Melee : AttackDelivery{
	[AIDoc("Blocks from the attacker's eyes to the closest point of a target's hitbox")]
	public float reach;
	[AIDoc("Width of the slash in degrees, around where the attacker aims (360: all around)")]
	public float angle;
	[AIDoc("Half the thickness of the slash: blocks it still hits above or below its plane (which tilts with the aim)")]
	public float height;
	[AIDoc("Most targets one swing hits, nearest first. 0: every one in reach"), AIOptional]
	public int maxTargets;
	[AIDoc("A voxel ray must reach the target, so swings don't hit through walls"), AIOptional]
	public bool requireSight = true;

	[NonSerialized] private float cosHalfAngle;

	private static readonly int WORLD_TOP = Chunk.chunkDepth * (Chunk.chunkMaxY + 1) - 1;
	// Targets closer than this sideways are inside the attacker: always in the angle
	private static readonly float INSIDE_DISTANCE = 0.05f;
	// Blocks a player's crosshair voxel may be beyond reach (the client and the Server see the player at slightly different places)
	private static readonly float VOXEL_REACH_SLACK = 0.1f;

	private struct Candidate{
		public AbstractAI target;
		public Vector3 point;
		public float sqrDistance;
	}

	private static List<Candidate> candidates = new List<Candidate>();
	private static List<Vector3> hitPoints = new List<Vector3>();
	// Debug mesh (BuildHitAreaMesh): most degrees between two edges of its curved surfaces
	private static readonly float HIT_AREA_DEGREES_PER_SEGMENT = 10f;
	// Alternating projections between the hitbox and the slab of the slash (ClosestPointInSlab)
	private static readonly int SLAB_ITERATIONS = 4;
	private static readonly Comparison<Candidate> BY_DISTANCE = (a, b) => a.sqrDistance.CompareTo(b.sqrDistance);


	public override void PostDeserialize(AttackDefinition attack, string context){
		if(this.reach <= 0f)
			throw new DeserializationErrorException($"[AD_Melee] {context}: reach must be bigger than 0");
		if(this.angle <= 0f || this.angle > 360f)
			throw new DeserializationErrorException($"[AD_Melee] {context}: angle must be between 0 (excluded) and 360");
		if(this.height < 0f)
			throw new DeserializationErrorException($"[AD_Melee] {context}: height can't be negative");
		if(this.maxTargets < 0)
			throw new DeserializationErrorException($"[AD_Melee] {context}: maxTargets can't be negative");

		this.cosHalfAngle = this.angle >= 360f ? -2f : Mathf.Cos(this.angle * 0.5f * Mathf.Deg2Rad);
	}

	public override float GetRange(){return this.reach;}

	public override int Execute(AttackDefinition attack, AbstractAI attacker, in AttackAim aim){
		float yaw = aim.yaw;
		float pitch = aim.pitch;
		EntityHandler_Server handler = attacker.GetHandler();
		EntityRegistry registry = handler.registry;
		Vector3 origin = attacker.GetEyePosition();
		Vector3 forward = new Vector3(Mathf.Sin(yaw * Mathf.Deg2Rad), 0f, Mathf.Cos(yaw * Mathf.Deg2Rad));
		Quaternion rotation = GetAim(yaw, pitch);
		Quaternion toAim = Quaternion.Inverse(rotation);
		Vector3 normal = rotation * Vector3.up;
		Vector3 local;
		float vertical = Mathf.Max(this.reach, this.height);
		int minX = ChunkOf(origin.x - this.reach);
		int maxX = ChunkOf(origin.x + this.reach);
		int minZ = ChunkOf(origin.z - this.reach);
		int maxZ = ChunkOf(origin.z + this.reach);
		int minY = LayerOf(origin.y - vertical);
		int maxY = LayerOf(origin.y + vertical);
		float reachSqr = this.reach * this.reach;
		List<int> slots;
		AbstractAI other;
		Vector3 point, delta, push;
		float across;
		int count;
		bool voxelHit = false;
		CastCoord voxel = new CastCoord(false);
		Vector3 voxelPoint = origin;

		candidates.Clear();

		for(int x=minX; x <= maxX; x++){
			for(int z=minZ; z <= maxZ; z++){
				for(int y=minY; y <= maxY; y++){
					for(int t=0; t < attack.targetTypes.Length; t++){
						slots = registry.GetChunkSlots(new ChunkPos(x, z, y), attack.targetTypes[t]);

						if(slots == null)
							continue;

						for(int i=0; i < slots.Count; i++){
							other = registry.Get(slots[i]);

							if(other.markedForDelete)
								continue;
							if(other == attacker && !attack.hitSelf)
								continue;

							point = ClosestPointInSlab(other, origin, normal, this.height);
							delta = point - origin;
							local = toAim * delta;

							if(local.y > this.height + INSIDE_DISTANCE || local.y < -this.height - INSIDE_DISTANCE)
								continue;
							if(delta.sqrMagnitude > reachSqr)
								continue;

							across = Mathf.Sqrt(local.x*local.x + local.z*local.z);

							if(across > INSIDE_DISTANCE && local.z / across < this.cosHalfAngle)
								continue;
							if(!TargetResolver.CanHit(attack, attacker, other))
								continue;
							if(this.requireSight && other != attacker && !CanReach(handler.terrain, origin, point, other))
								continue;

							candidates.Add(new Candidate{target = other, point = point, sqrDistance = delta.sqrMagnitude});
						}
					}
				}
			}
		}

		if(candidates.Count > 1)
			candidates.Sort(BY_DISTANCE);

		count = this.maxTargets > 0 ? Mathf.Min(this.maxTargets, candidates.Count) : candidates.Count;

		if(count == 0 && attack.damagesVoxels)
			voxelHit = FindVoxel(handler.terrain, attacker, origin, rotation * Vector3.forward, in aim, out voxel, out voxelPoint);

		// SeeHitArea: admins watching see the volume tested and the points hit
		if(handler.combat.HasHitAreaViewers()){
			hitPoints.Clear();

			for(int i=0; i < count; i++)
				hitPoints.Add(candidates[i].point);

			if(voxelHit)
				hitPoints.Add(voxelPoint);

			handler.combat.SendHitArea(attack, origin, yaw, pitch, hitPoints);
		}

		if(voxelHit)
			handler.combat.HitVoxel(new VoxelHit(attack, attacker, attacker.type, voxel, voxelPoint, null));

		for(int i=0; i < count; i++){
			other = candidates[i].target;
			push = other.position - attacker.position;
			push.y = 0f;
			push = push.sqrMagnitude > 0.0001f ? push.normalized : forward;

			handler.combat.Hit(new AttackHit(attack, attacker, other, candidates[i].point, push));
		}

		candidates.Clear();
		return count;
	}

	/*
	The volume Execute tests: points within reach of the eyes (a sphere), at most height from the plane of the slash, and inside angle
	around the aim. So a sphere wedge cut flat at +-height, built level around +z and then turned to the aim (yaw and pitch)
	*/
	public override bool BuildHitAreaMesh(float yaw, float pitch, List<Vector3> vertices, List<int> triangles){
		Quaternion aim = GetAim(yaw, pitch);
		int firstVertex = vertices.Count;
		float r = this.reach;
		float h = Mathf.Min(this.height, r);
		float phiMax = Mathf.Asin(h / r);
		float capRadius = Mathf.Sqrt(Mathf.Max(r*r - h*h, 0f));
		float sweep = Mathf.Min(this.angle, 360f) * Mathf.Deg2Rad;
		float start = -sweep * 0.5f;
		int segments = Mathf.Max(2, Mathf.CeilToInt(Mathf.Min(this.angle, 360f) / HIT_AREA_DEGREES_PER_SEGMENT));
		int rings = Mathf.Max(2, Mathf.CeilToInt(2f * phiMax * Mathf.Rad2Deg / HIT_AREA_DEGREES_PER_SEGMENT));
		float theta0, theta1, phi0, phi1;

		for(int i=0; i < segments; i++){
			theta0 = start + sweep * i / segments;
			theta1 = start + sweep * (i + 1) / segments;

			// Curved outer surface
			for(int j=0; j < rings; j++){
				phi0 = -phiMax + 2f * phiMax * j / rings;
				phi1 = -phiMax + 2f * phiMax * (j + 1) / rings;

				AddDoubleSidedTriangle(vertices, triangles, Sphere(r, theta0, phi0), Sphere(r, theta1, phi0), Sphere(r, theta1, phi1));
				AddDoubleSidedTriangle(vertices, triangles, Sphere(r, theta0, phi0), Sphere(r, theta1, phi1), Sphere(r, theta0, phi1));
			}

			// Flat caps at +-height
			if(capRadius > 0.001f){
				AddDoubleSidedTriangle(vertices, triangles, new Vector3(0f, h, 0f), Flat(capRadius, theta0, h), Flat(capRadius, theta1, h));
				AddDoubleSidedTriangle(vertices, triangles, new Vector3(0f, -h, 0f), Flat(capRadius, theta0, -h), Flat(capRadius, theta1, -h));
			}
		}

		// The two flat sides of the wedge
		if(this.angle < 360f){
			AddSide(vertices, triangles, start, r, h, phiMax, capRadius, rings);
			AddSide(vertices, triangles, start + sweep, r, h, phiMax, capRadius, rings);
		}

		for(int i=firstVertex; i < vertices.Count; i++)
			vertices[i] = aim * vertices[i];

		return true;
	}

	/*
	The voxel a swing that hit no entity damages. Players: the voxel of their crosshair, if the Server agrees it's within reach and
	not behind a wall. Others: the first voxel along the aim, within reach
	*/
	private bool FindVoxel(TerrainReader terrain, AbstractAI attacker, Vector3 origin, Vector3 forward, in AttackAim aim, out CastCoord voxel, out Vector3 point){
		int x, y, z;
		ushort block;
		float reach = this.reach + VOXEL_REACH_SLACK;
		int3 cell;

		voxel = new CastCoord(false);
		point = origin;

		if(attacker.type == EntityType.PLAYER){
			if(!aim.hasVoxel || !aim.voxel.active)
				return false;

			x = aim.voxel.GetWorldX();
			y = aim.voxel.GetWorldY();
			z = aim.voxel.GetWorldZ();

			if(!terrain.TryGetBlock(x, y, z, out block) || block == 0 || VoxelLoader.CheckLiquid(block))
				return false;

			point = CombatSight.ClosestPointOfVoxel(x, y, z, origin);

			if((point - origin).sqrMagnitude > reach * reach)
				return false;
			if(!CombatSight.CanReachVoxel(terrain, origin, x, y, z))
				return false;

			voxel = aim.voxel;
			return true;
		}

		if(!CombatSight.FindVoxel(terrain, origin, forward, this.reach, out cell, out point))
			return false;

		voxel = VoxelDamageApplier.ToCoord(cell.x, cell.y, cell.z);
		return true;
	}

	// Rotation of the aim: pitch (degrees, positive looks down, like Unity's cameras) then yaw
	private static Quaternion GetAim(float yaw, float pitch){
		return Quaternion.Euler(pitch, yaw, 0f);
	}

	/*
	The point of the entity's hitbox closest to origin, moved into the slab of the slash when the hitbox crosses it
		Alternating projections onto the hitbox and onto the slab (both convex) end inside both when they meet. When they don't,
		the point stays outside the slab and Execute drops it
	*/
	private static Vector3 ClosestPointInSlab(AbstractAI entity, Vector3 origin, Vector3 normal, float halfThickness){
		Vector3 point = ClosestPoint(entity, origin);
		float distance;

		for(int i=0; i < SLAB_ITERATIONS; i++){
			distance = Vector3.Dot(point - origin, normal);

			if(distance <= halfThickness && distance >= -halfThickness)
				break;

			point -= normal * (distance - Mathf.Sign(distance) * halfThickness);
			point = ClosestPoint(entity, point);
		}

		return point;
	}

	// A side of the wedge, at angle theta: a fan from the origin over its outline (bottom cap, arc of the sphere, top cap)
	private static void AddSide(List<Vector3> vertices, List<int> triangles, float theta, float r, float h, float phiMax, float capRadius, int rings){
		Vector3 previous = new Vector3(0f, -h, 0f);
		Vector3 current;

		for(int j=0; j <= rings; j++){
			current = Sphere(r, theta, -phiMax + 2f * phiMax * j / rings);
			AddDoubleSidedTriangle(vertices, triangles, Vector3.zero, previous, current);
			previous = current;
		}

		AddDoubleSidedTriangle(vertices, triangles, Vector3.zero, previous, new Vector3(0f, h, 0f));
	}

	// Point of the sphere of radius r at horizontal angle theta (0 = +z, like yaw) and elevation phi, in radians
	private static Vector3 Sphere(float r, float theta, float phi){
		float flat = r * Mathf.Cos(phi);

		return new Vector3(flat * Mathf.Sin(theta), r * Mathf.Sin(phi), flat * Mathf.Cos(theta));
	}

	private static Vector3 Flat(float radius, float theta, float y){
		return new Vector3(radius * Mathf.Sin(theta), y, radius * Mathf.Cos(theta));
	}

	// The point of the entity's hitbox (from its feet up) closest to p
	public static Vector3 ClosestPoint(AbstractAI entity, Vector3 p){
		Vector3 feet = entity.position;
		Vector3 size = entity.definition.hitbox;
		float halfX = size.x * 0.5f;
		float halfZ = size.z * 0.5f;

		return new Vector3(
			Mathf.Clamp(p.x, feet.x - halfX, feet.x + halfX),
			Mathf.Clamp(p.y, feet.y, feet.y + size.y),
			Mathf.Clamp(p.z, feet.z - halfZ, feet.z + halfZ));
	}

	private static bool CanReach(TerrainReader terrain, Vector3 origin, Vector3 point, AbstractAI other){
		if(CombatSight.IsClear(terrain, origin, point))
			return true;

		return CombatSight.IsClear(terrain, origin, other.GetCenterPosition());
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
