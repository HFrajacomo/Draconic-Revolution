using System;
using UnityEngine;
using Unity.Mathematics;
using UnityEngine.Rendering.HighDefinition;

public enum CelestialMode : byte{
	CYCLE,		// Crosses the sky along the day
	FIXED,		// Stays still at its rotation
	ANCHORED	// Moon only: hangs still where a block at anchorHeight would be seen anchorDistance blocks away, rising as the player goes deeper
}

/*
Ambience of a biome, built from its ambient profile JSON (see AmbientLoader).
AmbientHandler reads every sky, fog, color grading and light value from it along the day (t is the time of day in minutes)
*/
public class AmbientPreset{
	// Surface sky lights that come down shafts into underground ambiences
	private static readonly float SURFACE_LIGHT_LUMINOSITY_DAY = 4f;
	private static readonly float SURFACE_LIGHT_LUMINOSITY_NIGHT = .15f;
	private static readonly float SURFACE_LIGHT_LUMINOSITY_ZERO = 0f;
	private static readonly Color SURFACE_LIGHT_COLOR_DAY = Color.white;
	private static readonly Color SURFACE_LIGHT_COLOR_NIGHT = new Color(.62f, .7f, .9f, 1f);
	// Shaft Ambient: brightness (nits) of the sky's ambient light that comes down shafts into underground ambiences, lighting every face by its Natural Light
	private static readonly Color SHAFT_AMBIENT_DAY = new Color(.32f, .36f, .42f, 1f);
	private static readonly Color SHAFT_AMBIENT_NIGHT = new Color(.012f, .015f, .024f, 1f);
	private static readonly float STAR_MAP_MULTIPLIER_DAY = 0f;
	private static readonly float STAR_MAP_MULTIPLIER_NIGHT = 1f;
	private static readonly float STAR_MAP_X_ROTATION_BEGIN = 0f;
	private static readonly float STAR_MAP_X_ROTATION_END = 180f;
	private static readonly float STAR_MAP_VARIATION_FREQUENCY = 1.57f;
	private static readonly float STAR_MAP_VARIATION_AMPLITUDE = 0.4f;

	// Exposure is in EV100. Auto-exposure may only move EXPOSURE_ADAPT_BRIGHTEN below and EXPOSURE_ADAPT_DARKEN above a preset's base,
	// so dark places stay dark instead of being normalized to mid-gray
	public static readonly float EXPOSURE_ADAPT_BRIGHTEN = 1f;
	public static readonly float EXPOSURE_ADAPT_DARKEN = .75f;
	public static readonly float EXPOSURE_METERING_COMPENSATION = 1f;

	public string name;

	// General
	private bool isSurface;
	private bool hasFlare;
	private bool hasClouds;
	private bool celestialShadows;
	private float caveDarkness;
	private float lightVolumetricDimmer;
	private float voxelLightFloor;
	private float voxelAmbient;
	private float exposureBase;
	private float exposureOffset;

	// Sky
	private Color horizonTintSunrise, horizonTintDay, horizonTintSunset, horizonTintNight;
	private Color zenithTintSunrise, zenithTintDay, zenithTintSunset, zenithTintNight;
	private Color groundTint;
	private bool starsAlwaysVisible;

	// Fog
	private float fogAttenuationSunrise, fogAttenuationDay, fogAttenuationSunset, fogAttenuationNight;
	private Color fogAlbedo;
	private float fogAmbientLightDay, fogAmbientLightNight;
	private float fogBaseHeight;
	private float fogMaximumHeight;
	private float fogAnisotropy;

	// Clouds
	private Color cloudTintSunrise, cloudTintDay, cloudTintSunset, cloudTintNight;

	// Color Grading
	private float wbTemperature;
	private float wbTint;
	private float4 gainSunrise, gainDay, gainSunset, gainNight;

	// Lighting
	private float indirectDiffuseDay, indirectDiffuseNight;
	private float floorLightingDay, floorLightingNight;
	private bool surfaceShafts;

	// Sun
	private CelestialMode sunMode;
	private Vector3 sunRotation;
	private float sunIntensityDay, sunIntensityNight;
	private float sunDiameter;
	private Color sunColor;

	// Moon
	private CelestialMode moonMode;
	private Vector3 moonRotation;
	private float moonAnchorHeight, moonAnchorDistance, moonAnchorYaw;
	private float moonIntensityDay, moonIntensityNight;
	private float moonDiameterDay, moonDiameterNight;
	private Color moonColor;
	private CelestialBodyLook moonLook;

	// Precipitation
	private int rainSpawnRate;
	private bool isSnowInstead;


	public AmbientPreset(string name, AmbientProfile p, Action<string> error){
		this.name = name;

		this.isSurface = p.isSurface;
		this.hasFlare = p.hasFlare;
		this.hasClouds = p.hasClouds;
		this.celestialShadows = p.celestialShadows;
		this.caveDarkness = p.caveDarkness;
		this.lightVolumetricDimmer = p.lightVolumetricDimmer;
		this.voxelLightFloor = p.voxelLightFloor;
		this.voxelAmbient = p.voxelAmbient;
		this.exposureBase = p.exposure.baseValue;
		this.exposureOffset = p.exposure.offset;

		ReadPhases(p.sky.horizonTint, "sky.horizonTint", error, out this.horizonTintSunrise, out this.horizonTintDay, out this.horizonTintSunset, out this.horizonTintNight);
		ReadPhases(p.sky.zenithTint, "sky.zenithTint", error, out this.zenithTintSunrise, out this.zenithTintDay, out this.zenithTintSunset, out this.zenithTintNight);
		this.groundTint = ReadColor(p.sky.groundTint, "sky.groundTint", error);
		this.starsAlwaysVisible = p.sky.starsAlwaysVisible;

		this.fogAttenuationSunrise = p.fog.attenuation.sunrise;
		this.fogAttenuationDay = p.fog.attenuation.day;
		this.fogAttenuationSunset = p.fog.attenuation.sunset;
		this.fogAttenuationNight = p.fog.attenuation.night;
		this.fogAlbedo = ReadColor(p.fog.albedo, "fog.albedo", error);
		this.fogAmbientLightDay = p.fog.ambientLight.day;
		this.fogAmbientLightNight = p.fog.ambientLight.night;
		this.fogBaseHeight = p.fog.baseHeight;
		this.fogMaximumHeight = p.fog.maximumHeight;
		this.fogAnisotropy = p.fog.anisotropy;

		ReadPhases(p.clouds.tint, "clouds.tint", error, out this.cloudTintSunrise, out this.cloudTintDay, out this.cloudTintSunset, out this.cloudTintNight);

		Color sr, d, ss, n;
		this.wbTemperature = p.colorGrading.whiteBalanceTemperature;
		this.wbTint = p.colorGrading.whiteBalanceTint;
		ReadPhases(p.colorGrading.gain, "colorGrading.gain", error, out sr, out d, out ss, out n, 0f);
		this.gainSunrise = ColorToFloat4(sr);
		this.gainDay = ColorToFloat4(d);
		this.gainSunset = ColorToFloat4(ss);
		this.gainNight = ColorToFloat4(n);

		this.indirectDiffuseDay = p.lighting.indirectDiffuse.day;
		this.indirectDiffuseNight = p.lighting.indirectDiffuse.night;
		this.floorLightingDay = p.lighting.floorLighting.day;
		this.floorLightingNight = p.lighting.floorLighting.night;
		this.surfaceShafts = p.lighting.surfaceShafts;

		this.sunMode = ReadMode(p.sun.mode, "sun.mode", error);
		if(this.sunMode == CelestialMode.ANCHORED)
			error("sun.mode: ANCHORED is only supported by the moon");
		this.sunRotation = ReadVector(p.sun.rotation, "sun.rotation", error);
		this.sunIntensityDay = p.sun.intensity.day;
		this.sunIntensityNight = p.sun.intensity.night;
		this.sunDiameter = p.sun.diameter;
		this.sunColor = ReadColor(p.sun.color, "sun.color", error);

		this.moonMode = ReadMode(p.moon.mode, "moon.mode", error);
		this.moonRotation = ReadVector(p.moon.rotation, "moon.rotation", error);
		this.moonAnchorHeight = p.moon.anchorHeight;
		this.moonAnchorDistance = p.moon.anchorDistance;
		this.moonAnchorYaw = p.moon.anchorYaw;
		this.moonIntensityDay = p.moon.intensity.day;
		this.moonIntensityNight = p.moon.intensity.night;
		this.moonDiameterDay = p.moon.diameter.day;
		this.moonDiameterNight = p.moon.diameter.night;
		this.moonColor = ReadColor(p.moon.color, "moon.color", error);

		if(p.moon.hasLook)
			this.moonLook = ReadLook(p.moon.look, error);
		if(this.moonMode == CelestialMode.ANCHORED && this.moonLook == null)
			error("moon: ANCHORED needs a look, since its diameterOverride sets where the disc hangs");

		this.rainSpawnRate = p.precipitation.spawnRate;
		this.isSnowInstead = p.precipitation.snow;
	}

	public float4 GetGain(float t){return BehaviourFloat4(gainSunrise, gainDay, gainSunset, gainNight, t);}
	public Color GetHorizonTint(float t){return BehaviourColor4(horizonTintSunrise, horizonTintDay, horizonTintSunset, horizonTintNight, t);}
	public Color GetZenithTint(float t){return BehaviourColor4(zenithTintSunrise, zenithTintDay, zenithTintSunset, zenithTintNight, t);}
	public float GetFogAttenuation(float t){return BehaviourLerp4(fogAttenuationSunrise, fogAttenuationDay, fogAttenuationSunset, fogAttenuationNight, t);}
	public Color GetFogAlbedo(float t){return this.fogAlbedo;}
	public float GetFogAmbientLight(float t){return BehaviourSunsetIntensity(this.fogAmbientLightDay, this.fogAmbientLightNight, t);}
	public float GetIndirectDiffuse(float t){return BehaviourSunsetIntensity(this.indirectDiffuseDay, this.indirectDiffuseNight, t);}
	public float GetLightVolumetricDimmer(){return this.lightVolumetricDimmer;}
	// How much the Cave Factor may darken this ambience (fog light, exposure brightening and Dark Adaptation). 0 keeps it lit inside enclosed spaces
	public float GetCaveDarkness(){return this.caveDarkness;}
	// Fraction of the sky ambient kept by a voxel with light level 0 (near-black)
	public float GetVoxelLightFloor(){return this.voxelLightFloor;}
	// Uniform glow of every surface, in nits. Lights the faces no light reaches, for ambiences without a sky to light them
	public float GetVoxelAmbient(){return this.voxelAmbient;}
	// Shaft Light: directional sky light that comes down shafts into this ambience, drawn by the voxel shaders without shadows (see VoxelLightShade).
	// Color times illuminance (lux). Black for ambiences lit by their own realtime sun
	public Color GetShaftLight(float t){return this.surfaceShafts ? SurfaceShaftLight(t) : Color.black;}
	// Direction pointing towards the Shaft Light
	public Vector3 GetShaftLightDirection(float t){return this.surfaceShafts ? SurfaceShaftLightDirection(t) : Vector3.up;}
	// Shaft Ambient: the sky's ambient light that comes down shafts, in nits. Lights every face by its Natural Light. Black for ambiences lit by their own sky
	public Color GetShaftAmbient(float t){return this.surfaceShafts ? SurfaceShaftAmbient(t) : Color.black;}
	public float GetFogBaseHeight(float t){return this.fogBaseHeight;}
	public float GetFogMaxHeight(float t){return this.fogMaximumHeight;}
	public float GetFogAnisotropy(float t){return this.fogAnisotropy;}
	public Color GetCloudTint(float t){return BehaviourColor4(cloudTintSunrise, cloudTintDay, cloudTintSunset, cloudTintNight, t);}
	public float GetWhiteBalanceTemperature(){return this.wbTemperature;}
	public float GetWhiteBalanceTint(){return this.wbTint;}
	public float GetExposureBase(){return this.exposureBase + this.exposureOffset;}
	public float GetSunIntensity(float t){return BehaviourSunsetIntensity(this.sunIntensityDay, this.sunIntensityNight, t);}

	// Sun rotation around X and Z
	public float2 GetSunRotation(float t){
		if(this.sunMode == CelestialMode.CYCLE)
			return new float2(SunRotationX(t), SunRotationZ(t));
		return new float2(this.sunRotation.x, this.sunRotation.z);
	}

	public Quaternion GetSunOrientation(float t){
		if(this.sunMode == CelestialMode.CYCLE)
			return Quaternion.Euler(SunRotationX(t), 0, SunRotationZ(t));
		return Quaternion.Euler(this.sunRotation);
	}

	public float GetSunDiameter(float t){return this.sunDiameter;}
	public float GetMoonIntensity(float t){return BehaviourMoonlightIntensity(this.moonIntensityDay, this.moonIntensityNight, t);}

	// North is +Z. The camera's world height decides how high an ANCHORED moon hangs. Its lower edge never goes below the horizon, so the disc is never cut
	public Quaternion GetMoonOrientation(float t, Vector3 cameraPosition){
		switch(this.moonMode){
			case CelestialMode.CYCLE:
				return Quaternion.Euler(MoonRotationX(t), 0, MoonRotationZ(t));
			case CelestialMode.ANCHORED:
				float lowerEdge = Mathf.Max(Mathf.Atan2(this.moonAnchorHeight - cameraPosition.y, this.moonAnchorDistance) * Mathf.Rad2Deg, 0f);
				return Quaternion.Euler(lowerEdge + this.moonLook.diameterOverride/2f, this.moonAnchorYaw, 0f);
			default:
				return Quaternion.Euler(this.moonRotation);
		}
	}

	// How the moon is drawn in the sky. null keeps the moon set in the scene
	public CelestialBodyLook GetMoonLook(){return this.moonLook;}
	// If false, neither the sun nor the moon casts shadows in this ambience
	public bool HasCelestialShadows(){return this.celestialShadows;}
	// If false, weather clouds are hidden in this ambience
	public bool HasClouds(){return this.hasClouds;}
	// Albedo of the planet's ground, drawn below the horizon and lit by the sun and moon
	public Color GetGroundTint(){return this.groundTint;}
	public float GetMoonDiameter(float t){return BehaviourMoonsetDiameter(this.moonDiameterDay, this.moonDiameterNight, t);}
	public Color GetSunColor(float t){return this.sunColor;}
	public Color GetMoonColor(float t){return this.moonColor;}
	public float GetFloorLighting(float t){return BehaviourLerpDayNight(this.floorLightingDay, this.floorLightingNight, t);}

	public float GetStarMapMultiplier(float t){
		if(this.starsAlwaysVisible)
			return STAR_MAP_MULTIPLIER_NIGHT;
		return StarMapMultiplierLerp(STAR_MAP_MULTIPLIER_DAY, STAR_MAP_MULTIPLIER_NIGHT, t);
	}

	public Vector3 GetStarMapRotation(float t){return new Vector3(StarMapRotationLerp(STAR_MAP_X_ROTATION_BEGIN, STAR_MAP_X_ROTATION_END, t), 0, 0);}
	public int GetRainSpawnRate(WeatherCast wc){return (int)(this.rainSpawnRate * wc.GetRainStrength());}
	public bool IsSnowInstead(){return this.isSnowInstead;}
	public bool IsSurface(){return this.isSurface;}
	public bool HasFlare(){return this.hasFlare;}

	// Shaft Ambient of the surface sky along the day
	private Color SurfaceShaftAmbient(float t){
		return Color.Lerp(SHAFT_AMBIENT_NIGHT, SHAFT_AMBIENT_DAY, BehaviourSunsetIntensity(1f, 0f, t));
	}

	// Shaft Light of the surface sky: the default sun by day and the default moon by night
	private Color SurfaceShaftLight(float t){
		float sun = BehaviourSunsetIntensity(SURFACE_LIGHT_LUMINOSITY_DAY, SURFACE_LIGHT_LUMINOSITY_ZERO, t);
		float moon = BehaviourMoonsetIntensity(SURFACE_LIGHT_LUMINOSITY_ZERO, SURFACE_LIGHT_LUMINOSITY_NIGHT, t);

		return SURFACE_LIGHT_COLOR_DAY * sun + SURFACE_LIGHT_COLOR_NIGHT * moon;
	}

	// Points towards the brightest of the default sun and moon. Lights shine along their forward axis
	private Vector3 SurfaceShaftLightDirection(float t){
		float sun = BehaviourSunsetIntensity(SURFACE_LIGHT_LUMINOSITY_DAY, SURFACE_LIGHT_LUMINOSITY_ZERO, t);
		float moon = BehaviourMoonsetIntensity(SURFACE_LIGHT_LUMINOSITY_ZERO, SURFACE_LIGHT_LUMINOSITY_NIGHT, t);
		Quaternion rotation;

		if(sun >= moon)
			rotation = Quaternion.Euler(SunRotationX(t), 0, SunRotationZ(t));
		else
			rotation = Quaternion.Euler(MoonRotationX(t), 0, MoonRotationZ(t));

		return -(rotation * Vector3.forward);
	}

	private float BehaviourLerp4(float sunrise, float day, float sunset, float night, float x){
		if(x >= 180 && x < 240)
			return Mathf.Lerp(night, sunrise, (x-180)/60f);
		else if(x >= 240 && x < 360)
			return sunrise;
		else if(x >= 360  && x < 540)
			return Mathf.Lerp(sunrise, day, (x-360)/180f);
		else if(x >= 540 && x < 1080)
			return day;
		else if(x >= 1080 && x < 1140)
			return Mathf.Lerp(day, sunset, (x-1080)/60f);
		else if(x >= 1140 && x < 1200)
			return Mathf.Lerp(sunset, night, (x-1140)/60f);
		else
			return night;
	}

	private float StarMapMultiplierLerp(float day, float night, float x){
		if(x >= 240 && x < 300)
			return Mathf.Lerp(night, day, (x-240)/60f);
		else if(x >= 300 && x < 1080)
			return day;
		else if(x >= 1080 && x < 1200)
			return Mathf.Lerp(day, night, (x-1080)/120f);
		else
			return night + (Mathf.Sin(x*STAR_MAP_VARIATION_FREQUENCY) * STAR_MAP_VARIATION_AMPLITUDE);
	}

	private float StarMapRotationLerp(float day, float night, float x){
		if(x < 300)
			return Mathf.Lerp(day, night, (x+300)/660);
		else if(x >= 1080)
			return Mathf.Lerp(day, night, (x-1080)/660);
		else
			return day;
	}

	private Color BehaviourColor4(Color sunrise, Color day, Color sunset, Color night, float x){
		if(x >= 180 && x < 240)
			return Color.Lerp(night, sunrise, (x-180)/60f);
		else if(x >= 240 && x < 360)
			return sunrise;
		else if(x >= 360  && x < 540)
			return Color.Lerp(sunrise, day, (x-360)/180f);
		else if(x >= 540 && x < 1080)
			return day;
		else if(x >= 1080 && x < 1140)
			return Color.Lerp(day, sunset, (x-1080)/60f);
		else if(x >= 1140 && x < 1200)
			return Color.Lerp(sunset, night, (x-1140)/60f);
		else
			return night;
	}

	private float4 BehaviourFloat4(float4 sunrise, float4 day, float4 sunset, float4 night, float x){
		return ColorToFloat4(BehaviourColor4(Float4ToColor(sunrise), Float4ToColor(day), Float4ToColor(sunset), Float4ToColor(night), x));
	}

	private float BehaviourLerpDayNight(float day, float night, float x){
		if(x >= 180 && x < 240)
			return Mathf.Lerp(night, day, (x-180)/60f);
		else if(x >= 1140 && x < 1200)
			return Mathf.Lerp(day, night, (x-1140)/60f);
		else if(x < 180)
			return night;
		else if(x >= 1200)
			return night;
		else
			return day;
	}

	private float BehaviourSunsetIntensity(float day, float night, float x){
		if(x > 1140 && x <= 1200)
			return Mathf.Lerp(day, night, (x-1140)/60f);
		else if(x >= 240 && x < 300)
			return Mathf.Lerp(night, day, (x-240)/60f);
		else if(x >= 300 && x <= 1140)
			return day;
		else
			return night;
	}

	private float BehaviourMoonsetIntensity(float day, float night, float x){
		if(x > 360 && x <= 420)
			return Mathf.Lerp(night, day, (x-360)/60f);
		else if(x > 420 && x < 1080)
			return day;
		else if(x >= 1080 && x < 1140)
			return Mathf.Lerp(day, night, (x-1080)/60f);
		else
			return night;
	}

	/*
	Moonlight hands over to the sun without overlapping it: it fades out from 03:00 to 04:00, just before the sun starts rising (BehaviourSunsetIntensity),
	and fades in from 20:00 to 21:00, once the sun is down. HDRP's Physically Based Sky flickers between frames when two celestial lights are lit at once
	(see "Sky Flicker in Standalone Builds" in Common_Development_Problems.md). A moon disc with no light is fine, so the disc keeps BehaviourMoonsetDiameter.
	The surface shaft light for caves (SurfaceShaftLight) keeps BehaviourMoonsetIntensity, so cave shafts have no dark dip at the handover
	*/
	private float BehaviourMoonlightIntensity(float day, float night, float x){
		if(x > 180 && x <= 240)
			return Mathf.Lerp(night, day, (x-180)/60f);
		else if(x > 240 && x < 1200)
			return day;
		else if(x >= 1200 && x < 1260)
			return Mathf.Lerp(day, night, (x-1200)/60f);
		else
			return night;
	}

	private float BehaviourMoonsetDiameter(float day, float night, float x){
		if(x > 180 && x <= 240){
			if(Mathf.Lerp(night, day, (x-180)/60f) > .024f)
				return Mathf.Lerp(night, day, (x-180)/60f);
			else
				return day;
		}
		else if(x > 240 && x < 1020)
			return day;
		else
			return night;
	}

	// Rotation for main Skybox light
	private float SunRotationX(float x){
		if(x > 240 && x <= 720)
			return Mathf.Lerp(0f, 90f, ClampTime(x));
		else if(x > 720 && x < 1200)
			return Mathf.Lerp(90f, 180f, ClampTime(x));
		else
			return 270f;
	}

	// Rotation for main Skybox light
	private float MoonRotationX(float x){
		if(x >= 1020 && x < 1440)
			return Mathf.Lerp(0f, 90f, (x-1020)/420f);
		else if(x < 420)
			return Mathf.Lerp(90f, 180f, x/420f);
		else
			return 270f;
	}

	// Rotation for Z component of Skybox Light
	private float SunRotationZ(float x){
		if(x > 240 && x <= 720)
			return Mathf.Lerp(0f, 30f, (x-240)/480);
		else if(x > 720 && x <= 1200)
			return Mathf.Lerp(30f, 0f, (x-720)/480);
		else
			return 0f;
	}

	// Rotation for Z component of Skybox Light
	private float MoonRotationZ(float x){
		if(x >= 1020 && x < 1440)
			return Mathf.Lerp(0f, 30f, (x-1020)/420f);
		else if(x < 420)
			return Mathf.Lerp(30f, 0f, x/420f);
		else
			return 0f;
	}

	// Clamps the current time to a float[0,1]
	private float ClampTime(float x){
		// Zero Lerp if below 4h
		if(x <= 240)
			return x/240f;
		// Zero Lerp after 20h
		else if(x >= 1200)
			return (x-1200)/240f;
		// Inclination until 12h
		else if(x <= 720)
			return (x-240)/480f;
		// Declination until 20h
		else
			return ((x-720)/480f);
	}

	// Lets the AmbientationTestingTool edit this ambience live. Values that were the same along the whole day stay that way
	public void SetValues(AmbientationTestingTool att){
		SetPhases(ref horizonTintSunrise, ref horizonTintDay, ref horizonTintSunset, ref horizonTintNight, att.horizonTint_sunrise, att.horizonTint_day, att.horizonTint_sunset, att.horizonTint_night);
		SetPhases(ref zenithTintSunrise, ref zenithTintDay, ref zenithTintSunset, ref zenithTintNight, att.zenithTint_sunrise, att.zenithTint_day, att.zenithTint_sunset, att.zenithTint_night);
		SetPhases(ref cloudTintSunrise, ref cloudTintDay, ref cloudTintSunset, ref cloudTintNight, att.cloudTint_sunrise, att.cloudTint_day, att.cloudTint_sunset, att.cloudTint_night);

		if(fogAttenuationSunrise == fogAttenuationDay && fogAttenuationDay == fogAttenuationSunset && fogAttenuationSunset == fogAttenuationNight){
			fogAttenuationSunrise = att.fogAttenuation;
			fogAttenuationSunset = att.fogAttenuation;
			fogAttenuationNight = att.fogAttenuation;
		}
		fogAttenuationDay = att.fogAttenuation;
		fogAlbedo = att.fogAlbedo;
		fogBaseHeight = att.fogBaseHeight;
		fogMaximumHeight = att.fogMaximumHeight;
		if(fogAmbientLightDay == fogAmbientLightNight)
			fogAmbientLightNight = att.fogAmbientLight;
		fogAmbientLightDay = att.fogAmbientLight;

		wbTemperature = att.wbTemperature;
		wbTint = att.wbTint;

		gainSunrise = ColorToFloat4(att.gain_sunrise);
		gainDay = ColorToFloat4(att.gain_day);
		gainSunset = ColorToFloat4(att.gain_sunset);
		gainNight = ColorToFloat4(att.gain_night);

		if(sunIntensityDay == sunIntensityNight)
			sunIntensityNight = att.lightIntensity;
		sunIntensityDay = att.lightIntensity;
		sunRotation = new Vector3(att.sunRotation.x, sunRotation.y, att.sunRotation.y);
		sunColor = att.sunColor;

		exposureOffset = att.expOffset;
		rainSpawnRate = att.rainSpawnRate;
	}

	private void SetPhases(ref Color sunrise, ref Color day, ref Color sunset, ref Color night, Color newSunrise, Color newDay, Color newSunset, Color newNight){
		sunrise = newSunrise;
		day = newDay;
		sunset = newSunset;
		night = newNight;
	}

	public Color _ht_d(){return horizonTintDay;}
	public Color _ht_sr(){return horizonTintSunrise;}
	public Color _ht_ss(){return horizonTintSunset;}
	public Color _ht_n(){return horizonTintNight;}
	public Color _zt_d(){return zenithTintDay;}
	public Color _zt_sr(){return zenithTintSunrise;}
	public Color _zt_ss(){return zenithTintSunset;}
	public Color _zt_n(){return zenithTintNight;}
	public float _fa(){return fogAttenuationDay;}
	public Color _falb(){return fogAlbedo;}
	public float _fbh(){return fogBaseHeight;}
	public float _fal(){return fogAmbientLightDay;}
	public float _fmh(){return fogMaximumHeight;}
	public Color _ct_d(){return cloudTintDay;}
	public Color _ct_sr(){return cloudTintSunrise;}
	public Color _ct_ss(){return cloudTintSunset;}
	public Color _ct_n(){return cloudTintNight;}
	public float _wbte(){return wbTemperature;}
	public float _wbti(){return wbTint;}
	public float _li(){return sunIntensityDay;}
	public float2 _sr(){return new float2(sunRotation.x, sunRotation.z);}
	public Color _sc(){return sunColor;}
	public Color _g_d(){return Float4ToColor(gainDay);}
	public Color _g_sr(){return Float4ToColor(gainSunrise);}
	public Color _g_ss(){return Float4ToColor(gainSunset);}
	public Color _g_n(){return Float4ToColor(gainNight);}
	public int _rsp(){return rainSpawnRate;}
	public float _eo(){return exposureOffset;}

	private static float4 ColorToFloat4(Color c){
		return new float4(c.r, c.g, c.b, c.a);
	}

	private static Color Float4ToColor(float4 f){
		return new Color(f.x, f.y, f.z, f.w);
	}

	private static void ReadPhases(PhaseColorProfile p, string field, Action<string> error, out Color sunrise, out Color day, out Color sunset, out Color night, float defaultAlpha=1f){
		sunrise = ReadColor(p.sunrise, $"{field}.sunrise", error, defaultAlpha);
		day = ReadColor(p.day, $"{field}.day", error, defaultAlpha);
		sunset = ReadColor(p.sunset, $"{field}.sunset", error, defaultAlpha);
		night = ReadColor(p.night, $"{field}.night", error, defaultAlpha);
	}

	// [r, g, b] or [r, g, b, a]. A missing alpha takes the default one (1 for colors, 0 for gains, whose alpha is an offset)
	private static Color ReadColor(float[] values, string field, Action<string> error, float defaultAlpha=1f){
		if(values == null || values.Length < 3 || values.Length > 4){
			error($"{field}: needs [r, g, b] or [r, g, b, a]");
			return Color.black;
		}

		return new Color(values[0], values[1], values[2], values.Length == 4 ? values[3] : defaultAlpha);
	}

	private static Vector3 ReadVector(float[] values, string field, Action<string> error){
		if(values == null || values.Length == 0)
			return Vector3.zero;
		if(values.Length != 3){
			error($"{field}: needs [x, y, z] in degrees");
			return Vector3.zero;
		}

		return new Vector3(values[0], values[1], values[2]);
	}

	private static CelestialMode ReadMode(string value, string field, Action<string> error){
		CelestialMode mode;

		if(!Enum.TryParse(value, out mode) || !Enum.IsDefined(typeof(CelestialMode), mode)){
			error($"{field}: '{value}' isn't one of {string.Join(", ", Enum.GetNames(typeof(CelestialMode)))}");
			return CelestialMode.CYCLE;
		}

		return mode;
	}

	private static CelestialBodyLook ReadLook(CelestialLookProfile p, Action<string> error){
		HDAdditionalLightData.CelestialBodyShadingSource shading;

		if(!Enum.TryParse(p.shadingSource, out shading)){
			error($"moon.look.shadingSource: '{p.shadingSource}' isn't one of {string.Join(", ", Enum.GetNames(typeof(HDAdditionalLightData.CelestialBodyShadingSource)))}");
			return null;
		}

		return new CelestialBodyLook{
			shadingSource = shading,
			moonPhase = p.moonPhase,
			moonPhaseRotation = p.moonPhaseRotation,
			earthshine = p.earthshine,
			diameterMultiplierMode = p.diameterMultiplierMode,
			diameterMultiplier = p.diameterMultiplier,
			diameterOverride = p.diameterOverride,
			surfaceTint = ReadColor(p.surfaceTint, "moon.look.surfaceTint", error),
			flareSize = p.flareSize,
			flareFalloff = p.flareFalloff,
			flareTint = ReadColor(p.flareTint, "moon.look.flareTint", error),
			flareMultiplier = p.flareMultiplier
		};
	}
}
