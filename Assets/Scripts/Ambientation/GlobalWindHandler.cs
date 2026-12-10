using System.Collections.Generic;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine;

public class GlobalWindHandler{
	private CloudLayer clouds;

	// Moves the Water shader with the wind (see WaterWind)
	private WaterWind waterWind = new WaterWind();

	private Vector2 globalWind = Vector2.zero;
	private Vector2 globalResistantWind = Vector2.zero;

	private bool isRainOn = false;
	private bool snapWind = true;

	// How wet the world is, from 0 to RAIN_TICKS. A float advanced by real time, so the rain transition is smooth and doesn't depend on the frame rate
	private float currentTick = 0f;

	/*
	v[0] = Resistant Wind X
	v[1] = Resistant Wind Z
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
	private static readonly int CLOUD_LAYER_ANGLE_DIFF = 40;
	private static readonly int MAX_CLOUD_MOVEMENT = 300;

	public GlobalWindHandler(CloudLayer cl){
		this.clouds = cl;
		Shader.SetGlobalFloat("_Total_Rain_Ticks", (float)RAIN_TICKS);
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

	public float GetMaxWindPower(){return MAX_GLOBAL_WIND_POWER;}
	public Vector2 GetGlobalWind(){return this.globalWind;}
	public Vector2 GetGlobalWindResistant(){return this.globalResistantWind;}

	/*
	Runs every frame. worldMinutes is TimeOfDay.GetWorldMinutes(), a continuous clock that never steps, so the wind (and the clouds) can never jump.
	The noise rows only depend on the World Seed: a new day doesn't swap the wind field, the clock simply keeps moving along it
	*/
	public void UpdateWind(double worldMinutes, float deltaTime, bool isRaining){
		float x, z, cloudSpeed, cloudAngle;
		double windTicks = worldMinutes * TimeOfDay.tickRate;

		x = NoiseMaker.WeatherNoise(WrapNoise(windTicks * GenerationSeed.windNoiseStep1), WrapNoise((double)World.worldSeed * GenerationSeed.windNoiseStep2)) * MAX_GLOBAL_WIND_POWER;
		z = NoiseMaker.WeatherNoise(WrapNoise(windTicks * GenerationSeed.windNoiseStep3), WrapNoise((double)World.worldSeed * GenerationSeed.windNoiseStep4)) * MAX_GLOBAL_WIND_POWER;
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
		x *= rainWind;
		z *= rainWind;
		cloudSpeed *= rainWind;

		Vector2 targetWind = new Vector2(x, z);

		if(this.snapWind){
			this.globalWind = targetWind;
			this.snapWind = false;
		}
		else{
			this.globalWind = Vector2.Lerp(this.globalWind, targetWind, 1f - Mathf.Exp(-deltaTime / WIND_SMOOTHING_TIME));
		}

		this.globalResistantWind = this.globalWind / MAX_GLOBAL_WIND_POWER;

		this.windShaderInformation = new Vector4(this.globalResistantWind.x, this.globalResistantWind.y, this.currentTick, ConvertBool(this.isRainOn));

		Shader.SetGlobalVector("_Global_Wind_And_Rain", this.windShaderInformation);

		this.waterWind.Update(this.globalResistantWind, deltaTime);
	
		// Sets Cloud Info
		SetWindParameter(this.clouds.layerA.scrollSpeed, cloudSpeed);
		SetWindParameter(this.clouds.layerB.scrollSpeed, cloudSpeed*.9f);
		SetWindParameter(this.clouds.layerA.scrollOrientation, cloudAngle);
		SetWindParameter(this.clouds.layerB.scrollOrientation, GetAngle(cloudAngle, CLOUD_LAYER_ANGLE_DIFF));
	}

	// Brings a noise input into [0, NOISE_PERIOD) in double precision, where the weather noise gives the same result, so float never loses precision in old worlds
	private float WrapNoise(double value){
		return (float)(value - System.Math.Floor(value / NOISE_PERIOD) * NOISE_PERIOD);
	}

	/*
	Writes into the parameter the CloudLayer already has. A Volume component collects its parameters once when it is enabled,
	so a new parameter object put in its place never reaches the rendered clouds
	*/
	private void SetWindParameter(WindParameter parameter, float value){
		WindParameter.WindParamaterValue windValue = parameter.value;

		windValue.mode = WindParameter.WindOverrideMode.Custom;
		windValue.customValue = value;

		parameter.value = windValue;
		parameter.overrideState = true;
	}

	// Wraps around 360 instead of mirroring back, so the second cloud layer turns smoothly along with the first
	private float GetAngle(float angle, int diff){
		return Mathf.Repeat(angle + diff, 360f);
	}

	private float ConvertBool(bool b){
		if(b)
			return 1;
		return 0;
	}
}