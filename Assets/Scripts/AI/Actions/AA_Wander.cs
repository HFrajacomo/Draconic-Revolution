using System;
using UnityEngine;

/*
Durative: walks around at random, forever (type "Wander")
	Each stride picks a random point at most strideDistance blocks (sideways) from where the stride starts, asks for a path to it and walks it.
	Waypoints farther than strideDistance from the start are cut off, so a stride never takes the entity farther than that, even around obstacles
	After each stride it pauses for a random time between pauseSeconds and pauseSecondsMax. Points it can't reach are replaced by others
	speed: WALK or RUN (the sheet's walking speed, or it × MV_Walk runMultiplier)

	ActionContext: phase (PICK, WAIT, WALK, PAUSE), point (where the stride started), untilTick (end of the pause), counter (failed strides in a row)
*/
[AIDoc("Durative: walks around at random, forever. Each stride is a path to a random point")]
[Serializable]
public class AA_Wander : AIAction{
	[AIDoc("A stride never takes it farther than this from where it started")]
	public float strideDistance;
	[AIDoc("WALK or RUN (Walk speed or its runMultiplier)"), AIEnum("WALK", "RUN")]
	public string speed;
	[AIDoc("Shortest pause after each stride")]
	public float pauseSeconds;
	[AIDoc("Longest pause after each stride")]
	public float pauseSecondsMax;

	[NonSerialized] private bool run;
	[NonSerialized] private int pauseMinTicks;
	[NonSerialized] private int pauseMaxTicks;
	[NonSerialized] private int repathTicks;

	private const int PICK = 0;
	private const int WAIT = 1;
	private const int WALK = 2;
	private const int PAUSE = 3;

	// Failed strides in a row before it pauses instead of trying again right away
	private static readonly int MAX_FAILURES = 3;
	// Nearest point a stride picks, as a fraction of strideDistance
	private static readonly float MIN_STRIDE_FRACTION = 0.25f;
	// Picked points stay this far inside strideDistance, since goals snap to the nearest standable voxel
	private static readonly float GOAL_SNAP_MARGIN = 2f;


	public override void PostDeserialize(EntityDefinition definition){
		PathFollower.Validate(definition, "AA_Wander");

		if(this.strideDistance <= GOAL_SNAP_MARGIN)
			throw new DeserializationErrorException($"[AA_Wander] Entity {definition.name}: strideDistance must be bigger than {GOAL_SNAP_MARGIN}");

		this.run = PathFollower.ParseRun(this.speed, definition.name + ".Wander");
		this.pauseMinTicks = EntityDefinition.SecondsToTicks(this.pauseSeconds);
		this.pauseMaxTicks = Math.Max(this.pauseMinTicks, EntityDefinition.SecondsToTicks(this.pauseSecondsMax));
		this.repathTicks = definition.pathing.repathTicks;
	}

	public override bool IsDurative(){return true;}

	public override ActionStatus OnStart(AbstractAI ai, in EntityEvent cause){
		ai.actionContext.phase = PICK;
		ai.actionContext.counter = 0;
		return ActionStatus.RUNNING;
	}

	public override ActionStatus OnTick(AbstractAI ai){
		MobAI mob = ai as MobAI;
		EntityHandler_Server handler = ai.GetHandler();
		long now = handler.currentTick;

		if(mob == null)
			return ActionStatus.FAIL;

		switch(ai.actionContext.phase){
			case PICK:
				if(now - mob.path.requestTick < this.repathTicks)
					break;

				ai.actionContext.point = ai.position;
				handler.paths.Request(mob, PickPoint(ai.position));
				ai.actionContext.phase = WAIT;
				break;

			case WAIT:
				if(mob.path.status == PathStatus.PENDING)
					break;

				if(mob.path.status == PathStatus.FAILED || !KeepInsideStride(mob)){
					Fail(ai, now);
					break;
				}

				ai.actionContext.phase = WALK;
				goto case WALK;

			case WALK:
				if(ai.bodyState.blocked){
					ai.bodyState.ClearIntent();
					Fail(ai, now);
					break;
				}

				if(!PathFollower.Follow(mob, this.run)){
					ai.actionContext.counter = 0;
					StartPause(ai, now);
				}
				break;

			default:
				if(now >= ai.actionContext.untilTick)
					ai.actionContext.phase = PICK;
				break;
		}

		return ActionStatus.RUNNING;
	}

	public override void OnEnd(AbstractAI ai){
		MobAI mob = ai as MobAI;

		ai.bodyState.ClearIntent();

		if(mob != null)
			ai.GetHandler().paths.Cancel(mob);
	}

	private Vector3 PickPoint(Vector3 origin){
		float angle = UnityEngine.Random.value * Mathf.PI * 2f;
		float maxDistance = this.strideDistance - GOAL_SNAP_MARGIN;
		float distance = UnityEngine.Random.Range(maxDistance * MIN_STRIDE_FRACTION, maxDistance);

		return new Vector3(origin.x + Mathf.Cos(angle) * distance, origin.y, origin.z + Mathf.Sin(angle) * distance);
	}

	// Cuts the path at its first waypoint farther than strideDistance from the start of the stride. False if nothing is left
	private bool KeepInsideStride(MobAI mob){
		Vector3 origin = mob.actionContext.point;
		float limit = this.strideDistance * this.strideDistance;
		float dx, dz;

		for(int i=0; i < mob.path.count; i++){
			dx = mob.path.waypoints[i].x - origin.x;
			dz = mob.path.waypoints[i].z - origin.z;

			if(dx*dx + dz*dz > limit){
				mob.path.count = i;
				break;
			}
		}

		return mob.path.count > 0;
	}

	private void Fail(AbstractAI ai, long now){
		ai.actionContext.counter++;

		if(ai.actionContext.counter >= MAX_FAILURES){
			ai.actionContext.counter = 0;
			StartPause(ai, now);
			return;
		}

		ai.actionContext.phase = PICK;
	}

	private void StartPause(AbstractAI ai, long now){
		ai.bodyState.ClearIntent();
		ai.actionContext.untilTick = now + UnityEngine.Random.Range(this.pauseMinTicks, this.pauseMaxTicks + 1);
		ai.actionContext.phase = PAUSE;
	}
}
