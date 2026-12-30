using System.Collections.Generic;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine;

public class GlobalWindHandler{
	private CloudLayer clouds;

	// Sky Test (F10, Debug Mode): stops the cloud writes below, so HDRP's sky hash stays the same between Sky Commits. See SkyDiagnostics
	public bool freezeCloudWind = false;

	// Moves the Water shader with the wind (see WaterWind)
	private WaterWind waterWind = new WaterWind();

	private Vector2 globalWind = Vector2.zero;
	private Vector2 globalResistantWind = Vector2.zero;

	private bool isRainOn = false;
	private bool snapWind = true;

	// Gust blowing now, from 0 (none) to 1 (peak of the strongest)
	private float gustLevel = 0f;

	// How wet the world is, from 0 to RAIN_TICKS. A float advanced by real time, so the rain transition is smooth and doesn't depend on the frame rate
	private float currentTick = 0f;

	/*
	v[0] = Resistant Wind X, soft-limited for the vertex shaders (see SoftLimitWind)
	v[1] = Resistant Wind Z, soft-limited for the vertex shaders (see SoftLimitWind)
	v[2] = Transition to rain [0-1]
	v[3] = Is Raining [0 or 1]
	*/
	private Vector4 windShaderInformation;

	private static readonly int RAIN_TICKS = 1500;
	private static readonly float RAIN_TICKS_PER_SECOND = TimeOfDay.ticksForMinute;

	// Time constant (seconds) of the smoothing applied to the wind vector. Any leftover discontinuity (a forced time change) becomes a short glide
	private static readonly float WIND_SMOOTHING_TIME = 0.3f;

	// The weather noise repeats every NOISE_PERIOD units, so its inputs are wrapped in double precision before being cast to float
	private static readonly double NOISE_PERIOD = 256.0;

	private static readonly float MAX_GLOBAL_WIND_POWER = 20f;

	// Direction: game minutes per noise cell of the octave that turns the wind (one game minute is 2 real seconds, so ~2 real minutes) and its swing in degrees
	private static readonly double WIND_DIRECTION_MINUTES = 60.0;
	private static readonly float WIND_DIRECTION_SWING = 270f;
	// Direction: slow octave that moves the prevailing heading around the whole circle (~16 real minutes per noise cell)
	private static readonly double WIND_DRIFT_MINUTES = 480.0;
	private static readonly float WIND_DRIFT_SWING = 540f;
	// Sustained strength: game minutes per noise cell (~7.5 real minutes) and the share of MAX_GLOBAL_WIND_POWER left in the calmest moments
	private static readonly double WIND_STRENGTH_MINUTES = 225.0;
	private static readonly float MIN_WIND_STRENGTH = 0.1f;
	// Keeps the noise rows off whole numbers, where the noise would return to 0 (and the wind to the same heading) at every cell
	private static readonly double WIND_ROW_OFFSET = 0.5;

	/*
	Gusts: real time is cut into slots of GUST_SLOT_SECONDS, and every slot rolls (from the World Seed) whether it holds a gust,
	so all clients see the same gusts. The chance makes them come every GUST_INTERVAL_CALM seconds on average in weak wind
	and every GUST_INTERVAL_STRONG seconds in strong wind or rain. A gust always ends inside its slot
	*/
	private static readonly float GUST_SLOT_SECONDS = 5f;
	private static readonly float GUST_INTERVAL_CALM = 15f;
	private static readonly float GUST_INTERVAL_STRONG = 10f;
	// Seconds the gust takes to build up and to fade away
	private static readonly float GUST_RISE = 1f;
	private static readonly float GUST_FALL = 2f;
	private static readonly float GUST_DURATION = GUST_RISE + GUST_FALL;
	// Strength a full gust adds, as a share of the sustained strength. Each gust rolls its own power between GUST_MIN_POWER and 1 of it
	private static readonly float GUST_POWER = 0.6f;
	private static readonly float GUST_MIN_POWER = 0.7f;
	// Most degrees a gust turns the wind away from its heading
	private static readonly float GUST_VEER = 20f;

	/*
	Wind of the vertex shaders (_Global_Wind_And_Rain.xy, see SoftLimitWind). They were made for a wind from 0 to 1, but rain and gusts take
	globalResistantWind up to 3.2, where the Leaves graph's sway exponent, lerp(0.7, 0.3, max(wind.x, wind.y)), turns negative past 1.75
	and stretches the leaves over tens of blocks. Up to the knee the wind is unchanged, then it eases toward the limit
	*/
	private static readonly float SHADER_WIND_KNEE = 0.8f;
	private static readonly float SHADER_WIND_LIMIT = 1.25f;

	private static readonly int CLOUD_LAYER_ANGLE_DIFF = 40;
	private static readonly int MAX_CLOUD_MOVEMENT = 300;

	public GlobalWindHandler(CloudLayer cl){
		this.clouds = cl;
		Shader.SetGlobalFloat("_Total_Rain_Ticks", (float)RAIN_TICKS);
	}

	/*
	Wind of the vertex shaders where there is no game session, like the stages behind menus: a steady breeze and no rain. The globals outlive the Game scene,
	so without it a menu would stay as wet and windy as the world the player left. wind is as in windShaderInformation, from 0 to SHADER_WIND_LIMIT
	*/
	public static void SetStillWeather(Vector2 wind){
		Shader.SetGlobalFloat("_Total_Rain_Ticks", (float)RAIN_TICKS);
		Shader.SetGlobalVector("_Global_Wind_And_Rain", new Vector4(wind.x, wind.y, 0f, 0f));
	}

	public void InitRain(bool isRaining){
		if(isRaining){
			this.currentTick = RAIN_TICKS;
			this.isRainOn = true;
		}
		else{
			this.currentTick = 0f;
			this.isRainOn = false;
		}

		this.snapWind = true;
	}

	// Material whose tuning the water wind reads (the WATER material of the chunks)
	public void SetWaterMaterial(Material water){
		this.waterWind.SetMaterial(water);
	}

	// How wet the world is, from 0 to 1. The voxel shaders draw rain with the same value
	public float GetWetness(){return this.currentTick / RAIN_TICKS;}

	public float GetMaxWindPower(){return MAX_GLOBAL_WIND_POWER;}
	public Vector2 GetGlobalWind(){return this.globalWind;}
	public Vector2 GetGlobalWindResistant(){return this.globalResistantWind;}
	public float GetGustLevel(){return this.gustLevel;}

	/*
	Runs every frame. worldMinutes is TimeOfDay.GetWorldMinutes(), a continuous clock that never steps, so the wind (and the clouds) can never jump.
	The noise rows only depend on the World Seed: a new day doesn't swap the wind field, the clock simply keeps moving along it.
	The wind is a direction, a sustained strength and gusts on top of it, each with its own pace. Rain doubles the strength, gusts included.
	The shaders get a soft-limited copy of the wind (see SoftLimitWind), while the water keeps the full one
	*/
	public void UpdateWind(double worldMinutes, float deltaTime, bool isRaining){
		float cloudSpeed, cloudAngle;

		cloudSpeed = NoiseMaker.NormalizedWeatherNoise1D(WrapNoise(worldMinutes * GenerationSeed.windCloudStep + (double)World.worldSeed * GenerationSeed.windNoiseStep3)) * MAX_CLOUD_MOVEMENT/2;
		cloudAngle = Mathf.Lerp(0, 360, NoiseMaker.NormalizedWeatherNoise1D(WrapNoise(worldMinutes * GenerationSeed.windCloudOrientStep)));

		// Check if started/stopped raining. currentTick is how wet the world is, so it keeps its value and only changes direction
		this.isRainOn = isRaining;

		// Advance rain tick
		if(this.isRainOn)
			this.currentTick = Mathf.Min(this.currentTick + deltaTime * RAIN_TICKS_PER_SECOND, RAIN_TICKS);
		else
			this.currentTick = Mathf.Max(this.currentTick - deltaTime * RAIN_TICKS_PER_SECOND, 0f);


		// Rain Modifier. Follows the rain transition both ways, so the wind calms down as the rain fades instead of at once
		float rainWind = Mathf.Lerp(1, 2, this.currentTick/RAIN_TICKS);
		cloudSpeed *= rainWind;

		float gustEnvelope, gustVeer, gustPower;
		GetGust(worldMinutes, rainWind, out gustEnvelope, out gustVeer, out gustPower);
		this.gustLevel = gustEnvelope * gustPower;

		float angle = GetDirection(worldMinutes) + gustVeer * gustEnvelope;
		float strength = GetSustainedStrength(worldMinutes) * (1f + GUST_POWER * gustPower * gustEnvelope) * MAX_GLOBAL_WIND_POWER * rainWind;

		Vector2 targetWind = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * strength;

		if(this.snapWind){
			this.globalWind = targetWind;
			this.snapWind = false;
		}
		else{
			this.globalWind = Vector2.Lerp(this.globalWind, targetWind, 1f - Mathf.Exp(-deltaTime / WIND_SMOOTHING_TIME));
		}

		this.globalResistantWind = this.globalWind / MAX_GLOBAL_WIND_POWER;

		Vector2 shaderWind = SoftLimitWind(this.globalResistantWind);
		this.windShaderInformation = new Vector4(shaderWind.x, shaderWind.y, this.currentTick, ConvertBool(this.isRainOn));

		Shader.SetGlobalVector("_Global_Wind_And_Rain", this.windShaderInformation);

		this.waterWind.Update(this.globalResistantWind, deltaTime);
	
		// Sets Cloud Info
		if(!this.freezeCloudWind)
			SetCloudWind(this.clouds, cloudSpeed, cloudAngle);
	}

	// Moves both cloud layers. angle is in degrees. The second layer is slower and goes its own way
	private static void SetCloudWind(CloudLayer clouds, float speed, float angle){
		SetWindParameter(clouds.layerA.scrollSpeed, speed);
		SetWindParameter(clouds.layerB.scrollSpeed, speed*.9f);
		SetWindParameter(clouds.layerA.scrollOrientation, angle);
		SetWindParameter(clouds.layerB.scrollOrientation, GetAngle(angle, CLOUD_LAYER_ANGLE_DIFF));
	}

	/*
	Wind length kept up to SHADER_WIND_KNEE, then eased toward SHADER_WIND_LIMIT with an exponential that starts with the same slope,
	so the sway never snaps (1.0 -> 0.96, 1.6 -> 1.17, 3.2 -> 1.25). The direction is kept
	*/
	private static Vector2 SoftLimitWind(Vector2 wind){
		float length = wind.magnitude;

		if(length <= SHADER_WIND_KNEE)
			return wind;

		float range = SHADER_WIND_LIMIT - SHADER_WIND_KNEE;
		float limited = SHADER_WIND_KNEE + range * (1f - Mathf.Exp(-(length - SHADER_WIND_KNEE) / range));

		return wind * (limited / length);
	}

	// Heading of the wind in radians: a fast octave that turns it and a slow one that moves the prevailing heading
	private float GetDirection(double minutes){
		float fast = NoiseMaker.WeatherNoise(WrapNoise(minutes / WIND_DIRECTION_MINUTES), GetSeedRow(GenerationSeed.windDirectionSeedStep));
		float drift = NoiseMaker.WeatherNoise(WrapNoise(minutes / WIND_DRIFT_MINUTES), GetSeedRow(GenerationSeed.windDriftSeedStep));

		return (fast * WIND_DIRECTION_SWING + drift * WIND_DRIFT_SWING) * Mathf.Deg2Rad;
	}

	// Strength of the wind without gusts and rain, from MIN_WIND_STRENGTH to 1
	private float GetSustainedStrength(double minutes){
		float noise = NoiseMaker.WeatherNoise(WrapNoise(minutes / WIND_STRENGTH_MINUTES), GetSeedRow(GenerationSeed.windStrengthSeedStep));

		return Mathf.Lerp(MIN_WIND_STRENGTH, 1f, Mathf.Clamp01(0.5f + noise));
	}

	/*
	Gust of the current slot. envelope goes from 0 to 1 and back over the gust, veer (radians) turns the heading and power scales GUST_POWER.
	The strength that sets the chance is read at the start of the slot, so a slot never changes its mind while the sustained strength moves
	*/
	private void GetGust(double minutes, float rainWind, out float envelope, out float veer, out float power){
		envelope = 0f;
		veer = 0f;
		power = 0f;

		double seconds = minutes * TimeOfDay.MINUTE_SECONDS;
		double slotIndex = System.Math.Floor(seconds / GUST_SLOT_SECONDS);
		double slotStartSeconds = slotIndex * GUST_SLOT_SECONDS;
		int slot = (int)(long)slotIndex;

		float strength = GetSustainedStrength(slotStartSeconds / TimeOfDay.MINUTE_SECONDS) * rainWind;
		float interval = Mathf.Lerp(GUST_INTERVAL_CALM, GUST_INTERVAL_STRONG, Mathf.Clamp01(strength));

		if(NoiseMaker.WindRoll(slot, 0) >= GUST_SLOT_SECONDS / interval)
			return;

		float start = NoiseMaker.WindRoll(slot, 1) * (GUST_SLOT_SECONDS - GUST_DURATION);
		float t = (float)(seconds - slotStartSeconds) - start;

		if(t <= 0f || t >= GUST_DURATION)
			return;

		if(t < GUST_RISE)
			envelope = Mathf.SmoothStep(0f, 1f, t / GUST_RISE);
		else
			envelope = Mathf.SmoothStep(1f, 0f, (t - GUST_RISE) / GUST_FALL);

		power = Mathf.Lerp(GUST_MIN_POWER, 1f, NoiseMaker.WindRoll(slot, 2));
		veer = (NoiseMaker.WindRoll(slot, 3) * 2f - 1f) * GUST_VEER * Mathf.Deg2Rad;
	}

	// Row of a wind noise, picked by the World Seed
	private float GetSeedRow(float seedStep){
		return WrapNoise((double)World.worldSeed * seedStep + WIND_ROW_OFFSET);
	}

	// Brings a noise input into [0, NOISE_PERIOD) in double precision, where the weather noise gives the same result, so float never loses precision in old worlds
	private float WrapNoise(double value){
		return (float)(value - System.Math.Floor(value / NOISE_PERIOD) * NOISE_PERIOD);
	}

	/*
	Writes into the parameter the CloudLayer already has. A Volume component collects its parameters once when it is enabled,
	so a new parameter object put in its place never reaches the rendered clouds
	*/
	private static void SetWindParameter(WindParameter parameter, float value){
		WindParameter.WindParamaterValue windValue = parameter.value;

		windValue.mode = WindParameter.WindOverrideMode.Custom;
		windValue.customValue = value;

		parameter.value = windValue;
		parameter.overrideState = true;
	}

	// Wraps around 360 instead of mirroring back, so the second cloud layer turns smoothly along with the first
	private static float GetAngle(float angle, int diff){
		return Mathf.Repeat(angle + diff, 360f);
	}

	private float ConvertBool(bool b){
		if(b)
			return 1;
		return 0;
	}
}