using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

/*
A slash in front of the attacker (type "Melee"), from its attack origin along where it aims (yaw and pitch: a player's look
direction from its camera, a monster's aim at its target from its eyes. See AbstractAI.GetAttackOrigin). "Eyes" below means that origin
	The slash is a thin slice of a sphere: within reach of the eyes, inside angle (degrees) around the aim, and at most height away
	from the plane of the slash (the plane through the aim that is level with the attacker's sides). So looking up or down tilts it
	A target is hit when any part of its hitbox is inside that slice. The slice cut out of the hitbox (box, slab and wedge are all
	half-spaces, so it's convex) and its point closest to the eyes are found exactly (ConvexClosestPoint). That point must be within reach,
	and it's where the target is hit. Wider than 180 degrees, the wedge is the union of its two sides, tested one at a time
	requireSight: a voxel ray from the eyes must reach that point (or the target's middle), so swings don't hit through walls
	The nearest maxTargets are hit (0: every one). Each hit pushes away from the attacker
	Voxels: when it hits no entity, it damages a voxel within reach (attacks with voxelDamage FALLBACK). Players: the voxel of their
	crosshair (AttackAim.voxel), checked here: loaded, not air or liquid, and the ray along the aim reaches it first, or else some
	visible point of its faces is within reach (+VOXEL_REACH_SLACK). So it's never behind a wall.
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

	// Which half-spaces make the wedge (WEDGE_*), and the normals of its two sides in the aim's frame (x right, y up, z along the aim)
	[NonSerialized] private int wedge;
	[NonSerialized] private Vector3 sideA;
	[NonSerialized] private Vector3 sideB;

	private static readonly int WORLD_TOP = Chunk.chunkDepth * (Chunk.chunkMaxY + 1) - 1;
	// Wedge: none (360 degrees), one half-space (180), both sides (narrower: convex), either side (wider: a union)
	private static readonly int WEDGE_NONE = 0;
	private static readonly int WEDGE_HALF = 1;
	private static readonly int WEDGE_CONVEX = 2;
	private static readonly int WEDGE_UNION = 3;
	// Blocks added to height, so a slash with height 0 is still a thin slab and not a flat plane
	private static readonly float SLAB_TOLERANCE = 0.05f;
	// Blocks. Targets are found by the chunk of their feet, but their hitbox reaches past them: chunks this much beyond reach are searched too
	private static readonly float TARGET_MARGIN = 2f;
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

		// A side keeps the points whose angle from the aim is at most half the angle on its side (sideA right, sideB left)
		float halfAngle = this.angle * 0.5f * Mathf.Deg2Rad;

		this.sideA = new Vector3(Mathf.Cos(halfAngle), 0f, -Mathf.Sin(halfAngle));
		this.sideB = new Vector3(-Mathf.Cos(halfAngle), 0f, -Mathf.Sin(halfAngle));

		if(this.angle >= 360f)
			this.wedge = WEDGE_NONE;
		else if(this.angle == 180f)
			this.wedge = WEDGE_HALF;
		else if(this.angle < 180f)
			this.wedge = WEDGE_CONVEX;
		else
			this.wedge = WEDGE_UNION;
	}

	public override float GetRange(){return this.reach;}

	public override int Execute(AttackDefinition attack, AbstractAI attacker, in AttackAim aim){
		float yaw = aim.yaw;
		float pitch = aim.pitch;
		EntityHandler_Server handler = attacker.GetHandler();
		EntityRegistry registry = handler.registry;
		Vector3 origin = attacker.GetAttackOrigin();
		Vector3 forward = new Vector3(Mathf.Sin(yaw * Mathf.Deg2Rad), 0f, Mathf.Cos(yaw * Mathf.Deg2Rad));
		Quaternion rotation = GetAim(yaw, pitch);
		Vector3 normal = rotation * Vector3.up;
		Vector3 worldSideA = rotation * this.sideA;
		Vector3 worldSideB = rotation * this.sideB;
		float horizontal = this.reach + TARGET_MARGIN;
		float vertical = Mathf.Max(this.reach, this.height) + TARGET_MARGIN;
		int minX = ChunkOf(origin.x - horizontal);
		int maxX = ChunkOf(origin.x + horizontal);
		int minZ = ChunkOf(origin.z - horizontal);
		int maxZ = ChunkOf(origin.z + horizontal);
		int minY = LayerOf(origin.y - vertical);
		int maxY = LayerOf(origin.y + vertical);
		float reachSqr = this.reach * this.reach;
		List<int> slots;
		AbstractAI other;
		Vector3 point, delta, push;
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

							// No part of the hitbox within reach: the slice can't reach it either
							if((ClosestPoint(other, origin) - origin).sqrMagnitude > reachSqr)
								continue;
							// The part of the hitbox inside the slice, nearest the eyes
							if(!ClosestPointInSlice(other, origin, normal, worldSideA, worldSideB, out point))
								continue;

							delta = point - origin;

							if(delta.sqrMagnitude > reachSqr)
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
			handler.combat.HitVoxel(new VoxelHit(attack, attacker, attacker.type, voxel, voxelPoint, null, aim.serialMining));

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
	not behind a wall: the ray along the aim reaches it first, or else any visible point of its faces is within reach. Others: the
	first voxel along the aim, within reach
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

			// The crosshair's own ray, from the camera along the aim: it reaches that voxel first
			if(CombatSight.FindVoxel(terrain, origin, forward, reach, out cell, out point) && cell.x == x && cell.y == y && cell.z == z){
				voxel = aim.voxel;
				return true;
			}

			// The client and the Server see the player at slightly different places, and third-person cameras aim from behind it:
			// any visible part of the voxel within reach will do
			if(!CombatSight.CanReachVoxel(terrain, origin, x, y, z, reach, out point))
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
	The point of the part of the entity's hitbox inside the slice (slab and wedge) closest to origin, the eyes. False when no part
	of the hitbox is inside it. Reach is checked by the caller
		normal is the slab's (the aim's up), sideA and sideB the wedge's sides turned to the aim
		A union wedge (wider than 180 degrees) is tested once per side, and the nearer point is kept
	*/
	private bool ClosestPointInSlice(AbstractAI entity, Vector3 origin, Vector3 normal, Vector3 sideA, Vector3 sideB, out Vector3 point){
		float halfThickness = this.height + SLAB_TOLERANCE;
		Vector3 otherPoint;
		int slabPlanes;
		bool found;

		ConvexClosestPoint.Begin(origin);
		ConvexClosestPoint.SetHitbox(entity);
		ConvexClosestPoint.AddHalfSpace(normal, origin + normal * halfThickness);
		ConvexClosestPoint.AddHalfSpace(-normal, origin - normal * halfThickness);

		if(this.wedge == WEDGE_NONE)
			return ConvexClosestPoint.TryFind(out point);

		if(this.wedge == WEDGE_HALF){
			ConvexClosestPoint.AddHalfSpace(sideA, origin);
			return ConvexClosestPoint.TryFind(out point);
		}

		if(this.wedge == WEDGE_CONVEX){
			ConvexClosestPoint.AddHalfSpace(sideA, origin);
			ConvexClosestPoint.AddHalfSpace(sideB, origin);
			return ConvexClosestPoint.TryFind(out point);
		}

		slabPlanes = ConvexClosestPoint.GetPlaneCount();
		ConvexClosestPoint.AddHalfSpace(sideA, origin);
		found = ConvexClosestPoint.TryFind(out point);

		ConvexClosestPoint.SetPlaneCount(slabPlanes);
		ConvexClosestPoint.AddHalfSpace(sideB, origin);

		if(!ConvexClosestPoint.TryFind(out otherPoint))
			return found;
		if(!found || (otherPoint - origin).sqrMagnitude < (point - origin).sqrMagnitude)
			point = otherPoint;

		return true;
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
