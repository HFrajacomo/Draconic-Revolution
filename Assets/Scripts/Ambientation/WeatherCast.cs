using System.Collections.Generic;
using UnityEngine;

/* -1  Rainy
// -.6 Rainy - Overcast
// -.2 Overcast - Cloudy 2
// .1 Cloudy 2
// .6 Cloudy 1
// 1 Sunny
//
// Rain: time is split into windows of RAIN_WINDOW_MINUTES. Each window rolls once (NoiseMaker.WeatherRoll)
// and rains in a state if the roll is below that state's rain chance, with the state's rain strength.
//
// Clear start: in the first CLEAR_START_MINUTES of a world, the Weather Noise is squeezed into the states that never rain (CLOUDY1 and SUNNY).
// Then it eases into the real noise for CLEAR_START_EASE_MINUTES.
//
// Everything derives from the synced World Seed, Weather Noise and time, so all players see the same weather.
//
// Forced weather: the SetWeather command makes the Server send a WeatherOverride, which pulls the noise towards the forced state (see ApplyOverride).
*/
public class WeatherCast{
	// Splines
	private float[] lerpX = new float[]{-1f, -.55f, -.45f, -.35f, -.25f, -.05f, 0.05f, .45f, .55f, 1.1f};
	private WeatherState[] lerpY = new WeatherState[]{WeatherState.RAINY, WeatherState.TRANSITION, WeatherState.OVERCAST,
		WeatherState.TRANSITION, WeatherState.CLOUDY2, WeatherState.TRANSITION,  WeatherState.CLOUDY1, WeatherState.TRANSITION, WeatherState.SUNNY};

	// Fog Attenuation Dictionary
	private Dictionary<WeatherState, float> stateFogMap = new Dictionary<WeatherState, float>(){
		{WeatherState.RAINY, FOG_RAINY},
		{WeatherState.OVERCAST, FOG_OVERCAST},
		{WeatherState.CLOUDY2, FOG_CLOUDY2},
		{WeatherState.CLOUDY1, FOG_CLOUDY1},
		{WeatherState.SUNNY, FOG_SUNNY}
	};

	// Fog Max Height Dictionary
	private Dictionary<WeatherState, float> stateFogMaxMap = new Dictionary<WeatherState, float>(){
		{WeatherState.RAINY, FOG_MAX_HEIGHT_RAIN},
		{WeatherState.OVERCAST, FOG_MAX_HEIGHT_OVERCAST},
		{WeatherState.CLOUDY2, FOG_MAX_HEIGHT},
		{WeatherState.CLOUDY1, FOG_MAX_HEIGHT},
		{WeatherState.SUNNY, FOG_MAX_HEIGHT}
	};

	// Fog Base Height Dictionary
	private Dictionary<WeatherState, float> stateFogBaseMap = new Dictionary<WeatherState, float>(){
		{WeatherState.RAINY, FOG_BASE_HEIGHT_RAIN},
		{WeatherState.OVERCAST, FOG_BASE_HEIGHT_RAIN},
		{WeatherState.CLOUDY2, FOG_BASE_HEIGHT},
		{WeatherState.CLOUDY1, FOG_BASE_HEIGHT},
		{WeatherState.SUNNY, FOG_BASE_HEIGHT}
	};

	// Fog Color Dictionary
	private Dictionary<WeatherState, Color> stateFogColorMap = new Dictionary<WeatherState, Color>(){
		{WeatherState.RAINY, FOG_COLOR_RAIN},
		{WeatherState.OVERCAST, FOG_COLOR_NORMAL},
		{WeatherState.CLOUDY2, FOG_COLOR_NORMAL},
		{WeatherState.CLOUDY1, FOG_COLOR_NORMAL},
		{WeatherState.SUNNY, FOG_COLOR_NORMAL}
	};

	// Cloud B Multiplier Dictionary
	private Dictionary<WeatherState, float> stateCloudBMap = new Dictionary<WeatherState, float>(){
		{WeatherState.RAINY, CLOUD_BLAYER_SHOW},
		{WeatherState.OVERCAST, CLOUD_BLAYER_SHOW},
		{WeatherState.CLOUDY2, CLOUD_BLAYER_SHOW},
		{WeatherState.CLOUDY1, CLOUD_BLAYER_HIDE},
		{WeatherState.SUNNY, CLOUD_BLAYER_HIDE}
	};

	// Cloud Local Opacity Dictionary
	private Dictionary<WeatherState, float> stateCloudLocalOpacityMap = new Dictionary<WeatherState, float>(){
		{WeatherState.RAINY, CLOUD_LOCAL_OPACITY_OVERCAST},
		{WeatherState.OVERCAST, CLOUD_LOCAL_OPACITY_CLOUDY},
		{WeatherState.CLOUDY2, CLOUD_LOCAL_OPACITY_NORMAL},
		{WeatherState.CLOUDY1, CLOUD_LOCAL_OPACITY_NORMAL},
		{WeatherState.SUNNY, CLOUD_LOCAL_OPACITY_NORMAL}
	};

	// Cloud Global Opacity Dictionary
	private Dictionary<WeatherState, float> stateCloudGlobalOpacityMap = new Dictionary<WeatherState, float>(){
		{WeatherState.RAINY, CLOUD_GLOBAL_OPACITY_MAX},
		{WeatherState.OVERCAST, CLOUD_GLOBAL_OPACITY_MAX},
		{WeatherState.CLOUDY2, CLOUD_GLOBAL_OPACITY_MAX},
		{WeatherState.CLOUDY1, CLOUD_GLOBAL_OPACITY_MAX},
		{WeatherState.SUNNY, CLOUD_GLOBAL_OPACITY_MIN}
	};

	// Flare Intensity Dictionary
	private Dictionary<WeatherState, float> stateFlareIntensityMap = new Dictionary<WeatherState, float>(){
		{WeatherState.RAINY, FLARE_INTENSITY_MULTIPLIER_MIN},
		{WeatherState.OVERCAST, FLARE_INTENSITY_MULTIPLIER_MID},
		{WeatherState.CLOUDY2, FLARE_INTENSITY_MULTIPLIER_MAX},
		{WeatherState.CLOUDY1, FLARE_INTENSITY_MULTIPLIER_MAX},
		{WeatherState.SUNNY, FLARE_INTENSITY_MULTIPLIER_MAX}
	};

	// Rain Chance per Window Dictionary
	private Dictionary<WeatherState, float> stateRainChanceMap = new Dictionary<WeatherState, float>(){
		{WeatherState.RAINY, RAIN_CHANCE_RAINY},
		{WeatherState.OVERCAST, RAIN_CHANCE_OVERCAST},
		{WeatherState.CLOUDY2, RAIN_CHANCE_CLOUDY2},
		{WeatherState.CLOUDY1, RAIN_CHANCE_NONE},
		{WeatherState.SUNNY, RAIN_CHANCE_NONE}
	};

	// Rain Strength Dictionary
	private Dictionary<WeatherState, float> stateRainStrengthMap = new Dictionary<WeatherState, float>(){
		{WeatherState.RAINY, RAIN_STRENGTH_RAINY},
		{WeatherState.OVERCAST, RAIN_STRENGTH_OVERCAST},
		{WeatherState.CLOUDY2, RAIN_STRENGTH_CLOUDY2},
		{WeatherState.CLOUDY1, RAIN_STRENGTH_NONE},
		{WeatherState.SUNNY, RAIN_STRENGTH_NONE}
	};

	// Weather forced by the Server (SetWeather command). Blended into the noise after the Clear Start
	private WeatherOverride weatherOverride;
	private WeatherOverride previousOverride; // A forced state replaced by another one, easing out under it
	private long lastWeatherMinute = 0;

	// Noise Values
	private WeatherState weatherState;
	private float weatherNoise = -10;
	private float fogNoise;
	private float lerpValue = .5f;
	private float anisotropyInterval = 0.08f;

	// Cache
	private WeatherState initTransitionState;
	private WeatherState endTransitionState;
	private float minTransitionValue;
	private float transitionProgress;

	// Rain
	private float rainStrength;
	private float rainCurrentState;
	private float rainInitState;
	private float rainEndState;
	private float rollFrom;
	private float rollTo;
	private float rollBlend;

	// Constants
	// --- Fog Attenuation
	private static readonly float MAX_FOG_RANDOM = -4f;
	private static readonly float MIN_FOG_RANDOM = 0f;
	private static readonly float FOG_SUNNY = 0f;
	private static readonly float FOG_CLOUDY1 = -1f;
	private static readonly float FOG_CLOUDY2 = -2f;
	private static readonly float FOG_OVERCAST = -3f;
	private static readonly float FOG_RAINY = -5f;
	// ---- Fog Height
	private static readonly float FOG_MAX_HEIGHT = 0f;
	private static readonly float FOG_MAX_HEIGHT_OVERCAST = 80f;
	private static readonly float FOG_MAX_HEIGHT_RAIN = 120f;
	// ---- Fog Base
	private static readonly float FOG_BASE_HEIGHT = 0f;
	private static readonly float FOG_BASE_HEIGHT_RAIN = 100f;
	// ---- Fog Albedo (subtractive)
	private static readonly Color FOG_COLOR_NORMAL = Color.black;
	private static readonly Color FOG_COLOR_RAIN = new Color(.24f, .24f, .24f);
	// ---- Cloud B Tint
	private static readonly float CLOUD_BLAYER_HIDE = 0f;
	private static readonly float CLOUD_BLAYER_SHOW = 1f;
	// ---- Cloud Opacity
	private static readonly float CLOUD_LOCAL_OPACITY_NORMAL = 0.2f;
	private static readonly float CLOUD_LOCAL_OPACITY_CLOUDY = 0.5f;
	private static readonly float CLOUD_LOCAL_OPACITY_OVERCAST = 1f;
	private static readonly float CLOUD_GLOBAL_OPACITY_MAX = 0.2f;
	private static readonly float CLOUD_GLOBAL_OPACITY_MIN = 0f;
	// ---- Flare Intensity
	private static readonly float FLARE_INTENSITY_MULTIPLIER_MAX = 1f;
	private static readonly float FLARE_INTENSITY_MULTIPLIER_MID = .5f;
	private static readonly float FLARE_INTENSITY_MULTIPLIER_MIN = .1f;
	// ---- Rain
	private static readonly int RAIN_WINDOW_MINUTES = 120;
	private static readonly int RAIN_FADE_HALF_MINUTES = 15;
	private static readonly float RAIN_CHANCE_RAINY = 1f;
	private static readonly float RAIN_CHANCE_OVERCAST = .2f;
	private static readonly float RAIN_CHANCE_CLOUDY2 = .08f;
	private static readonly float RAIN_CHANCE_NONE = 0f;
	private static readonly float RAIN_STRENGTH_RAINY = 1f;
	private static readonly float RAIN_STRENGTH_OVERCAST = .6f;
	private static readonly float RAIN_STRENGTH_CLOUDY2 = .35f;
	private static readonly float RAIN_STRENGTH_NONE = 0f;
	// ---- Clear Start (in game minutes)
	private static readonly int CLEAR_START_MINUTES = 240;
	private static readonly int CLEAR_START_EASE_MINUTES = 120;
	private static readonly float CLEAR_START_MIN_NOISE = .1f; // Must stay inside CLOUDY1, since CLOUDY2 can rain
	

	// Parameters
	// ---- Fog
	private float fogFromWeather;
	private float fogFromRandomness;
	private float maximumHeight;
	private float baseHeight;
	private Color fogColor;
	// ---- Clouds
	private float layerBMultiplier;
	private float cloudsLocalOpacity;
	private float cloudsGlobalOpacity;
	// ---- Flare
	private float flareIntensityMultiplier;


	// Calculates the entire fog value for Random Fog and Weather Fog
	public float GetAdditionalFog(){return fogFromRandomness+fogFromWeather;}
	public float GetMaximumHeight(){return maximumHeight;}
	public float GetBaseHeight(){return baseHeight;}
	public Color GetSubtractiveFogColor(){return fogColor;}
	public float GetCloudBMultiplier(){return layerBMultiplier;}
	public float GetCloudLocalOpacity(){return cloudsLocalOpacity;}
	public float GetCloudGlobalOpacity(){return cloudsGlobalOpacity;}
	public float GetFlareMultiplier(){return flareIntensityMultiplier;}
	public float GetFogAnisotropyMultiplier(){
		if(this.lerpValue < this.lerpX[4])
			return 0f;
		if(this.lerpValue >= this.lerpX[4]+this.anisotropyInterval)
			return 1f;
		return (this.lerpValue - this.lerpX[4])/this.anisotropyInterval;
	}

	// State
	public WeatherState GetWeatherState(){return this.weatherState;}
	public WeatherState GetInitState(){return this.initTransitionState;}
	public WeatherState GetEndState(){return this.endTransitionState;}
	public float GetLerpValue(){return this.lerpValue;}
	public float GetRainStrength(){return this.rainStrength;}
	public bool IsRaining(){return this.rainStrength > 0f;}


	// Sets calculation for Fog Noise
	public void SetFogNoise(int totalTicks, uint days){
		this.fogNoise = NoiseMaker.WeatherNoise(totalTicks*GenerationSeed.fogNoiseStep, days*GenerationSeed.weatherDayStep + World.worldSeed*GenerationSeed.weatherSeedStep);

		if(this.fogNoise < 0)
			this.fogFromRandomness = 0;
		else
			this.fogFromRandomness = Mathf.Lerp(MIN_FOG_RANDOM, MAX_FOG_RANDOM, this.fogNoise);
	}

	/*
	Weather forced by the Server (WEATHEROVERRIDE). Replaces the previous one
		When a different state replaces a forced one, the old one eases out under the new one, so the weather goes from the old forced state
		to the new one instead of jumping back to the natural weather first. The same state (renewed, ended or moved by SetTime) just replaces it
	*/
	public void SetOverride(WeatherOverride weatherOverride){
		if(this.weatherOverride.active && weatherOverride.active && this.weatherOverride.state != weatherOverride.state)
			this.previousOverride = this.weatherOverride.EndingAt(this.lastWeatherMinute);
		else if(!weatherOverride.active)
			this.previousOverride = default(WeatherOverride);
		else if(this.previousOverride.active && IsShiftOf(this.weatherOverride, weatherOverride))
			this.previousOverride = this.previousOverride.Shifted(weatherOverride.startMinute - this.weatherOverride.startMinute);

		this.weatherOverride = weatherOverride;
	}

	// Whether an override is the same one moved by a clock jump (SetTime)
	private bool IsShiftOf(WeatherOverride current, WeatherOverride next){
		long shift = next.startMinute - current.startMinute;

		return current.active && current.state == next.state && shift != 0 && next.endMinute - current.endMinute == shift;
	}

	/*
	Sets calculation for Weather Noise. totalMinutes are the game minutes since day 0 at 00:00
	minuteFraction is how far into the current minute the client clock is (0 to 1), so a forced weather eases smoothly instead of once per minute
	*/
	public void SetWeatherNoise(int totalMinutes, uint days, float minuteFraction=0f){
		this.weatherNoise = NoiseMaker.WeatherNoise(totalMinutes*GenerationSeed.weatherNoiseStep, days*GenerationSeed.weatherDayStep + World.worldSeed*GenerationSeed.weatherSeedStep);
		this.weatherNoise = ApplyClearStart(this.weatherNoise, totalMinutes);
		this.weatherNoise = ApplyOverride(this.weatherNoise, this.previousOverride, totalMinutes + minuteFraction);
		this.weatherNoise = ApplyOverride(this.weatherNoise, this.weatherOverride, totalMinutes + minuteFraction);
		this.lastWeatherMinute = totalMinutes;

		if(this.previousOverride.active && this.previousOverride.IsExpired(totalMinutes))
			this.previousOverride = default(WeatherOverride);

		WeatherState state = GetCurrentWeather(this.weatherNoise);
		this.weatherState = state;

		SetRainWindow(totalMinutes);

		if(state == WeatherState.TRANSITION){
			this.transitionProgress = NormalizeRange(this.weatherNoise, 0.1f, this.minTransitionValue);
			this.rainInitState = GetStateRain(this.initTransitionState);
			this.rainEndState = GetStateRain(this.endTransitionState);
			this.rainStrength = Mathf.Lerp(this.rainInitState, this.rainEndState, this.transitionProgress);
		}
		else{
			this.rainCurrentState = GetStateRain(state);
			this.rainStrength = this.rainCurrentState;
		}

		this.fogFromWeather = GetWeatherValue(this.stateFogMap);
		this.maximumHeight = GetWeatherValue(this.stateFogMaxMap);
		this.baseHeight = GetWeatherValue(this.stateFogBaseMap);
		this.fogColor = GetWeatherValue(this.stateFogColorMap);
		this.layerBMultiplier = GetWeatherValue(this.stateCloudBMap);
		this.cloudsLocalOpacity = GetWeatherValue(this.stateCloudLocalOpacityMap);
		this.cloudsGlobalOpacity = GetWeatherValue(this.stateCloudGlobalOpacityMap);
		this.flareIntensityMultiplier = GetWeatherValue(this.stateFlareIntensityMap);
	}

	// Keeps new worlds away from rain and overcast, then eases into the real noise. The squeezed noise is never below the real one
	private float ApplyClearStart(float noise, int totalMinutes){
		int easeMinutes = totalMinutes - TimeOfDay.START_HOUR*60 - CLEAR_START_MINUTES;

		if(easeMinutes >= CLEAR_START_EASE_MINUTES)
			return noise;

		float clearNoise = Mathf.Lerp(CLEAR_START_MIN_NOISE, 1f, (noise+1f)/2f);

		return Mathf.Lerp(clearNoise, noise, Mathf.SmoothStep(0f, 1f, (float)easeMinutes/CLEAR_START_EASE_MINUTES));
	}

	// Pulls the noise towards the middle of the forced state's range, so the states in between are passed through while it eases in and out
	private float ApplyOverride(float noise, WeatherOverride forced, double minute){
		float weight = forced.GetWeight(minute);

		if(weight <= 0f)
			return noise;

		return Mathf.Lerp(noise, GetStateNoise(forced.state), weight);
	}

	// Middle of the noise range of a state in the spline (a state in lerpY[i] covers lerpX[i] to lerpX[i+1])
	private float GetStateNoise(WeatherState state){
		for(int i=0; i < this.lerpY.Length; i++){
			if(this.lerpY[i] == state)
				return (this.lerpX[i] + this.lerpX[i+1]) * 0.5f;
		}

		return this.weatherNoise;
	}

	// Picks the rain windows to sample and crossfades them around each window boundary
	private void SetRainWindow(int totalMinutes){
		int window = totalMinutes / RAIN_WINDOW_MINUTES;
		int minuteInWindow = totalMinutes % RAIN_WINDOW_MINUTES;
		float fadeLength = RAIN_FADE_HALF_MINUTES*2;

		if(minuteInWindow < RAIN_FADE_HALF_MINUTES){
			this.rollFrom = NoiseMaker.WeatherRoll(window-1);
			this.rollTo = NoiseMaker.WeatherRoll(window);
			this.rollBlend = (minuteInWindow + RAIN_FADE_HALF_MINUTES)/fadeLength;
		}
		else if(minuteInWindow >= RAIN_WINDOW_MINUTES - RAIN_FADE_HALF_MINUTES){
			this.rollFrom = NoiseMaker.WeatherRoll(window);
			this.rollTo = NoiseMaker.WeatherRoll(window+1);
			this.rollBlend = (minuteInWindow - (RAIN_WINDOW_MINUTES - RAIN_FADE_HALF_MINUTES))/fadeLength;
		}
		else{
			this.rollFrom = NoiseMaker.WeatherRoll(window);
			this.rollTo = this.rollFrom;
			this.rollBlend = 0f;
		}
	}

	// Rain strength a non-transition state would have in the current rain window
	private float GetStateRain(WeatherState state){
		float chance = this.stateRainChanceMap[state];
		float strength = this.stateRainStrengthMap[state];
		float from = this.rollFrom < chance ? strength : 0f;
		float to = this.rollTo < chance ? strength : 0f;

		return Mathf.Lerp(from, to, this.rollBlend);
	}

	// Weather parameter of the current state, pulled towards the RAINY look by how much each state is raining
	private float GetWeatherValue(Dictionary<WeatherState, float> map){
		if(this.weatherState == WeatherState.TRANSITION)
			return Mathf.Lerp(BlendWithRain(map, this.initTransitionState, this.rainInitState), BlendWithRain(map, this.endTransitionState, this.rainEndState), this.transitionProgress);
		return BlendWithRain(map, this.weatherState, this.rainCurrentState);
	}

	private Color GetWeatherValue(Dictionary<WeatherState, Color> map){
		if(this.weatherState == WeatherState.TRANSITION)
			return Color.Lerp(BlendWithRain(map, this.initTransitionState, this.rainInitState), BlendWithRain(map, this.endTransitionState, this.rainEndState), this.transitionProgress);
		return BlendWithRain(map, this.weatherState, this.rainCurrentState);
	}

	private float BlendWithRain(Dictionary<WeatherState, float> map, WeatherState state, float rain){
		return Mathf.Lerp(map[state], map[WeatherState.RAINY], rain);
	}

	private Color BlendWithRain(Dictionary<WeatherState, Color> map, WeatherState state, float rain){
		return Color.Lerp(map[state], map[WeatherState.RAINY], rain);
	}

	private float NormalizeRange(float noise, float range, float min){
		return (noise-min)/range;
	}

	private WeatherState GetCurrentWeather(float noise){
		int index = 0;
		float min;
		WeatherState state;

		for(int i=1; i < lerpX.Length; i++){
			if(noise <= lerpX[i]){
				index = i-1;
				min = lerpX[i-1];
				break;
			}
		}

		state = lerpY[index];

		if(state == WeatherState.TRANSITION){
			this.initTransitionState = lerpY[index-1];
			this.endTransitionState = lerpY[index+1];
			this.minTransitionValue = lerpX[index];

			this.lerpValue = Mathf.Lerp(lerpX[index], lerpX[index+1], noise);
		}

		return state;
	}

	// TESTING FUNCTION
	public void Print(){
		Debug.Log("Random: " + this.fogNoise + " -> " + this.fogFromRandomness + "\nWeather: " + this.weatherNoise + " -> " + this.fogFromWeather);
	}
}

