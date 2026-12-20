using UnityEngine;

/*
Shared by the movement actions (Wander, GoToEntity): steers a walking body along its EntityPath
	A waypoint is reached when the feet are on it sideways and at its height (after a fall, once the body landed)
	The body does the rest: it jumps when the next waypoint is higher and walks off edges towards lower ones (see WalkerBody)
*/
public static class PathFollower{
	// Sideways distance to a waypoint that counts as being on it
	private static readonly float ARRIVE_DISTANCE = 0.2f;
	// Height difference to a waypoint that counts as being on it
	private static readonly float ARRIVE_HEIGHT = 0.6f;

	// Sets the intent towards the next waypoint. Returns false when the path has no waypoints left
	public static bool Follow(MobAI ai, bool run){
		EntityPath path = ai.path;
		Vector3 waypoint;

		while(path.HasWaypoints()){
			waypoint = path.GetCurrent();

			if(IsOn(ai.position, waypoint)){
				path.index++;
				continue;
			}

			ai.bodyState.SetIntent(waypoint, run);
			return true;
		}

		return false;
	}

	public static bool IsOn(Vector3 position, Vector3 waypoint){
		float dx = waypoint.x - position.x;
		float dz = waypoint.z - position.z;

		return dx*dx + dz*dz <= ARRIVE_DISTANCE*ARRIVE_DISTANCE && Mathf.Abs(waypoint.y - position.y) < ARRIVE_HEIGHT;
	}

	// Speed names of movement actions: WALK or RUN (the sheet's walking speed, or it × MV_Walk runMultiplier)
	public static bool ParseRun(string speed, string context){
		if(string.IsNullOrEmpty(speed) || speed == "WALK")
			return false;
		if(speed == "RUN")
			return true;

		throw new DeserializationErrorException($"[PathFollower] {context}: speed must be WALK or RUN, not {speed}");
	}

	// Checks that a movement action is used by an entity that can follow paths
	public static void Validate(EntityDefinition definition, string action){
		if(definition.type != EntityType.MOB || !(definition.body is WalkerBody))
			throw new DeserializationErrorException($"[{action}] Entity {definition.name}: only MOBs with a WalkerBody can use {action}");
		if(!definition.hasPathing)
			throw new DeserializationErrorException($"[{action}] Entity {definition.name} needs a pathing profile to use {action}");
	}
}
