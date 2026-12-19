using System;
using UnityEngine;

/*
Durative: follows the brain's target (SetTarget) and holds at stopDistance, facing it (type "GoToEntity")
	When the target is on the same level, in sight and the ground between them is flat and open, it walks straight at it.
	Otherwise it follows a path, asking for a new one every repathSeconds (PathingProfile) while the target moved more than REPATH_DISTANCE from its end
	Fails when the target is gone, or when it didn't get closer to it for giveUpSeconds (unreachable)
	speed: WALK or RUN (the sheet's walking speed, or it × MV_Walk runMultiplier)

	ActionContext: untilTick (when it gives up), value (closest distance reached so far), counter (ticks until walking straight is allowed again)
*/
[AIDoc("Durative: follows the brain's target and holds at stopDistance, facing it. Fails when it's gone or unreachable")]
[Serializable]
public class AA_GoToEntity : AIAction{
	[AIDoc("WALK or RUN (Walk speed or its runMultiplier)"), AIEnum("WALK", "RUN")]
	public string speed;
	[AIDoc("Holds this far from the target, facing it")]
	public float stopDistance;
	[AIDoc("Gives up when it didn't get closer for this long (unreachable)")]
	public float giveUpSeconds;

	[NonSerialized] private bool run;
	[NonSerialized] private int giveUpTicks;
	[NonSerialized] private int repathTicks;

	// The target moved this far from the end of the path: a new one is needed
	private static readonly float REPATH_DISTANCE = 2f;
	// Getting this much closer resets the give up timer
	private static readonly float PROGRESS_DISTANCE = 0.5f;
	// Farthest target it walks straight at
	private static readonly float STRAIGHT_RANGE = 12f;
	// Seen this recently counts as in sight for walking straight
	private static readonly float STRAIGHT_SIGHT_SECONDS = 0.5f;
	// Walking straight is turned off for this long after the body got blocked doing it
	private static readonly float STRAIGHT_COOLDOWN_SECONDS = 2f;
	// Height difference to the target that still counts as the same level
	private static readonly float SAME_LEVEL = 0.6f;
	// Height difference to the target it may hold at
	private static readonly float HOLD_HEIGHT = 1.5f;
	// Goals are lifted a little, so the feet of players (slightly under the ground's top) fall in the voxel above the ground
	private static readonly float GOAL_LIFT = 0.25f;

	[NonSerialized] private int straightSightTicks;
	[NonSerialized] private int straightCooldownTicks;


	public override void PostDeserialize(EntityDefinition definition){
		PathFollower.Validate(definition, "AA_GoToEntity");

		this.run = PathFollower.ParseRun(this.speed, definition.name + ".GoToEntity");
		this.giveUpTicks = Math.Max(1, EntityDefinition.SecondsToTicks(this.giveUpSeconds));
		this.repathTicks = definition.pathing.repathTicks;
		this.straightSightTicks = EntityDefinition.SecondsToTicks(STRAIGHT_SIGHT_SECONDS);
		this.straightCooldownTicks = EntityDefinition.SecondsToTicks(STRAIGHT_COOLDOWN_SECONDS);

		if(this.stopDistance < 0f)
			this.stopDistance = 0f;
	}

	public override bool IsDurative(){return true;}

	public override ActionStatus OnStart(AbstractAI ai, in EntityEvent cause){
		if(ai.brainState.GetValidTarget() == null || !(ai is MobAI))
			return ActionStatus.FAIL;

		ai.actionContext.untilTick = ai.GetHandler().currentTick + this.giveUpTicks;
		ai.actionContext.value = float.MaxValue;
		ai.actionContext.counter = 0;
		return ActionStatus.RUNNING;
	}

	public override ActionStatus OnTick(AbstractAI ai){
		MobAI mob = (MobAI)ai;
		AbstractAI target = ai.brainState.GetValidTarget();
		EntityHandler_Server handler = ai.GetHandler();
		long now = handler.currentTick;
		Vector3 goal, delta;
		float distance;

		if(target == null)
			return ActionStatus.FAIL;

		goal = target.position;
		delta = goal - ai.position;
		distance = Mathf.Sqrt(delta.x*delta.x + delta.z*delta.z);

		if(ai.actionContext.counter > 0)
			ai.actionContext.counter--;

		// Unreachable for too long
		if(distance < ai.actionContext.value - PROGRESS_DISTANCE){
			ai.actionContext.value = distance;
			ai.actionContext.untilTick = now + this.giveUpTicks;
		}

		if(now >= ai.actionContext.untilTick)
			return ActionStatus.FAIL;

		// Close enough: holds, facing it
		if(distance <= this.stopDistance && Mathf.Abs(delta.y) < HOLD_HEIGHT){
			ai.bodyState.SetFacing(goal);
			ai.actionContext.value = distance;
			ai.actionContext.untilTick = now + this.giveUpTicks;
			return ActionStatus.RUNNING;
		}

		// Walking straight got stuck: the path takes over for a while
		if(ai.bodyState.blocked && !mob.path.HasWaypoints()){
			ai.bodyState.ClearIntent();
			ai.actionContext.counter = this.straightCooldownTicks;
		}

		if(ai.actionContext.counter == 0 && CanWalkStraight(ai, goal, distance, delta.y, now)){
			ai.bodyState.SetIntent(goal, this.run);
			return ActionStatus.RUNNING;
		}

		// Path
		if(NeedsPath(mob, goal) && mob.path.status != PathStatus.PENDING && now - mob.path.requestTick >= this.repathTicks)
			handler.paths.Request(mob, new Vector3(goal.x, goal.y + GOAL_LIFT, goal.z));

		if(mob.path.HasWaypoints() && ai.bodyState.blocked){
			mob.path.Clear();
			ai.bodyState.ClearIntent();
		}

		if(!PathFollower.Follow(mob, this.run))
			ai.bodyState.SetFacing(goal);

		return ActionStatus.RUNNING;
	}

	public override void OnEnd(AbstractAI ai){
		ai.bodyState.ClearIntent();
		ai.GetHandler().paths.Cancel((MobAI)ai);
	}

	private bool NeedsPath(MobAI mob, Vector3 goal){
		EntityPath path = mob.path;
		float dx, dz;

		if(path.status == PathStatus.NONE || path.status == PathStatus.FAILED || path.IsFinished())
			return true;

		dx = goal.x - path.goal.x;
		dz = goal.z - path.goal.z;

		return dx*dx + dz*dz > REPATH_DISTANCE*REPATH_DISTANCE || Mathf.Abs(goal.y + GOAL_LIFT - path.goal.y) > REPATH_DISTANCE;
	}

	/*
	Whether it can walk straight at the target: same level, close, seen a moment ago,
	and every half block of the way has room for the body right above solid ground. Holes are left to the path, which knows where it can come back up
	*/
	private bool CanWalkStraight(AbstractAI ai, Vector3 goal, float distance, float dy, long now){
		TerrainReader terrain = ai.GetHandler().terrain;
		int bodyCells = Mathf.CeilToInt(ai.definition.hitbox.y - 0.01f);
		int floor = Cell(ai.position.y + 0.01f);
		int steps, x, z;
		float t;
		ushort block;

		if(Mathf.Abs(dy) > SAME_LEVEL || distance > STRAIGHT_RANGE)
			return false;
		if(now - ai.brainState.targetLastSeenTick > this.straightSightTicks)
			return false;

		steps = Mathf.CeilToInt(distance * 2f);

		for(int i=1; i <= steps; i++){
			t = (float)i / steps;
			x = Cell(Mathf.Lerp(ai.position.x, goal.x, t));
			z = Cell(Mathf.Lerp(ai.position.z, goal.z, t));

			for(int k=0; k < bodyCells; k++){
				if(!terrain.TryGetBlock(x, floor + k, z, out block) || NavTables.IsSolid(block) || NavTables.IsLiquid(block))
					return false;
			}

			if(!terrain.TryGetBlock(x, floor - 1, z, out block) || !NavTables.IsSolid(block))
				return false;
		}

		return true;
	}

	private static int Cell(float value){
		return Mathf.FloorToInt(value + 0.5f);
	}
}
