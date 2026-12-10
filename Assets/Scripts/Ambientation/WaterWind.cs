using UnityEngine;

/*
Client only. Moves the Water shader with the wind (see WaterWind.hlsl). Owned and updated every frame by the GlobalWindHandler.

Anything that moves along the wind is integrated here: offset += velocity * deltaTime. A shader computing time * windDirection
would jump whenever the wind turns, by as much as the time that has passed, so the water's patterns would race after a long session.
Offsets are kept in UV units in [0, 1) (the normal map repeats every 1), in double precision, so they never lose precision and wrap without a jump.

Its tuning lives on the water material (the WATER material of the chunks) and is read every frame, so it can be tuned in play mode:
	_Normal_Tiling   repeats of the normal map per block
	_Flow_Speed_A    blocks per second layer A moves at full wind
	_Flow_Speed_B    blocks per second layer B moves at full wind
	_Flow_Idle       blocks per second both layers drift with no wind
	_Fall_Speed      blocks per second the normal map of side faces falls
	_Fall_Stretch    vertical scale of the normal map of side faces (below 1 stretches it into streaks)
The results go out as shader globals, so the material asset is never written at runtime
*/
public class WaterWind{
	private Material water;

	// Offsets of the two normal map layers, in UV units in [0, 1)
	private double flowAX, flowAY, flowBX, flowBY;
	// Offset of the falling normal map of side faces, in UV units in [0, 1). Constant speed, but integrated like the others so it stays exact in long sessions
	private double fall;

	private static readonly int FLOW_ID = Shader.PropertyToID("_Water_Flow");
	private static readonly int WIND_ID = Shader.PropertyToID("_Water_Wind");
	private static readonly int NORMAL_TILING_ID = Shader.PropertyToID("_Normal_Tiling");
	private static readonly int FLOW_SPEED_A_ID = Shader.PropertyToID("_Flow_Speed_A");
	private static readonly int FLOW_SPEED_B_ID = Shader.PropertyToID("_Flow_Speed_B");
	private static readonly int FLOW_IDLE_ID = Shader.PropertyToID("_Flow_Idle");
	private static readonly int FALL_ID = Shader.PropertyToID("_Water_Fall");
	private static readonly int FALL_SPEED_ID = Shader.PropertyToID("_Fall_Speed");
	private static readonly int FALL_STRETCH_ID = Shader.PropertyToID("_Fall_Stretch");

	// Used while the water material is unknown or lacks the property. Must follow the defaults of Water.shadergraph
	private static readonly float DEFAULT_NORMAL_TILING = 0.5f;
	private static readonly float DEFAULT_FLOW_SPEED_A = 0.6f;
	private static readonly float DEFAULT_FLOW_SPEED_B = 0.35f;
	private static readonly float DEFAULT_FLOW_IDLE = 0.05f;
	private static readonly float DEFAULT_FALL_SPEED = 1.5f;
	private static readonly float DEFAULT_FALL_STRETCH = 0.35f;

	// Layer B is this much denser than layer A and moves this many degrees off the wind, so the two layers never line up. LAYER_B_SCALE must follow WATER_LAYER_B_SCALE in WaterWind.hlsl
	private static readonly float LAYER_B_SCALE = 1.37f;
	private static readonly float LAYER_B_ANGLE = 30f;

	// Directions of the idle drift. Fixed, so it never spins the way a normalized wind direction does when the wind crosses zero
	private static readonly Vector2 IDLE_DIRECTION_A = new Vector2(0.8f, 0.6f);
	private static readonly Vector2 IDLE_DIRECTION_B = new Vector2(-0.6f, 0.8f);

	public void SetMaterial(Material water){
		this.water = water;
	}

	// wind is the GlobalWindHandler's resistant wind (wind / MAX_GLOBAL_WIND_POWER)
	public void Update(Vector2 wind, float deltaTime){
		float tiling = GetFloat(NORMAL_TILING_ID, DEFAULT_NORMAL_TILING);
		float speedA = GetFloat(FLOW_SPEED_A_ID, DEFAULT_FLOW_SPEED_A);
		float speedB = GetFloat(FLOW_SPEED_B_ID, DEFAULT_FLOW_SPEED_B);
		float idle = GetFloat(FLOW_IDLE_ID, DEFAULT_FLOW_IDLE);
		float fallSpeed = GetFloat(FALL_SPEED_ID, DEFAULT_FALL_SPEED);
		float fallStretch = GetFloat(FALL_STRETCH_ID, DEFAULT_FALL_STRETCH);

		// Velocities in blocks per second
		Vector2 velocityA = wind * speedA + IDLE_DIRECTION_A * idle;
		Vector2 velocityB = Rotate(wind, LAYER_B_ANGLE) * speedB + IDLE_DIRECTION_B * idle;

		// Blocks to UV units: the layers repeat every 1/tiling blocks
		double scaleA = (double)tiling * deltaTime;
		double scaleB = (double)tiling * LAYER_B_SCALE * deltaTime;

		this.flowAX = Wrap(this.flowAX + velocityA.x * scaleA);
		this.flowAY = Wrap(this.flowAY + velocityA.y * scaleA);
		this.flowBX = Wrap(this.flowBX + velocityB.x * scaleB);
		this.flowBY = Wrap(this.flowBY + velocityB.y * scaleB);

		// Side faces: V runs up the face at tiling * stretch per block (see WaterSideUV)
		this.fall = Wrap(this.fall + (double)fallSpeed * tiling * fallStretch * deltaTime);

		Shader.SetGlobalVector(FLOW_ID, new Vector4((float)this.flowAX, (float)this.flowAY, (float)this.flowBX, (float)this.flowBY));
		Shader.SetGlobalVector(WIND_ID, new Vector4(wind.x, wind.y, wind.magnitude, 0f));
		Shader.SetGlobalVector(FALL_ID, new Vector4((float)this.fall, 0f, 0f, 0f));
	}

	private float GetFloat(int id, float fallback){
		if(this.water == null || !this.water.HasProperty(id))
			return fallback;

		return this.water.GetFloat(id);
	}

	// Brings a UV offset into [0, 1). The normal map repeats every 1, so the wrap is invisible
	private double Wrap(double value){
		return value - System.Math.Floor(value);
	}

	private Vector2 Rotate(Vector2 v, float degrees){
		float radians = degrees * Mathf.Deg2Rad;
		float cos = Mathf.Cos(radians);
		float sin = Mathf.Sin(radians);

		return new Vector2(v.x * cos - v.y * sin, v.x * sin + v.y * cos);
	}
}
