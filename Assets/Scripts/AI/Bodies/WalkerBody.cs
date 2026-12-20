using System;
using System.Collections.Generic;
using UnityEngine;

/*
A body that walks on the ground (type "WalkerBody"), moved by the movement capabilities of its definition (Walk, Jump, Fall)
	The position is the middle of the feet. The hitbox (EntityDefinition.hitbox) is a box around it, from the feet up
	Actions steer it through the intent in BodyState (SetIntent, SetFacing). The body walks and turns towards it, jumps ledges and walks off edges
	JSON values are per second and are converted to the tick rate when loaded

	Collision: the hitbox is moved one axis at a time (Y, then X, then Z) against every voxel it would enter that adds to the chunk collider,
	which is what players collide with. Voxels of unloaded chunks and below the world are walls
	Decisions (jumping a wall, walking off an edge) only use the voxels of the TerrainVision. Unknown voxels are never jumped onto or dropped into
	Momentum, like the player's: it speeds up by acceleration (share of the top speed per second) while walking where it's already going,
	and loses drag per second when it has no intent or turns back. With no intent it stops dead at or below stopMomentum. The new direction
	is between the old movement and the wanted one, so it steers like players. A step is never longer than the way to the intent point,
	and the momentum is kept, so it starts the next waypoint at speed. With no intent it slides to a stop
	Voxel effects (VoxelMoveEffects): the ground it stands on (Ice), the voxels its body is in (Leaves) and the liquid its middle is in (Water,
	Lava) multiply the top speed, acceleration, drag, stopMomentum and gravity, with the same numbers that change the player's movement
	Edges: on the ground, it never takes a step after which it would fall deeper than the Fall maxHeight (0 without Fall), or into a liquid
	(unless its pathing enters liquids: then a liquid within the Fall maxHeight is as safe as ground).
	A step cut by an edge or a wall also cuts the momentum along that axis, so sliding never carries it into a hole
	Liquids: it floats up with buoyancy and walks at the liquid's speed, so it can't drown at the bottom. It can climb out with a jump
	Knockback (AddImpulse, from hits): a sideways speed added to its steps, that slows down by knockbackDrag. While it lasts the edge
	guard is off, so hits can push it off ledges. When it ends far from its path, the path is dropped so its action asks for a new one
	Sleep: grounded with no intent (or already facing where it should) it does nothing, until a block changes in its chunk (refresh)
*/
[AIDoc("Walks on the ground with the movement capabilities of its definition, colliding like players do")]
[Serializable]
public class WalkerBody : EntityBody{
	[AIDoc("Downward acceleration in blocks/s²")]
	public float gravity;
	[AIDoc("Fastest it can fall, in blocks/s")]
	public float maxFallSpeed;
	[AIDoc("Upward acceleration while its middle is in a liquid, in blocks/s²")]
	public float buoyancy;
	[AIDoc("Fastest it rises in a liquid, in blocks/s")]
	public float maxRiseSpeed;
	[AIDoc("Momentum gained per second while walking (1 = full speed). Ice and leaves multiply it")]
	public float acceleration;
	[AIDoc("Momentum lost per second with no intent or turning back")]
	public float drag;
	[AIDoc("With no intent it stops dead at or below this share of full speed (0 to 1)")]
	public float stopMomentum;
	[AIDoc("How fast the knockback of hits slows down, in blocks/s². Left out: 10"), AIOptional]
	public float knockbackDrag = 10f;

	// Converted to ticks
	[NonSerialized] private float gravityPerTick;
	[NonSerialized] private float maxFallPerTick;
	[NonSerialized] private float buoyancyPerTick;
	[NonSerialized] private float maxRisePerTick;
	[NonSerialized] private float knockbackDragPerTick;
	[NonSerialized] private int blockedTicks;
	[NonSerialized] private bool entersLiquids;
	[NonSerialized] private EntityDefinition definition;

	// Shrinks the hitbox in the axes it's not moving in, so touching a face isn't a collision
	private static readonly float EPSILON = 0.001f;
	// Gap left between the hitbox and a face it collided with
	private static readonly float SKIN = 0.001f;
	// How long the body may barely move while it has an intent before it reports blocked
	private static readonly float BLOCKED_SECONDS = 1f;
	// Least sideways distance it must cover in BLOCKED_SECONDS to count as moving
	private static readonly float BLOCKED_DISTANCE = 0.3f;
	// A higher intent target closer than this (sideways) is a ledge to jump onto
	private static readonly float JUMP_TRIGGER_DISTANCE = 1.5f;
	// How far ahead of the hitbox it looks for walls to jump
	private static readonly float WALL_LOOKAHEAD = 0.35f;
	// Facing closer than this (degrees) is done, and the body may sleep
	private static readonly float FACING_TOLERANCE = 1f;
	// Knockback that leaves it farther than this (sideways) from its next waypoint drops its path
	private static readonly float KNOCKBACK_OFF_PATH = 1.5f;

	// Cache
	private static float[] boxMin = new float[3];
	private static float[] boxMax = new float[3];


	public override void PostDeserialize(EntityDefinition definition){
		float rate = TimeOfDay.tickRate;

		this.definition = definition;
		this.gravityPerTick = this.gravity / (rate * rate);
		this.maxFallPerTick = this.maxFallSpeed / rate;
		this.buoyancyPerTick = this.buoyancy / (rate * rate);
		this.maxRisePerTick = this.maxRiseSpeed / rate;
		this.knockbackDragPerTick = this.knockbackDrag / (rate * rate);
		this.blockedTicks = Math.Max(1, EntityDefinition.SecondsToTicks(BLOCKED_SECONDS));
		this.entersLiquids = definition.pathing != null && definition.pathing.enterLiquids;

		if(definition.walk == null)
			throw new DeserializationErrorException($"[WalkerBody] Entity {definition.name} needs a Walk movement to use a WalkerBody");
		if(definition.terrainVision == null)
			throw new DeserializationErrorException($"[WalkerBody] Entity {definition.name} needs a terrainVision to use a WalkerBody");
		if(this.gravity <= 0f || this.maxFallSpeed <= 0f)
			throw new DeserializationErrorException($"[WalkerBody] Entity {definition.name}: gravity and maxFallSpeed must be bigger than 0");
		if(this.acceleration <= 0f || this.drag <= 0f)
			throw new DeserializationErrorException($"[WalkerBody] Entity {definition.name}: acceleration and drag must be bigger than 0 (players use 2.4 and 3.5)");
		if(this.stopMomentum <= 0f || this.stopMomentum >= 1f)
			throw new DeserializationErrorException($"[WalkerBody] Entity {definition.name}: stopMomentum must be between 0 and 1 (players use 0.3)");
		if(this.knockbackDrag <= 0f)
			throw new DeserializationErrorException($"[WalkerBody] Entity {definition.name}: knockbackDrag must be bigger than 0");

		if(definition.jump != null)
			definition.jump.SetGravity(this.gravityPerTick);
	}

	public override void Initialize(AbstractAI ai, Vector3 launch){
		ai.bodyState.velocity = Vector3.zero;
		ai.bodyState.refresh = true;
		ai.bodyState.resting = false;
		ai.bodyState.progressTick = long.MinValue;
		ai.bodyState.walkMomentum = 0f;
		ai.bodyState.walkDirection = Vector3.zero;
		ai.bodyState.groundCode = 0;
		ai.bodyState.knockback = Vector3.zero;
	}

	// velocity in blocks/s. The sideways part is added to its steps, the upward part lifts it off the ground
	public override void AddImpulse(AbstractAI ai, Vector3 velocity){
		float rate = TimeOfDay.tickRate;

		ai.bodyState.knockback.x += velocity.x / rate;
		ai.bodyState.knockback.z += velocity.z / rate;

		if(velocity.y > 0f && ai.bodyState.velocity.y < velocity.y / rate){
			ai.bodyState.velocity.y = velocity.y / rate;
			ai.bodyState.resting = false;
		}

		ai.bodyState.refresh = true;
	}

	public override bool IsActive(AbstractAI ai){
		if(ai.bodyState.refresh || !ai.bodyState.resting || ai.bodyState.hasIntent || ai.bodyState.inLiquidColumn || ai.bodyState.walkMomentum > 0f)
			return true;
		if(ai.bodyState.knockback.x != 0f || ai.bodyState.knockback.z != 0f)
			return true;

		if(ai.bodyState.hasFacing)
			return !IsFacing(ai, ai.bodyState.facingTarget);

		return false;
	}

	public override void Step(AbstractAI ai){
		MV_Walk walk = this.definition.walk;
		TerrainReader terrain = ai.GetHandler().terrain;
		MoveModifiers mods = default(MoveModifiers);
		Vector3 move;
		Vector3 to;
		Vector3 dir = Vector3.zero;
		float distance = 0f;
		float topSpeed, gravity;
		ushort liquid;
		bool wantsJump = false;
		bool wasResting = ai.bodyState.resting;
		bool knocked = ai.bodyState.knockback.x != 0f || ai.bodyState.knockback.z != 0f;
		bool hit, cutX = false, cutZ = false;

		ai.bodyState.refresh = false;
		ai.bodyState.inLiquidColumn = TryGetLiquid(terrain, ai.position.x, ai.position.y + this.definition.hitbox.y * 0.5f, ai.position.z, out liquid);
		SampleEffects(ai, terrain, wasResting, liquid, ref mods);
		topSpeed = walk.GetSpeedPerTick(ai, ai.bodyState.intentRun) * mods.speed;

		// Intent
		if(ai.bodyState.hasIntent){
			to = ai.bodyState.intentTarget - ai.position;
			to.y = 0f;
			distance = to.magnitude;

			if(distance > 0.0001f){
				dir = to / distance;
				TurnTowards(ai, dir, walk.turnPerTick);
			}

			if(this.definition.jump != null && (wasResting || ai.bodyState.inLiquidColumn)){
				if(ai.bodyState.intentTarget.y > ai.position.y + 0.5f && distance < JUMP_TRIGGER_DISTANCE)
					wantsJump = true;
				else if(distance > 0.0001f && IsJumpableWallAhead(ai, dir))
					wantsJump = true;
			}

			UpdateProgress(ai);
		}
		else if(ai.bodyState.hasFacing){
			to = ai.bodyState.facingTarget - ai.position;
			to.y = 0f;

			if(to.sqrMagnitude > 0.0001f)
				TurnTowards(ai, to.normalized, walk.turnPerTick);
		}

		// Momentum, and the step it gives. Never past the intent point
		UpdateMomentum(ai, ai.bodyState.hasIntent ? dir : Vector3.zero, mods);
		move = ai.bodyState.walkDirection * (ai.bodyState.walkMomentum * topSpeed);

		if(ai.bodyState.hasIntent && move.sqrMagnitude > distance * distance)
			move = distance > 0.0001f ? move * (distance / move.magnitude) : Vector3.zero;

		// The dead lie where they fell: they neither push nor get pushed
		if(this.definition.separationRadius > 0f && !ai.brainState.dead)
			move += Separation(ai, walk.GetSpeedPerTick(ai, true));

		// Never steps off an edge it can't fall down. Knockback can push it off
		if(wasResting && !wantsJump && !knocked && (move.x != 0f || move.z != 0f)){
			if(move.x != 0f && !IsSafeStep(ai, ai.position + new Vector3(move.x, 0f, 0f))){
				move.x = 0f;
				cutX = true;
			}
			if(move.z != 0f && !IsSafeStep(ai, ai.position + new Vector3(move.x, 0f, move.z))){
				move.z = 0f;
				cutZ = true;
			}
		}

		ai.bodyState.moving = move.x != 0f || move.z != 0f;

		if(knocked){
			move.x += ai.bodyState.knockback.x;
			move.z += ai.bodyState.knockback.z;
		}

		// Vertical speed. Voxels that change gravity change the jump speed with it, so jumps keep their height
		gravity = this.gravityPerTick * mods.gravity;

		if(wantsJump){
			ai.bodyState.velocity.y = this.definition.jump.GetJumpSpeedPerTick(gravity);
			ai.bodyState.jumping = true;
		}
		// Buoyancy never slows a faster rise, so a jump out of a liquid keeps its speed
		else if(ai.bodyState.inLiquidColumn){
			if(ai.bodyState.velocity.y < this.maxRisePerTick)
				ai.bodyState.velocity.y = Mathf.Min(ai.bodyState.velocity.y + this.buoyancyPerTick, this.maxRisePerTick);
		}
		else{
			ai.bodyState.velocity.y -= gravity;

			if(ai.bodyState.velocity.y < -this.maxFallPerTick * mods.gravity)
				ai.bodyState.velocity.y = -this.maxFallPerTick * mods.gravity;
		}

		// Collision, one axis at a time
		ai.position.y += MoveAxis(ai, terrain, 1, ai.bodyState.velocity.y, out hit);

		if(hit){
			if(ai.bodyState.velocity.y < 0f)
				ai.bodyState.resting = true;

			ai.bodyState.velocity.y = 0f;
		}
		else{
			ai.bodyState.resting = false;
		}

		if(move.x != 0f){
			ai.position.x += MoveAxis(ai, terrain, 0, move.x, out hit);
			cutX |= hit;
		}
		if(move.z != 0f){
			ai.position.z += MoveAxis(ai, terrain, 2, move.z, out hit);
			cutZ |= hit;
		}

		if(cutX || cutZ)
			CutMomentum(ai, cutX, cutZ);

		if(knocked)
			SlowKnockback(ai, cutX, cutZ);

		// Events
		if(ai.bodyState.resting && !wasResting){
			ai.bodyState.jumping = false;
			ai.events.Push(new EntityEvent(EntityEventType.BODY_LANDED));
		}
		else if(!ai.bodyState.resting && wasResting){
			ai.events.Push(new EntityEvent(EntityEventType.BODY_AIRBORNE));
		}
	}

	/*
	Moves the hitbox along one axis (0 x, 1 y, 2 z) and returns how far it went
		Every voxel between the hitbox's leading face and where it would end is tested, nearest first, so fast falls never pass through floors
	*/
	private float MoveAxis(AbstractAI ai, TerrainReader terrain, int axis, float delta, out bool hit){
		float halfX = this.definition.hitbox.x * 0.5f;
		float halfZ = this.definition.hitbox.z * 0.5f;
		int b = axis == 0 ? 1 : 0;
		int c = axis == 2 ? 1 : 2;
		float lead, target;
		int start, end, step;

		hit = false;

		if(delta == 0f)
			return 0f;

		boxMin[0] = ai.position.x - halfX;
		boxMax[0] = ai.position.x + halfX;
		boxMin[1] = ai.position.y;
		boxMax[1] = ai.position.y + this.definition.hitbox.y;
		boxMin[2] = ai.position.z - halfZ;
		boxMax[2] = ai.position.z + halfZ;

		int minB = Cell(boxMin[b] + EPSILON);
		int maxB = Cell(boxMax[b] - EPSILON);
		int minC = Cell(boxMin[c] + EPSILON);
		int maxC = Cell(boxMax[c] - EPSILON);

		if(delta > 0f){
			lead = boxMax[axis];
			target = lead + delta;
			start = Mathf.FloorToInt(lead + 0.5f + EPSILON);
			end = Mathf.FloorToInt(target + 0.5f - EPSILON);
			step = 1;

			if(end < start)
				return delta;
		}
		else{
			lead = boxMin[axis];
			target = lead + delta;
			start = Mathf.FloorToInt(lead + 0.5f - EPSILON);
			end = Mathf.FloorToInt(target + 0.5f + EPSILON);
			step = -1;

			if(end > start)
				return delta;
		}

		for(int n=start; n != end + step; n += step){
			if(!IsSlabBlocked(terrain, axis, n, b, minB, maxB, c, minC, maxC))
				continue;

			hit = true;

			if(step > 0)
				return (n - 0.5f - SKIN) - lead;
			else
				return (n + 0.5f + SKIN) - lead;
		}

		return delta;
	}

	// Whether any voxel of a slab (one cell thick in axis, spanning the hitbox in the two others) blocks movement
	private bool IsSlabBlocked(TerrainReader terrain, int axis, int n, int b, int minB, int maxB, int c, int minC, int maxC){
		int x, y, z;

		for(int i=minB; i <= maxB; i++){
			for(int j=minC; j <= maxC; j++){
				x = axis == 0 ? n : (b == 0 ? i : j);
				y = axis == 1 ? n : (b == 1 ? i : j);
				z = axis == 2 ? n : (c == 2 ? j : i);

				if(IsBlocking(terrain, x, y, z))
					return true;
			}
		}

		return false;
	}

	private static bool IsBlocking(TerrainReader terrain, int x, int y, int z){
		ushort block;

		if(!terrain.TryGetBlock(x, y, z, out block))
			return true;

		return NavTables.IsSolid(block);
	}

	// Whether a point is in a liquid, and which one (0 when it isn't)
	private static bool TryGetLiquid(TerrainReader terrain, float x, float y, float z, out ushort liquid){
		if(!terrain.TryGetBlock(Cell(x), Cell(y), Cell(z), out liquid) || !NavTables.IsLiquid(liquid)){
			liquid = 0;
			return false;
		}

		return true;
	}

	/*
	The voxel effects of this step: the ground (read when resting, kept while airborne, cleared in liquids, like the player's feet block),
	the lowest and highest voxels of the body and the liquid its middle is in, all in the column of the middle of the feet
	*/
	private void SampleEffects(AbstractAI ai, TerrainReader terrain, bool resting, ushort liquid, ref MoveModifiers mods){
		int x = Cell(ai.position.x);
		int z = Cell(ai.position.z);
		int bottomY = Cell(ai.position.y + 0.01f);
		int topY = Cell(ai.position.y + this.definition.hitbox.y - 0.01f);
		ushort ground, bottom, top;

		if(ai.bodyState.inLiquidColumn){
			ai.bodyState.groundCode = 0;
		}
		else if(resting){
			if(!terrain.TryGetBlock(x, Cell(ai.position.y - 0.01f), z, out ground))
				ground = 0;

			ai.bodyState.groundCode = ground;
		}

		if(!terrain.TryGetBlock(x, bottomY, z, out bottom))
			bottom = 0;
		if(topY == bottomY || !terrain.TryGetBlock(x, topY, z, out top))
			top = 0;

		VoxelMoveEffects.Combine(ai.bodyState.groundCode, bottom, top, liquid, ref mods);
	}

	/*
	Momentum as the player's (BaseMovePreset.CalculateMomentum and CalculateFinalVelocity), per tick
		dir is where the intent wants to go (zero with no intent). Walking where it already goes (alignment > 0) adds momentum and steers
		between the old movement and dir. Turning back or no intent loses drag. With no intent it stops dead at or below stopMomentum
	*/
	private void UpdateMomentum(AbstractAI ai, Vector3 dir, MoveModifiers mods){
		float rate = TimeOfDay.tickRate;
		float momentum = ai.bodyState.walkMomentum;
		Vector3 current = ai.bodyState.walkDirection;
		Vector3 sum;
		float alignment;

		if(dir != Vector3.zero){
			alignment = momentum > 0f ? Vector3.Dot(current, dir) : 1f;

			if(alignment > 0f){
				momentum = Mathf.Min(1f, momentum + alignment * this.acceleration * mods.acceleration / rate);
				sum = current * ai.bodyState.walkMomentum + dir * momentum;
				current = sum.sqrMagnitude > 0.000001f ? sum.normalized : dir;
			}
			else{
				momentum -= this.drag * mods.drag / rate;
			}
		}
		else if(momentum <= this.stopMomentum * mods.stopMomentum){
			momentum = 0f;
		}
		else{
			momentum -= this.drag * mods.drag / rate;
		}

		if(momentum <= 0f){
			momentum = 0f;
			current = Vector3.zero;
		}

		ai.bodyState.walkMomentum = momentum;
		ai.bodyState.walkDirection = current;
	}

	// An edge or a wall stopped the step along an axis: the momentum along it is lost, the rest is kept
	private static void CutMomentum(AbstractAI ai, bool cutX, bool cutZ){
		Vector3 direction = ai.bodyState.walkDirection;
		float length;

		if(cutX)
			direction.x = 0f;
		if(cutZ)
			direction.z = 0f;

		length = direction.magnitude;

		if(length < 0.0001f){
			ai.bodyState.walkMomentum = 0f;
			ai.bodyState.walkDirection = Vector3.zero;
			return;
		}

		ai.bodyState.walkMomentum *= length;
		ai.bodyState.walkDirection = direction / length;
	}

	// Walls stop the knockback along their axis, and it loses knockbackDrag each tick. A MOB that ends it away from its path drops the path
	private void SlowKnockback(AbstractAI ai, bool cutX, bool cutZ){
		Vector3 knockback = ai.bodyState.knockback;
		float speed;

		if(cutX)
			knockback.x = 0f;
		if(cutZ)
			knockback.z = 0f;

		speed = Mathf.Sqrt(knockback.x*knockback.x + knockback.z*knockback.z);

		if(speed > this.knockbackDragPerTick){
			ai.bodyState.knockback = knockback * ((speed - this.knockbackDragPerTick) / speed);
			return;
		}

		ai.bodyState.knockback = Vector3.zero;

		MobAI mob = ai as MobAI;

		if(mob != null && mob.path.HasWaypoints() && IsOffPath(ai.position, mob.path.GetCurrent()))
			mob.path.Clear();
	}

	private static bool IsOffPath(Vector3 position, Vector3 waypoint){
		float dx = waypoint.x - position.x;
		float dz = waypoint.z - position.z;

		return dx*dx + dz*dz > KNOCKBACK_OFF_PATH*KNOCKBACK_OFF_PATH || Mathf.Abs(waypoint.y - position.y) > 1f;
	}

	/*
	Whether the hitbox can stand at pos without falling deeper than it's allowed to
		Still on the ground: safe. Otherwise the column under the middle of the feet must have known, solid ground within the Fall maxHeight,
		and no liquid on the way. Entities whose pathing enters liquids may walk into liquids, and a liquid within the Fall maxHeight is safe
	*/
	private bool IsSafeStep(AbstractAI ai, Vector3 pos){
		TerrainVision vision = this.definition.terrainVision;
		CastCoord origin = ai.GetCoords();
		float halfX = this.definition.hitbox.x * 0.5f;
		float halfZ = this.definition.hitbox.z * 0.5f;
		int below = Cell(pos.y - 0.01f);
		int maxDrop = this.definition.fall != null ? this.definition.fall.maxHeight : 0;
		int minX = Cell(pos.x - halfX + EPSILON);
		int maxX = Cell(pos.x + halfX - EPSILON);
		int minZ = Cell(pos.z - halfZ + EPSILON);
		int maxZ = Cell(pos.z + halfZ - EPSILON);
		int cx = Cell(pos.x);
		int cz = Cell(pos.z);
		ushort block;

		// Walking into a liquid
		if(!vision.TryGetBlockAt(ai, origin, cx, below + 1, cz, out block) || (NavTables.IsLiquid(block) && !this.entersLiquids))
			return false;

		for(int x=minX; x <= maxX; x++){
			for(int z=minZ; z <= maxZ; z++){
				if(vision.TryGetBlockAt(ai, origin, x, below, z, out block) && NavTables.IsSolid(block))
					return true;
			}
		}

		for(int d=0; d <= maxDrop; d++){
			if(!vision.TryGetBlockAt(ai, origin, cx, below - d, cz, out block))
				return false;
			if(NavTables.IsLiquid(block))
				return this.entersLiquids;
			if(NavTables.IsSolid(block))
				return true;
		}

		return false;
	}

	/*
	Whether a wall it can jump onto is right ahead: the voxel in front of its lowest cell is solid, and within the Jump height
	there is a level with room for the hitbox on top of the wall and headroom above the body to rise there
	*/
	private bool IsJumpableWallAhead(AbstractAI ai, Vector3 dir){
		TerrainVision vision = this.definition.terrainVision;
		CastCoord origin = ai.GetCoords();
		float reach = Mathf.Max(this.definition.hitbox.x, this.definition.hitbox.z) * 0.5f + WALL_LOOKAHEAD;
		Vector3 probe = ai.position + dir * reach;
		int px = Cell(probe.x);
		int pz = Cell(probe.z);
		int cx = Cell(ai.position.x);
		int cz = Cell(ai.position.z);
		int floor = Cell(ai.position.y + 0.01f);
		int bodyCells = Mathf.CeilToInt(this.definition.hitbox.y - 0.01f);
		int height = this.definition.jump.height;
		ushort block;

		if(px == cx && pz == cz)
			return false;
		if(!vision.TryGetBlockAt(ai, origin, px, floor, pz, out block) || !NavTables.IsSolid(block))
			return false;

		for(int k=1; k <= height; k++){
			// Headroom above the body for this rise
			if(!vision.TryGetBlockAt(ai, origin, cx, floor + bodyCells + k - 1, cz, out block) || NavTables.IsSolid(block))
				return false;

			// The wall is still solid at this level: a higher jump is needed
			if(!vision.TryGetBlockAt(ai, origin, px, floor + k, pz, out block))
				return false;
			if(NavTables.IsSolid(block))
				continue;

			// Room for the body on top of the wall
			for(int i=0; i < bodyCells; i++){
				if(!vision.TryGetBlockAt(ai, origin, px, floor + k + i, pz, out block) || NavTables.IsSolid(block) || NavTables.IsLiquid(block))
					return false;
			}

			return true;
		}

		return false;
	}

	// Pushes the body away from MOBs of its chunk closer than the separationRadius
	private Vector3 Separation(AbstractAI ai, float maxPush){
		EntityRegistry registry = ai.GetHandler().registry;
		List<int> slots = registry.GetChunkSlots(ai.chunkPos, EntityType.MOB);
		Vector3 push = Vector3.zero;
		AbstractAI other;
		float radius, dx, dz, sqr, distance, overlap;

		if(slots == null)
			return push;

		for(int i=0; i < slots.Count; i++){
			other = registry.Get(slots[i]);

			if(other == ai || other.markedForDelete || other.brainState.dead)
				continue;
			if(Mathf.Abs(other.position.y - ai.position.y) > this.definition.hitbox.y)
				continue;

			radius = Mathf.Max(this.definition.separationRadius, other.definition.separationRadius);
			dx = ai.position.x - other.position.x;
			dz = ai.position.z - other.position.z;
			sqr = dx*dx + dz*dz;

			if(sqr >= radius*radius)
				continue;

			distance = Mathf.Sqrt(sqr);

			// Same spot: pushed apart in a direction picked by their codes
			if(distance < 0.0001f){
				dx = ai.entityCode > other.entityCode ? 1f : -1f;
				dz = 0f;
				distance = 1f;
			}

			// A sleeping entity won't push back, so this one moves the whole way
			overlap = (radius - Mathf.Min(distance, radius)) * (other.isActive ? 0.5f : 1f);
			push.x += dx / distance * overlap;
			push.z += dz / distance * overlap;
		}

		if(push.sqrMagnitude > maxPush*maxPush)
			push = push.normalized * maxPush;

		return push;
	}

	// Reports blocked when it had an intent and barely moved for BLOCKED_SECONDS
	private void UpdateProgress(AbstractAI ai){
		long now = ai.GetHandler().currentTick;
		float dx, dz;

		if(ai.bodyState.progressTick == long.MinValue){
			ai.bodyState.progressTick = now;
			ai.bodyState.progressPosition = ai.position;
			ai.bodyState.blocked = false;
			return;
		}

		if(now - ai.bodyState.progressTick < this.blockedTicks)
			return;

		dx = ai.position.x - ai.bodyState.progressPosition.x;
		dz = ai.position.z - ai.bodyState.progressPosition.z;

		ai.bodyState.blocked = dx*dx + dz*dz < BLOCKED_DISTANCE*BLOCKED_DISTANCE;
		ai.bodyState.progressTick = now;
		ai.bodyState.progressPosition = ai.position;
	}

	// rotation.y is the yaw in degrees. Forward is (sin yaw, 0, cos yaw)
	private static void TurnTowards(AbstractAI ai, Vector3 dir, float maxDegrees){
		float yaw = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;
		float turned = Mathf.MoveTowardsAngle(ai.rotation.y, yaw, maxDegrees);

		if(turned < 0f)
			turned += 360f;
		else if(turned >= 360f)
			turned -= 360f;

		ai.rotation.y = turned;
	}

	private static bool IsFacing(AbstractAI ai, Vector3 target){
		Vector3 to = target - ai.position;

		if(to.x*to.x + to.z*to.z < 0.0001f)
			return true;

		float yaw = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg;

		return Mathf.Abs(Mathf.DeltaAngle(ai.rotation.y, yaw)) < FACING_TOLERANCE;
	}

	// Voxel that contains a coordinate. Voxels are centered on integers
	private static int Cell(float value){
		return Mathf.FloorToInt(value + 0.5f);
	}
}
