using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

/*
Client only. The sky of the stages behind menus: a copy of the Game scene's Skybox, as AmbientHandler shows it in the biome of the stage. It has the same volume
(sky, stars, fog, exposure, color grading and ACES tonemapping), the same sun (see SkyLights) and the same quality options, but its time stands still and
it never has clouds or a moon.
	The Game scene's profile is copied, and never written: AmbientHandler leaves in it the look of the last world.
	The menu's camera only sees the volume of the stage while one is shown. Menus over a stage are drawn over the finished image (Screen Space - Overlay), so
	the exposure and the color grading of a biome don't change their colors
*/
public class MenuStageSkybox{
	private static readonly string VOLUME_NAME = "Menu Stage Skybox";
	// The volume has a layer of its own, so the cameras that take pictures of the menus keep the look of the Menu scene (see CharacterPictures)
	private static readonly string VOLUME_LAYER = "TransparentFX";
	private static readonly float VOLUME_PRIORITY = 10f;

	private static readonly WeatherState WEATHER = WeatherState.SUNNY; // The only one without clouds
	private static readonly float SUN_INTENSITY = 6.2f; // Lux of the sun over the Surface. Brighter than in a world, where it's 4
	private static readonly Vector2 BREEZE = new Vector2(0.05f, 0.03f); // Wind of the grass and leaves (see GlobalWindHandler.SetStillWeather)

	private static readonly int FLOOR_LIGHT_ID = Shader.PropertyToID("_SkyLightMultiplier");
	private static readonly int LIGHT_FLOOR_ID = Shader.PropertyToID("_VoxelLightFloor");
	private static readonly int LIGHT_AMBIENT_ID = Shader.PropertyToID("_VoxelLightAmbient");

	private Light sun;
	private HDAdditionalLightData hdSun;
	private SkyLights lights;
	private WeatherCast weather = new WeatherCast();

	private GameObject volumeObject;
	private VolumeProfile profile;
	private PhysicallyBasedSky sky;
	private CloudLayer clouds;
	private WhiteBalance whiteBalance;
	private Fog fog;
	private LiftGammaGain lgg;
	private Exposure exposure;
	private IndirectLightingController indirectLighting;

	// The menu's camera, and how it is in the scene, for menus without a stage
	private HDAdditionalCameraData camera;
	private LayerMask sceneVolumes;
	private bool sceneFrameSettings;
	private HDAdditionalCameraData.AntialiasingMode sceneAntialiasing;


	// gameSkybox is the profile of the Game scene's Skybox. sun is a copy of its Sun, with its lens flare
	public MenuStageSkybox(Transform parent, VolumeProfile gameSkybox, Camera menuCamera, Light sun){
		Volume volume;

		this.sun = sun;
		this.hdSun = sun.GetComponent<HDAdditionalLightData>();
		this.lights = new SkyLights(sun, this.hdSun, null, null, sun.GetComponent<LensFlareComponentSRP>(), null);
		this.weather.SetSteadyWeather(WEATHER);

		this.camera = menuCamera.GetComponent<HDAdditionalCameraData>();
		this.sceneVolumes = this.camera.volumeLayerMask;
		this.sceneFrameSettings = this.camera.customRenderingSettings;
		this.sceneAntialiasing = this.camera.antialiasing;

		this.volumeObject = new GameObject(VOLUME_NAME);
		this.volumeObject.SetActive(false);
		this.volumeObject.layer = LayerMask.NameToLayer(VOLUME_LAYER);
		this.volumeObject.transform.SetParent(parent);
		volume = this.volumeObject.AddComponent<Volume>();
		volume.isGlobal = true;
		volume.priority = VOLUME_PRIORITY;
		volume.weight = 1f;
		volume.sharedProfile = gameSkybox;
		// Volume.profile makes a copy of the shared profile and of everything in it
		this.profile = volume.profile;

		this.profile.TryGet<PhysicallyBasedSky>(out this.sky);
		this.profile.TryGet<CloudLayer>(out this.clouds);
		this.profile.TryGet<WhiteBalance>(out this.whiteBalance);
		this.profile.TryGet<Fog>(out this.fog);
		this.profile.TryGet<LiftGammaGain>(out this.lgg);
		this.profile.TryGet<Exposure>(out this.exposure);
		this.profile.TryGet<IndirectLightingController>(out this.indirectLighting);
		StopSkyRebuilds();
		TurnOnColorGrading();
	}

	/*
	Shows the sky of a stage
		feet: where the character stands in the scene
		naturalLight: Natural Voxel Light there, from 0 to 15. It says whether the stage is a cave, like the light around the player's camera does in a world
	*/
	public void Show(MenuStageProfile stage, Vector3 feet, int naturalLight){
		AmbientPreset ambience = stage.GetAmbience();
		float time = stage.light.time;
		float caveFactor = AmbientHandler.GetCaveFactor(naturalLight) * ambience.GetCaveDarkness();
		// Stages are lower than the land of their biome, and the fog gets thinner with the height. So the stage gets the fog of where its land would be
		float worldHeight = (int)stage.GetLayer() * Chunk.chunkDepth + stage.light.height;

		ShowVolume(ambience, time, caveFactor, feet.y - worldHeight);
		ShowLights(ambience, time, caveFactor, new Vector3(feet.x, worldHeight, feet.z));
		ShowVoxelLight(ambience, time, caveFactor, feet);
		ShowCamera(stage.light.shadowDistance);
	}

	// Leaves the Menu scene as it was
	public void Hide(){
		this.volumeObject.SetActive(false);
		this.sun.gameObject.SetActive(false);

		this.camera.volumeLayerMask = this.sceneVolumes;
		this.camera.customRenderingSettings = this.sceneFrameSettings;
		this.camera.antialiasing = this.sceneAntialiasing;
		GraphicsSettingsApplier.RemoveQuality();
	}

	// Only when the scene closes. The volume and the sun go with it
	public void Destroy(){
		foreach(VolumeComponent component in this.profile.components)
			Object.Destroy(component);

		Object.Destroy(this.profile);
	}

	/*
	The sky of a stage stands still, so HDRP only rebuilds its light when it changes: when another stage is shown. The Game scene's profile rebuilds it every
	frame (Update Mode Realtime, Update Period 0), which made stages blink (see "Blinking Menu Stages" in Common_Development_Problems.md)
	*/
	private void StopSkyRebuilds(){
		this.sky.updateMode.Override(EnvironmentUpdateMode.OnChanged);
	}

	// Stages always have ACES tonemapping and the game's color adjustments. The rest of the Menu scene has neither (see MenuVolume)
	private void TurnOnColorGrading(){
		Tonemapping tonemapping;
		ColorAdjustments adjustments;

		if(this.profile.TryGet<Tonemapping>(out tonemapping)){
			tonemapping.active = true;
			tonemapping.mode.Override(TonemappingMode.ACES);
		}

		if(this.profile.TryGet<ColorAdjustments>(out adjustments)){
			adjustments.active = true;
			adjustments.contrast.overrideState = true;
			adjustments.saturation.overrideState = true;
		}
	}

	// Every value AmbientHandler writes in the profile (see SetStats, ApplyWeatherChanges and CommitSky), as the copy starts with the ones of the last world.
	// Of the clouds, only that there are none
	private void ShowVolume(AmbientPreset ambience, float time, float caveFactor, float heightOffset){
		bool isSurface = ambience.IsSurface();

		this.sky.horizonTint.value = ambience.GetHorizonTint(time);
		this.sky.zenithTint.value = ambience.GetZenithTint(time);
		this.sky.groundTint.value = ambience.GetGroundTint();
		this.sky.spaceEmissionMultiplier.value = ambience.GetStarMapMultiplier(time);
		this.sky.spaceRotation.value = ambience.GetStarMapRotation(time);

		// Only ambiences with sky have weather
		this.fog.meanFreePath.value = ambience.GetFogAttenuation(time) * (isSurface ? this.weather.GetFogMultiplier() : 1f);
		this.fog.maximumHeight.value = ambience.GetFogMaxHeight(time) + (isSurface ? this.weather.GetMaximumHeight() : 0f) + heightOffset;
		this.fog.baseHeight.value = ambience.GetFogBaseHeight(time) + heightOffset;
		this.fog.albedo.value = ambience.GetFogAlbedo(time) - (isSurface ? this.weather.GetSubtractiveFogColor() : Color.clear);
		this.fog.globalLightProbeDimmer.value = ambience.GetFogAmbientLight(time) * AmbientHandler.GetCaveFogMultiplier(caveFactor);
		this.fog.anisotropy.value = ambience.GetFogAnisotropy(time) * this.weather.GetFogAnisotropyMultiplier();

		this.clouds.opacity.value = 0f;

		this.whiteBalance.temperature.value = ambience.GetWhiteBalanceTemperature();
		this.whiteBalance.tint.value = ambience.GetWhiteBalanceTint();
		this.lgg.gain.value = ambience.GetGain(time);
		if(this.indirectLighting != null)
			this.indirectLighting.indirectDiffuseLightingMultiplier.value = ambience.GetIndirectDiffuse(time);

		// With the player's Brightness, like in AmbientHandler.Start
		this.exposure.compensation.value = AmbientPreset.EXPOSURE_METERING_COMPENSATION + Configurations.brightness * 0.01f;
		AmbientHandler.SetExposureLimits(this.exposure, ambience.GetExposureBase(), caveFactor);

		this.volumeObject.SetActive(true);
	}

	private void ShowLights(AmbientPreset ambience, float time, float caveFactor, Vector3 worldPosition){
		this.lights.SetVolumetrics(ambience.GetLightVolumetricDimmer(), caveFactor);
		this.lights.Commit(ambience, ambience, time, 1f, caveFactor);

		// The sun of Hell, the Core and the caves is the one of a world
		if(ambience.IsSurface() && AmbientPreset.IsSunUp(time))
			this.sun.intensity = SUN_INTENSITY;

		this.lights.Turn(ambience, time, worldPosition);
		this.lights.UpdateSkyInteraction();
		this.lights.SetFlares(ambience, (int)time, this.weather.GetFlareMultiplier());

		this.sun.gameObject.SetActive(true);
	}

	// Values of the voxel shaders. The last game session may have ended in a cave, near moving lights or in the rain
	private void ShowVoxelLight(AmbientPreset ambience, float time, float caveFactor, Vector3 feet){
		ShaderLoader.ResetVoxelGlobals();
		GlobalWindHandler.SetStillWeather(BREEZE);
		Shader.SetGlobalFloat(FLOOR_LIGHT_ID, ambience.GetFloorLighting(time));
		Shader.SetGlobalFloat(LIGHT_FLOOR_ID, ambience.GetVoxelLightFloor());
		Shader.SetGlobalFloat(LIGHT_AMBIENT_ID, ambience.GetVoxelAmbient());
		AmbientHandler.SetShaftLight(ambience, ambience, 1f, time);
		AmbientHandler.SetDarkAdaptation(feet, caveFactor);
	}

	// The camera draws what the player's camera draws in game, with the options of the Graphics tab
	private void ShowCamera(float shadowDistance){
		this.camera.volumeLayerMask = 1 << this.volumeObject.layer;
		this.camera.customRenderingSettings = false;
		GraphicsSettingsApplier.ApplyQuality(this.hdSun, null, this.camera, shadowDistance, this.volumeObject.layer);
	}
}
