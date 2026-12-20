using System;
using UnityEngine;

/*
A small thrown object (dropped items): falls, slides, hits walls, rests on the ground and floats on liquids
	JSON values are per second and are converted to the tick rate when loaded
	The terrain is only checked when the body enters another voxel or is asked to (bodyState.refresh), using the TerrainVision of the definition

	Collision flags, from CastCoord.TestEntityCollision and the liquid tests:
	1: entered a solid voxel going X+   2: going X-   4: going Z+   8: going Z-   16: going up
	32: inside a liquid with no liquid above (floats on its surface)
	64: inside a liquid with liquid above (rises)
	128: a solid voxel appeared where the body is (pushed one voxel up)
*/
[AIDoc("A small thrown object: falls, hits walls, rests on the ground and floats on liquids")]
[Serializable]
public class ProjectileBody : EntityBody{
	[AIDoc("Downward acceleration in blocks/s²")]
	public float gravity;
	[AIDoc("Fastest it can fall, in blocks/s")]
	public float maxFallSpeed;
	[AIDoc("Upward acceleration while inside a liquid column, in blocks/s²")]
	public float buoyancy;
	[AIDoc("Fastest it can rise in a liquid, in blocks/s")]
	public float maxRiseSpeed;
	[AIDoc("Fraction of its sideways speed kept after one second in a liquid (drag)")]
	public float liquidSpeedKeptPerSecond;
	[AIDoc("Launch vectors are in blocks per tick of this rate")]
	public float launchVectorRate;
	[AIDoc("Height above the voxel center it rests at")]
	public float restHeight;
	[AIDoc("How far it's pushed back out of a wall it flew into, from the wall voxel center")]
	public float wallPushback;
	[AIDoc("Height above the liquid voxel center it floats at")]
	public float floatHeight;

	// Converted to ticks
	[NonSerialized] private float gravityPerTick;
	[NonSerialized] private float maxFallPerTick;
	[NonSerialized] private float buoyancyPerTick;
	[NonSerialized] private float maxRisePerTick;
	[NonSerialized] private float liquidDragPerTick;
	[NonSerialized] private float launchScale;
	[NonSerialized] private TerrainVision terrainVision;


	public override void PostDeserialize(EntityDefinition definition){
		float rate = TimeOfDay.tickRate;

		this.gravityPerTick = this.gravity / (rate * rate);
		this.maxFallPerTick = this.maxFallSpeed / rate;
		this.buoyancyPerTick = this.buoyancy / (rate * rate);
		this.maxRisePerTick = this.maxRiseSpeed / rate;
		this.liquidDragPerTick = Mathf.Pow(Mathf.Clamp01(this.liquidSpeedKeptPerSecond), 1f / rate);
		this.launchScale = this.launchVectorRate / rate;
		this.terrainVision = definition.terrainVision;

		if(this.terrainVision == null)
			throw new DeserializationErrorException($"[ProjectileBody] Entity {definition.name} needs a terrainVision to use a ProjectileBody");
	}

	public override void Initialize(AbstractAI ai, Vector3 launch){
		ai.bodyState.velocity = launch * this.launchScale;
		ai.bodyState.gravity = Vector3.zero;
		ai.bodyState.refresh = true;
	}

	public override bool IsActive(AbstractAI ai){
		return !ai.bodyState.resting || ai.bodyState.refresh;
	}

	public override void Step(AbstractAI ai){
		CastCoord now;

		if(!ai.bodyState.hasCoord){
			ai.bodyState.coord = ai.GetCoords();
			ai.bodyState.lastCoord = ai.bodyState.coord;
			ai.bodyState.hasCoord = true;
			ai.bodyState.refresh = true;
		}

		if(!ai.bodyState.resting){
			ai.position += ai.bodyState.velocity + ai.bodyState.gravity;
			ai.rotation = ai.bodyState.velocity.normalized;

			if(ai.bodyState.inLiquidColumn){
				ai.bodyState.velocity *= this.liquidDragPerTick;
				ai.bodyState.gravity.y += this.buoyancyPerTick;

				if(ai.bodyState.gravity.y > this.maxRisePerTick)
					ai.bodyState.gravity.y = this.maxRisePerTick;
			}
			else{
				ai.bodyState.gravity.y -= this.gravityPerTick;

				if(ai.bodyState.gravity.y < -this.maxFallPerTick)
					ai.bodyState.gravity.y = -this.maxFallPerTick;
			}
		}

		now = ai.GetCoords();

		if(!CastCoord.Eq(now, ai.bodyState.coord)){
			ai.bodyState.lastCoord = ai.bodyState.coord;
			ai.bodyState.coord = now;
		}
		else if(!ai.bodyState.refresh){
			return;
		}

		ai.bodyState.refresh = false;
		CheckTerrain(ai);
	}

	private void CheckTerrain(AbstractAI ai){
		ushort contained = this.terrainVision.GetBlock(ai, ai.bodyState.coord, 0, 0, 0);
		int flag = 0;

		if(VoxelLoader.CheckSolid(contained)){
			flag = CastCoord.TestEntityCollision(ai.bodyState.coord, ai.bodyState.lastCoord);
		}
		else if(VoxelLoader.CheckLiquid(contained)){
			if(VoxelLoader.CheckLiquid(this.terrainVision.GetBlock(ai, ai.bodyState.coord, 0, 1, 0)))
				flag = 64;
			else
				flag = 32;
		}

		if(flag > 0){
			ApplyCollision(ai, flag);
			return;
		}

		ai.bodyState.inLiquidColumn = false;

		if(VoxelLoader.CheckSolid(this.terrainVision.GetBlock(ai, ai.bodyState.coord, 0, -1, 0))){
			Land(ai, Round(ai.position.y) + this.restHeight);
		}
		else if(ai.bodyState.resting){
			ai.bodyState.resting = false;
			ai.events.Push(new EntityEvent(EntityEventType.BODY_AIRBORNE));
		}
	}

	private void ApplyCollision(AbstractAI ai, int flag){
		if((flag & 32) > 0){
			ai.bodyState.inLiquidColumn = false;
			Land(ai, Round(ai.position.y) + this.floatHeight);
			return;
		}

		if((flag & 64) > 0){
			ai.bodyState.inLiquidColumn = true;

			if(ai.bodyState.resting){
				ai.bodyState.resting = false;
				ai.events.Push(new EntityEvent(EntityEventType.BODY_AIRBORNE));
			}

			return;
		}

		if((flag & 1) > 0){
			ai.position.x = Round(ai.position.x) - this.wallPushback;
			ai.bodyState.velocity.x = 0;
		}
		if((flag & 2) > 0){
			ai.position.x = Round(ai.position.x) + this.wallPushback;
			ai.bodyState.velocity.x = 0;
		}
		if((flag & 4) > 0){
			ai.position.z = Round(ai.position.z) - this.wallPushback;
			ai.bodyState.velocity.z = 0;
		}
		if((flag & 8) > 0){
			ai.position.z = Round(ai.position.z) + this.wallPushback;
			ai.bodyState.velocity.z = 0;
		}
		if((flag & 16) > 0){
			ai.position.y = Round(ai.position.y) - this.wallPushback;
			ai.bodyState.velocity.y = 0;
		}
		if((flag & 128) > 0){
			ai.position.y += 1;
		}

		// The body was pushed out of the voxel: its new place is checked in the next step
		ai.bodyState.refresh = true;
	}

	private void Land(AbstractAI ai, float y){
		ai.position.y = y;
		ai.bodyState.velocity = Vector3.zero;
		ai.bodyState.gravity = Vector3.zero;
		ai.bodyState.inLiquidColumn = false;

		if(!ai.bodyState.resting){
			ai.bodyState.resting = true;
			ai.events.Push(new EntityEvent(EntityEventType.BODY_LANDED));
		}
	}

	private static float Round(float value){
		return (int)Math.Round(value, MidpointRounding.AwayFromZero);
	}
}
