using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

/*
Applies the Video options of config.cfg (see Configurations) to the game. Client only: the Server has no window and caps itself
(see ChunkLoader_Server.Start)
	ApplyDisplay: window mode, resolution and refresh rate, VSync and the FPS Limit. Called by MenuManager after config.cfg is read,
		and by OptionsMenu when the options are saved. The window is only changed when it differs from what is asked, so calling it
		again costs nothing
	ApplyQuality: the Graphics tab's quality options (see GraphicsQuality). Called by ChunkLoader when a game starts, by
		GameSettingsApplier when they change inside a world, and by MenuStageSkybox whenever a stage is shown behind a menu. A global volume above the scene's overrides only quality parameters, so the biome-driven ones
		(fog colour, exposure...) still come from the scene's volume and AmbientHandler
	Render Scale is applied with the quality options, only to the camera they're given (see SetRenderScale)
	Brightness is not applied here: AmbientHandler adds it to the exposure (RefreshBrightness)
See Game Details/Graphics_Options.md
*/
public static class GraphicsSettingsApplier{
	// Window modes, as saved in config.cfg (window_mode) and listed in Window Mode
	public static readonly int WINDOW_FULLSCREEN = 0;
	public static readonly int WINDOW_BORDERLESS = 1;
	public static readonly int WINDOW_WINDOWED = 2;

	// Choices of the FPS Limit, in its order. 0 is no limit
	public static readonly int[] FPS_CAPS = {0, 30, 60, 120, 144, 165, 240};


	// Render Scale, in percentage of the resolution. HDRPAsset.asset must allow the same range (minPercentage and maxPercentage)
	public static readonly int MIN_RENDER_SCALE = 50;
	public static readonly int FULL_RENDER_SCALE = 100;


	// Application.targetFrameRate's value for "no limit"
	private static readonly int NO_FRAME_LIMIT = -1;

	// The quality volume is above the scene's volume (priority 0) and the vignette volumes (1 and up)
	private static readonly float QUALITY_VOLUME_PRIORITY = 100f;
	private static readonly string QUALITY_VOLUME_NAME = "Graphics Settings Volume";
	// Farthest the sun's and moon's shadows reach. They also stop where the loaded world ends (see GetShadowDistance)
	private static readonly float MAX_SHADOW_DISTANCE = 300f;
	// Shadow cascades of each Shadows level (Low to Ultra). The sun's shadow map size comes from the light's level: 1024, 2048, 3072, 4096
	private static readonly int[] SHADOW_CASCADES = {2, 3, 4, 4};
	// HDRP's quality tiers (HDRPAsset.asset): 0 Low, 1 Medium, 2 High. Post-processing's Low and High use Bloom's Low and High tiers
	private static readonly int[] POST_PROCESSING_TIERS = {0, 2};

	// The settings volume of the current scene, made by CreateSettingsVolume. A new one replaces it, and destroys the old profile
	private static GameObject settingsHolder;
	private static VolumeProfile settingsProfile;

	// Render Scale in use. Configurations has the one being picked in Options, which may still be cancelled
	private static float appliedRenderScale = FULL_RENDER_SCALE;


	public static void ApplyDisplay(){
		Resolution resolution;
		FullScreenMode mode;

		// A headless process has no window to change
		if(Application.isBatchMode)
			return;

		resolution = GetConfiguredResolution();
		mode = ToFullScreenMode(Configurations.windowMode);

		if(Screen.width != resolution.width || Screen.height != resolution.height || Screen.fullScreenMode != mode || (mode == FullScreenMode.ExclusiveFullScreen && !SameRefreshRate(Screen.currentResolution, resolution)))
			Screen.SetResolution(resolution.width, resolution.height, mode, resolution.refreshRateRatio);

		QualitySettings.vSyncCount = Configurations.vsyncOn ? 1 : 0;
		Application.targetFrameRate = Configurations.fpsCap > 0 ? Configurations.fpsCap : NO_FRAME_LIMIT;
	}

	/*
	A global volume above the scene's (and the vignette volumes), with an empty runtime profile for the settings to override.
	The scene owns the object, so it goes with the scene; the previous scene's profile is destroyed here
	*/
	private static VolumeProfile CreateSettingsVolume(int layer){
		Volume volume;

		RemoveQuality();

		settingsHolder = new GameObject(QUALITY_VOLUME_NAME);
		settingsHolder.layer = layer;
		volume = settingsHolder.AddComponent<Volume>();
		settingsProfile = ScriptableObject.CreateInstance<VolumeProfile>();
		volume.isGlobal = true;
		volume.priority = QUALITY_VOLUME_PRIORITY;
		volume.weight = 1f;
		volume.profile = settingsProfile;
		return settingsProfile;
	}

	// Takes the quality options back, for menus without a stage behind them
	public static void RemoveQuality(){
		if(settingsHolder != null){
			// Destroyed at the end of the frame, so it's turned off until then
			settingsHolder.SetActive(false);
			Object.Destroy(settingsHolder);
		}

		if(settingsProfile != null)
			Object.Destroy(settingsProfile);

		settingsHolder = null;
		settingsProfile = null;
	}

	// Applies the quality options to the Game scene
	public static void ApplyQuality(ChunkLoader cl){
		HDAdditionalLightData sun = null;
		HDAdditionalLightData moon = null;
		HDAdditionalCameraData camera = null;

		if(cl.ambientHandler != null){
			sun = cl.ambientHandler.hdLight;
			moon = cl.ambientHandler.hdLightMoon;
		}

		if(cl.playerRaycast != null && cl.playerRaycast.playerCamera != null)
			camera = cl.playerRaycast.playerCamera.GetComponent<HDAdditionalCameraData>();

		ApplyQuality(sun, moon, camera, GetShadowDistance(), 0);
	}

	/*
	Applies the quality options to a sun, a moon and a camera. AO and Reflections levels 1-3 are HDRP's tiers 0-2; Off turns them off.
	Shadows are never off: their level only picks the map size and cascades. layer is the one of the volume, which the camera must see
	*/
	public static void ApplyQuality(HDAdditionalLightData sun, HDAdditionalLightData moon, HDAdditionalCameraData camera, float shadowDistance, int layer){
		VolumeProfile profile = CreateSettingsVolume(layer);
		int shadowLevel = GraphicsQuality.ClampLevel(Configurations.shadowQuality, GraphicsQuality.SHADOW_LEVELS);

		// Shadows: cascades and distance here, map size on the lights
		HDShadowSettings shadows = profile.Add<HDShadowSettings>();
		shadows.cascadeShadowSplitCount.Override(SHADOW_CASCADES[shadowLevel]);
		shadows.maxShadowDistance.Override(shadowDistance);
		SetShadowLevel(sun, shadowLevel);
		SetShadowLevel(moon, shadowLevel);

		// Ambient Occlusion: an intensity of 0 is how HDRP turns it off
		ScreenSpaceAmbientOcclusion ao = profile.Add<ScreenSpaceAmbientOcclusion>();

		if(Configurations.ambientOcclusion == GraphicsQuality.AO_OFF)
			ao.intensity.Override(0f);
		else
			ao.quality.Override(Configurations.ambientOcclusion - 1);

		/*
		Reflections. HDRP switches them separately for opaque and transparent surfaces, and water and ice are transparent
		(LiquidMaterial, IceMaterial), so Off turns both off. Levels 1-3 leave enabledTransparent to the scene's profile
		*/
		ScreenSpaceReflection ssr = profile.Add<ScreenSpaceReflection>();

		if(Configurations.reflections == GraphicsQuality.REFLECTIONS_OFF){
			ssr.enabled.Override(false);
			ssr.enabledTransparent.Override(false);
		}
		else{
			ssr.enabled.Override(true);
			ssr.quality.Override(Configurations.reflections - 1);
		}

		// Fog: only its volumetric quality, the rest is the biome's
		Fog fog = profile.Add<Fog>();
		fog.quality.Override(Configurations.fogQuality);

		// Post-processing
		Bloom bloom = profile.Add<Bloom>();
		bloom.quality.Override(POST_PROCESSING_TIERS[GraphicsQuality.ClampLevel(Configurations.postProcessing, GraphicsQuality.POST_LEVELS)]);

		SetAntiAliasing(camera);
		SetRenderScale(camera);
	}

	/*
	Shadows stop where the loaded world ends: the player's chunk plus Render Distance chunks around it. Past that there is nothing to
	cast or receive them, so spreading the cascades to MAX_SHADOW_DISTANCE would only blur the shadows near the player
	*/
	public static float GetShadowDistance(){
		return Mathf.Min(MAX_SHADOW_DISTANCE, (World.renderDistance + 1) * Chunk.chunkWidth);
	}

	// Shadow map size of a light, by a level of the Shadows option
	private static void SetShadowLevel(HDAdditionalLightData light, int level){
		if(light == null)
			return;

		light.SetShadowResolutionOverride(false);
		light.SetShadowResolutionLevel(level);
	}

	private static void SetAntiAliasing(HDAdditionalCameraData camera){
		if(camera == null)
			return;

		if(Configurations.antiAliasing == GraphicsQuality.AA_FXAA)
			camera.antialiasing = HDAdditionalCameraData.AntialiasingMode.FastApproximateAntialiasing;
		else if(Configurations.antiAliasing == GraphicsQuality.AA_SMAA){
			camera.antialiasing = HDAdditionalCameraData.AntialiasingMode.SubpixelMorphologicalAntiAliasing;
			camera.SMAAQuality = HDAdditionalCameraData.SMAAQualityLevel.High;
		}
		else if(Configurations.antiAliasing == GraphicsQuality.AA_TAA)
			camera.antialiasing = HDAdditionalCameraData.AntialiasingMode.TemporalAntialiasing;
		else
			camera.antialiasing = HDAdditionalCameraData.AntialiasingMode.None;
	}

	/*
	Render Scale, through HDRP's dynamic resolution (dynamicResolutionSettings of HDRPAsset.asset). Only the camera is scaled: the UI is drawn
	over its image, at full resolution
		At 100% dynamic resolution is off, so the game looks as if the option didn't exist
		Under 100%, FSR 1 enlarges the image. It's the asset's filter (upsampleFilter), and the asset has no other upscaler
	*/
	private static void SetRenderScale(HDAdditionalCameraData camera){
		if(camera == null)
			return;

		appliedRenderScale = Configurations.renderScale;
		DynamicResolutionHandler.SetDynamicResScaler(GetAppliedRenderScale, DynamicResScalePolicyType.ReturnsPercentage);

		camera.allowDynamicResolution = Configurations.renderScale < FULL_RENDER_SCALE;
	}

	private static float GetAppliedRenderScale(){return appliedRenderScale;}

	public static FullScreenMode ToFullScreenMode(int windowMode){
		if(windowMode == WINDOW_FULLSCREEN)
			return FullScreenMode.ExclusiveFullScreen;
		if(windowMode == WINDOW_WINDOWED)
			return FullScreenMode.Windowed;
		return FullScreenMode.FullScreenWindow;
	}

	/*
	Every resolution the monitor offers, one per size and refresh rate, from the largest and fastest down. Shown in the list of Resolution
		Screen.resolutions may list a size and rate twice (refresh rates that only differ in decimals, like 59.94 and 60), so those are merged
	*/
	public static List<Resolution> GetResolutions(){
		List<Resolution> list = new List<Resolution>();
		HashSet<long> seen = new HashSet<long>();
		Resolution[] all = Screen.resolutions;

		for(int i = all.Length - 1; i >= 0; i--){
			long key = ((long)all[i].width << 32) | ((long)all[i].height << 12) | (long)GetHz(all[i]);

			if(seen.Add(key))
				list.Add(all[i]);
		}

		list.Sort(CompareResolutions);
		return list;
	}

	// The resolution of config.cfg, or the monitor's own when it is 0 or no longer offered (another monitor, a typo)
	public static Resolution GetConfiguredResolution(){
		List<Resolution> resolutions;
		Resolution best = Screen.currentResolution;
		bool found = false;

		if(Configurations.resolutionWidth <= 0 || Configurations.resolutionHeight <= 0)
			return GetNativeResolution();

		resolutions = GetResolutions();

		// The same size at the saved refresh rate, else the same size at its fastest rate (the list is sorted fastest first)
		foreach(Resolution r in resolutions){
			if(r.width != Configurations.resolutionWidth || r.height != Configurations.resolutionHeight)
				continue;

			if(!found){
				best = r;
				found = true;
			}
			if(GetHz(r) == Configurations.refreshRate)
				return r;
		}

		return found ? best : GetNativeResolution();
	}

	// The monitor's own resolution: the desktop's size and refresh rate
	public static Resolution GetNativeResolution(){
		Resolution native = Screen.currentResolution;

		// In a window, currentResolution is still the desktop's; Screen.mainWindowDisplayInfo is the monitor the game is on
		DisplayInfo display = Screen.mainWindowDisplayInfo;

		if(display.width > 0 && display.height > 0){
			native.width = display.width;
			native.height = display.height;
			native.refreshRateRatio = display.refreshRate;
		}

		return native;
	}

	// Refresh rate rounded to whole Hz, as saved in config.cfg
	public static int GetHz(Resolution resolution){
		return Mathf.RoundToInt((float)resolution.refreshRateRatio.value);
	}

	private static bool SameRefreshRate(Resolution a, Resolution b){
		return GetHz(a) == GetHz(b);
	}

	// Largest first, then fastest first
	private static int CompareResolutions(Resolution a, Resolution b){
		if(a.width != b.width)
			return b.width.CompareTo(a.width);
		if(a.height != b.height)
			return b.height.CompareTo(a.height);
		return GetHz(b).CompareTo(GetHz(a));
	}
}
