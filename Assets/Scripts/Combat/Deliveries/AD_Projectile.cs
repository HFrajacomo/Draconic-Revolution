using System;
using System.Collections.Generic;
using UnityEngine;

/*
Throws or shoots a projectile (type "Projectile"): Execute only launches it, and the ProjectileSystem flies it and makes its hits later
	It leaves launchOffset blocks ahead of the attacker's eyes along the aim, at speed blocks/s, and falls with gravity (blocks/s², 0: straight)
	aimArc: a monster lobs it so it lands on the middle of its target (the lower of the two ballistic arcs). When the target is out of
	reach of any arc, it throws at 45 degrees. Players and targetless throws use the aim as it is
	It hits the hitboxes it passes within radius of, nearest first, up to maxTargets (0: every one on its way), and stops on the first solid
	voxel (CombatSight). A projectile that hit no entity damages the voxel it stopped on (attacks with voxelDamage FALLBACK)
	It flies at most maxDistance blocks. It's never an entity and is never saved
	Look (clients only), exactly one of:
		item: draws an item like a dropped item, turning around its side
		texture: draws a picture of Resources (a 32x32 pixel-art image, like an item's) always facing the camera, turning in place
		prefab: instantiates a prefab of Resources (arrows, fireballs with trails), turning around its side
	spinDegrees is how fast it turns while it flies
	Its effects take the thrower's stats at launch (AttackEffect.Snapshot), so it still lands as thrown if the thrower died meanwhile
*/
[AIDoc("Throws or shoots a projectile that flies, falls with gravity and hits what it passes, then stops on the first solid voxel")]
[Serializable]
public class AD_Projectile : AttackDelivery{
	[AIDoc("Launch speed, in blocks per second")]
	public float speed;
	[AIDoc("How fast it falls, in blocks per second squared. 0: flies straight"), AIOptional]
	public float gravity;
	[AIDoc("Radius of the projectile, in blocks: it hits hitboxes it passes this close to"), AIOptional]
	public float radius;
	[AIDoc("Farthest it flies, in blocks along its path, before it disappears")]
	public float maxDistance;
	[AIDoc("Most entities it hits before stopping, nearest first. Left out: 1. 0: every one on its way"), AIOptional]
	public int maxTargets = 1;
	[AIDoc("Monsters lob it in an arc that lands on the middle of their target (uses gravity). Players always throw along their aim"), AIOptional]
	public bool aimArc;
	[AIDoc("Blocks ahead of the eyes, along the aim, where it starts. Left out: 0.5"), AIOptional]
	public float launchOffset = 0.5f;
	[AIDoc("Item drawn as the projectile (like a dropped item). Use one of item, texture or prefab"), AIRef("ITEM"), AIOptional]
	public string item;
	[AIDoc("Picture of Resources (path without extension, e.g. Projectiles/Stone) drawn as the projectile, always facing the camera. Use one of item, texture or prefab"), AIRef("RESOURCE"), AIOptional]
	public string texture;
	[AIDoc("Prefab of Resources drawn as the projectile (arrows, fireballs with trails). Use one of item, texture or prefab"), AIRef("RESOURCE"), AIOptional]
	public string prefab;
	[AIDoc("Degrees per second the drawn projectile turns while flying (pictures turn in place, items and prefabs around their side)"), AIOptional]
	public float spinDegrees;

	[NonSerialized] public ushort itemID;

	// Debug mesh (BuildHitAreaMesh): seconds between two points of the predicted path, and its width in blocks
	private static readonly float HIT_AREA_STEP_SECONDS = 0.05f;
	private static readonly float HIT_AREA_MIN_WIDTH = 0.08f;
	private static readonly int HIT_AREA_MAX_SEGMENTS = 200;
	// The arc out of reach: thrown at this angle
	private static readonly float FALLBACK_ELEVATION = 45f;
	private static List<Vector3> noPoints = new List<Vector3>();


	public override void PostDeserialize(AttackDefinition attack, string context){
		bool hasItem = !string.IsNullOrEmpty(this.item);
		bool hasPrefab = !string.IsNullOrEmpty(this.prefab);
		bool hasTexture = !string.IsNullOrEmpty(this.texture);
		int looks = (hasItem ? 1 : 0) + (hasPrefab ? 1 : 0) + (hasTexture ? 1 : 0);

		if(this.speed <= 0f)
			throw new DeserializationErrorException($"[AD_Projectile] {context}: speed must be bigger than 0");
		if(this.gravity < 0f)
			throw new DeserializationErrorException($"[AD_Projectile] {context}: gravity can't be negative");
		if(this.radius < 0f)
			throw new DeserializationErrorException($"[AD_Projectile] {context}: radius can't be negative");
		if(this.maxDistance <= 0f)
			throw new DeserializationErrorException($"[AD_Projectile] {context}: maxDistance must be bigger than 0");
		if(this.maxTargets < 0)
			throw new DeserializationErrorException($"[AD_Projectile] {context}: maxTargets can't be negative");
		if(this.launchOffset < 0f)
			throw new DeserializationErrorException($"[AD_Projectile] {context}: launchOffset can't be negative");
		if(looks != 1)
			throw new DeserializationErrorException($"[AD_Projectile] {context}: give exactly one of item, texture or prefab to draw it ({looks} given)");

		if(hasItem){
			if(!ItemLoader.Contains(this.item))
				throw new DeserializationErrorException($"[AD_Projectile] {context}: item {this.item} isn't in ITEM_LIST.txt");

			this.itemID = ItemLoader.GetID(this.item);
		}
	}

	// Farthest a monster can reach with it: the 45 degree arc when it falls, up to maxDistance
	public override float GetRange(){
		if(this.gravity <= 0f)
			return this.maxDistance;

		return Mathf.Min(this.maxDistance, this.speed * this.speed / this.gravity);
	}

	public override int Execute(AttackDefinition attack, AbstractAI attacker, in AttackAim aim){
		EntityHandler_Server handler = attacker.GetHandler();
		Vector3 eyes = attacker.GetAttackOrigin();
		float yaw = aim.yaw;
		float pitch = aim.pitch;
		Vector3 direction, origin;

		if(this.aimArc && aim.target != null)
			AimAt(eyes, aim.target.GetCenterPosition(), ref yaw, ref pitch);

		direction = Quaternion.Euler(pitch, yaw, 0f) * Vector3.forward;
		origin = eyes + direction * this.launchOffset;

		if(handler.combat.HasHitAreaViewers())
			handler.combat.SendHitArea(attack, origin, yaw, pitch, noPoints);

		handler.projectiles.Launch(attack, this, attacker, origin, direction * this.speed, attack.TakeSnapshot(attacker));
		return 0;
	}

	/*
	The yaw and pitch that land the projectile on point, thrown from origin. The lower of the two arcs that reach it:
		tan(elevation) = (v² - sqrt(v⁴ - g(g·d² + 2·h·v²))) / (g·d), with d the horizontal distance and h the height of the point
		Out of reach of any arc: 45 degrees. Without gravity it aims straight at the point
	*/
	private void AimAt(Vector3 origin, Vector3 point, ref float yaw, ref float pitch){
		Vector3 delta = point - origin;
		float d = Mathf.Sqrt(delta.x*delta.x + delta.z*delta.z);
		float h = delta.y;
		float v2 = this.speed * this.speed;
		float g = this.gravity;
		float discriminant, elevation;

		if(d > 0.001f)
			yaw = Mathf.Atan2(delta.x, delta.z) * Mathf.Rad2Deg;

		if(g <= 0f || d <= 0.001f){
			pitch = -Mathf.Atan2(h, Mathf.Max(d, 0.001f)) * Mathf.Rad2Deg;
			return;
		}

		discriminant = v2*v2 - g * (g*d*d + 2f*h*v2);

		if(discriminant < 0f)
			elevation = FALLBACK_ELEVATION;
		else
			elevation = Mathf.Atan((v2 - Mathf.Sqrt(discriminant)) / (g * d)) * Mathf.Rad2Deg;

		pitch = -elevation;
	}

	/*
	The path it would fly if nothing stopped it, from the launch point (0, 0, 0) to maxDistance: a thin ribbon, flat and upright,
	the width of the projectile (at least HIT_AREA_MIN_WIDTH so it stays visible)
	*/
	public override bool BuildHitAreaMesh(float yaw, float pitch, List<Vector3> vertices, List<int> triangles){
		Vector3 velocity = Quaternion.Euler(pitch, yaw, 0f) * Vector3.forward * this.speed;
		Vector3 side = Quaternion.Euler(0f, yaw, 0f) * Vector3.right;
		float half = Mathf.Max(this.radius, HIT_AREA_MIN_WIDTH * 0.5f);
		Vector3 previous = Vector3.zero;
		Vector3 current = Vector3.zero;
		Vector3 up = Vector3.up * half;
		float travelled = 0f;
		Vector3 sideOffset = side * half;

		for(int i=0; i < HIT_AREA_MAX_SEGMENTS && travelled < this.maxDistance; i++){
			velocity.y -= this.gravity * HIT_AREA_STEP_SECONDS;
			current = previous + velocity * HIT_AREA_STEP_SECONDS;
			travelled += (current - previous).magnitude;

			AddDoubleSidedTriangle(vertices, triangles, previous - sideOffset, previous + sideOffset, current + sideOffset);
			AddDoubleSidedTriangle(vertices, triangles, previous - sideOffset, current + sideOffset, current - sideOffset);
			AddDoubleSidedTriangle(vertices, triangles, previous - up, previous + up, current + up);
			AddDoubleSidedTriangle(vertices, triangles, previous - up, current + up, current - up);

			previous = current;
		}

		return true;
	}
}
