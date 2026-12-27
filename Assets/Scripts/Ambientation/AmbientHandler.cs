using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.Rendering;
using Unity.Mathematics;
using System.Reflection;

public class AmbientHandler : MonoBehaviour
{
    // Weather Reference
    [System.NonSerialized]
    public WeatherCast weatherCast = new WeatherCast();

    // Unity References
    public GameObject lightObject;
	public Transform skyboxLight;
	public Light skyDirectionalLight;
    public HDAdditionalLightData hdLight;
    public Light moonDirectionalLight;
    public HDAdditionalLightData hdLightMoon;
	public TimeOfDay timer;
    public PlayerPositionHandler playerPositionHandler;
    public LensFlareComponentSRP dayFlare;
    public LensFlareComponentSRP nightFlare;

    // Particles
    private ParticleSystem currentParticleSystem;
    public ParticleSystem rainParticleSystem;
    public ParticleSystem snowParticleSystem;

    // Skybox Parameters
    public VolumeProfile volume;
    private PhysicallyBasedSky pbsky;
    private CloudLayer clouds;
    private WhiteBalance whiteBalance;
    private Fog fog;
    private LiftGammaGain lgg;
    private Exposure exposure;
    private IndirectLightingController indirectLighting;
    private float sunVolumetricDimmer;
    private float moonVolumetricDimmer;
    private float lightVolumetricDimmer = 1f;   // Preset's volumetric dimmer, kept so the moon's can follow its direct dimmer (see CommitSky)

    // Cave Factor: 0 under the open sky, 1 when the camera is enclosed (see UpdateCaveFactor)
    private ChunkLoader cl;
    private float caveFactor = 0f;
    private float caveTarget = 0f;
    private float caveSampleTimer = 0f;
    private static readonly float CAVE_SAMPLE_INTERVAL = 0.25f;
    private static readonly float CAVE_FADE_SPEED = 0.5f;
    private static readonly int CAVE_LIGHT_DARK = 4;
    private static readonly int CAVE_LIGHT_OPEN = 12;
    // Fraction of the fog's sky light kept inside caves
    private static readonly float CAVE_FOG_AMBIENT_KEPT = 0f;
    // Dark Adaptation (see VoxelLightIntensity.hlsl): faint glow of unlit surfaces near the camera inside caves, in nits at the camera
    private static readonly float DARK_ADAPTATION_INTENSITY = 0.045f;
    private static readonly float DARK_ADAPTATION_RADIUS = 30f;
    private static readonly int DARK_ADAPTATION_ID = Shader.PropertyToID("_DarkAdaptation");
    private static readonly int DARK_ADAPTATION_CENTER_ID = Shader.PropertyToID("_DarkAdaptationCenter");
    private static readonly int SHAFT_LIGHT_ID = Shader.PropertyToID("_VoxelShaftLight");
    private static readonly int SHAFT_LIGHT_DIRECTION_ID = Shader.PropertyToID("_VoxelShaftDirection");
    private static readonly int SHAFT_AMBIENT_ID = Shader.PropertyToID("_VoxelShaftAmbient");

    // Update variables
    private const int FRAMES_TO_CHANGE = 180;
    private int updateTimer = 0;
    private bool isTransitioning = false;
    private int currentTick;
    private int lastTick;
    private int lastTime;
    private float delta;

    // Sky Commit: every value of HDRP's sky hash is written together, a few times per second (see CommitSky)
    private static readonly float SKY_COMMIT_INTERVAL = 0.25f;
    // The sun turns once every SUN_ROTATION_COMMITS commits (about twice per second), since a sun that turns too often makes its shadows sizzle (see Voxel_Lighting.md)
    private static readonly int SUN_ROTATION_COMMITS = 2;
    private float skyCommitTimer = 0f;
    private int sunRotationCommit = 0;

    // Ambient Presets
    private AmbientPreset currentPreset;
    private AmbientPreset lastPreset;

    // Moon look (see CelestialBodyLook). The scene's look is used by presets that don't define one
    private CelestialBodyLook defaultMoonLook;
    // The sun's disc is drawn with diameterOverride, so presets with a sun diameter of 0 hide it through it
    private float defaultSunDiscDiameter;
    private float defaultSunFlare;
    // Colour temperature tints of the scene's lights, baked into their colours so the gliding sun light can take the moon light's exact colour (see CommitSky)
    private Color sunColorTint = Color.white;
    private Color moonColorTint = Color.white;
    // Share of the moon in the gliding sun light (AmbientPreset.GetGlideBlend), for its volumetrics
    private float sunGlideBlend = 0f;
    // Whether the sun light was the lit light at the last commit. When it changes, both lights turn in that commit, so they match at the hand-off
    private bool sunLightWasLit = true;
    private AmbientPreset moonLookPreset;
    // The look the moon is currently drawn with, and whether its disc is shown (see SetMoon)
    private CelestialBodyLook currentMoonLook;
    private bool moonDiscVisible = true;
    /*
    Whether the moon's disc is drawn as an unlit body (see ApplyMoonShading), with the intensity it's drawn with. The moon light's Manual shading light
    (HDAdditionalLightData.sunColor and sunIntensity, internal to HDRP) is read once from the scene, so the disc can be matched to its Emission look
    */
    private bool moonBodyShading = false;
    private bool moonBodyWanted = false;
    private float moonDiscIntensity = 0f;
    private Color moonShadingSunColor = Color.white;
    private float moonShadingSunIntensity = 1f;

    // Wind
    private GlobalWindHandler windHandler;

    // Sky Capture: F8 in Debug Mode records the sky state of the next frames (see SkyDiagnostics)
    private SkyDiagnostics skyDiagnostics;
    // Sky Test (F11, Debug Mode): 0 = Normal, 1 = moon forced on, 2 = moon forced off. Read by SetMoon, set by SkyDiagnostics
    public int debugMoonMode = 0;

    // Particle System Cache
    private ParticleSystem.EmissionModule psEmission;

    // Precipitation Anchor: Custom simulation space of Rain (Snow uses World). Follows the player horizontally only, so falling particles
    // move sideways with the player but aren't dragged through the terrain by emitter rotation or vertical movement
    private Transform precipitationAnchor;

    // Precipitation emitters: height above the player. Rain falls fast, so it starts high above any terrain
    private static readonly float PRECIPITATION_HEIGHT = 260f;
    // Most degrees the wind tilts the rain away from a vertical fall, reached at the maximum wind power without rain and gusts
    private static readonly float RAIN_MAX_TILT = 50f;
    // Average seconds a raindrop takes to fall PRECIPITATION_HEIGHT, from RainPS's Start Speed and Velocity over Lifetime. Update it if they change
    private static readonly float RAIN_FALL_SECONDS = 3.4f;
    // Snow is emitted from code (see EmitSnow) through the open air around the player, like the leaf emitters, and only at points in direct sunlight,
    // so it never starts under a roof, whatever the roof's height. It falls slowly (1.0 to 1.8 blocks per second, SnowPS's Velocity over Lifetime).
    // SnowPS's Start Lifetime is short, so the flakes are always renewed around the player as they walk: most fade out in the air before
    // reaching the ground. The flake density is spawnRate x Start Lifetime / the volume below
    private static readonly float SNOW_SPAWN_HEIGHT = 24f;        // Top of the spawn volume, above the player
    private static readonly float SNOW_SPAWN_DEPTH = 8f;          // Bottom of the spawn volume, below the player (slopes and valleys in view)
    private static readonly float SNOW_SPAWN_AREA = 48f;          // Width of the spawn volume
    private static readonly int SNOW_SKY_LIGHT = 15;              // Natural light of voxels in direct sunlight (see Voxel_Lighting.md)
    private static readonly int SNOW_MAX_EMIT_PER_FRAME = 64;     // Flakes are dropped instead of bursting after a long frame
    private static readonly float SNOW_WORLD_TOP = (Chunk.chunkMaxY + 1) * Chunk.chunkDepth - 1f;
    private float snowRate = 0f;                                  // Flakes per second, set by ApplyWeatherChanges
    private float snowBudget = 0f;                                // Fraction of a flake carried to the next frame
    private Vector2 snowWind = Vector2.zero;                      // Wind velocity of the flakes (see ApplySnowMovement)
    private ParticleSystem.EmitParams snowEmitParams;
    private Vector4[] snowLights = new Vector4[SNOW_MAX_EMIT_PER_FRAME]; // Voxel light of the flakes emitted this frame, in order (see ApplySnowLight)
    private List<Vector4> snowCustomData = new List<Vector4>();          // Custom1 data of every flake, reused every frame
    // Snow movement (see ApplySnowMovement), with the same meaning as the wind and noise fields of the leaf emitters (EmitterProfile)
    private static readonly float SNOW_WIND_INFLUENCE = 1.5f;     // Horizontal speed of the flakes at maximum wind, in blocks per second
    private static readonly float SNOW_NOISE = 0.5f;              // Flutter strength without wind
    private static readonly float SNOW_NOISE_AT_MAX_WIND = 1.6f;  // Flutter multiplier at maximum wind
    private static readonly float SNOW_VERTICAL_NOISE = 0.3f;     // Vertical flutter relative to the horizontal one, so the fall speed stays steady

    // Volumetric fog contribution of realtime lights (torches, player VFX). Rain fog is so dense near the ground
    // that point lights would flood it, so their volumetrics are dimmed down to about cave fog levels while raining
    private float lightVolumetricMultiplier = 1f;
    private static readonly float RAIN_LIGHT_VOLUMETRIC_DIMMER = 0.125f;
    private static readonly float LIGHT_VOLUMETRIC_FADE_SPEED = 0.5f;

    void OnDestroy(){
        if(this.timer != null)
            this.timer.onTimeJump -= RefreshAfterTimeJump;

        if(this.skyDiagnostics != null)
            this.skyDiagnostics.Dispose();
        this.skyDiagnostics = null;

        GameObject.Destroy(this.lightObject);
        this.lightObject = null;
        if(this.precipitationAnchor != null)
            GameObject.Destroy(this.precipitationAnchor.gameObject);
        this.precipitationAnchor = null;
        this.skyDirectionalLight = null;
        this.hdLight = null;
        this.timer = null;
        this.dayFlare = null;
        this.nightFlare = null;
        this.volume = null;
        this.pbsky = null;
        this.clouds = null;
        this.whiteBalance = null;
        this.fog = null;
        this.lgg = null;
        this.exposure = null;
        this.indirectLighting = null;
        this.cl = null;
    }

    public void SetChunkLoader(ChunkLoader cl){
        this.cl = cl;
        BindWaterMaterial();
    }

    // The water wind reads its tuning from the chunks' water material. Called from both SetChunkLoader and Start, since either may come first
    private void BindWaterMaterial(){
        if(this.windHandler == null || this.cl == null || this.cl.rend == null)
            return;

        this.windHandler.SetWaterMaterial(this.cl.rend.GetWaterMaterial());
    }

    void Start(){
        this.volume.TryGet<PhysicallyBasedSky>(out this.pbsky);
        this.volume.TryGet<CloudLayer>(out this.clouds);
        this.volume.TryGet<WhiteBalance>(out this.whiteBalance);
        this.volume.TryGet<Fog>(out this.fog);
        this.volume.TryGet<LiftGammaGain>(out this.lgg);
        this.volume.TryGet<Exposure>(out this.exposure);
        this.volume.TryGet<IndirectLightingController>(out this.indirectLighting);

        // The Brightness option (hundredths of an EV) shifts the whole look; a positive compensation brightens
        this.exposure.compensation.value = AmbientPreset.EXPOSURE_METERING_COMPENSATION + Configurations.brightness * 0.01f;
        this.sunVolumetricDimmer = this.hdLight.volumetricDimmer;
        this.moonVolumetricDimmer = this.hdLightMoon.volumetricDimmer;
        this.defaultMoonLook = CelestialBodyLook.FromLight(this.hdLightMoon);
        this.currentMoonLook = this.defaultMoonLook;
        this.defaultSunDiscDiameter = this.hdLight.diameterOverride;
        this.defaultSunFlare = this.hdLight.flareMultiplier;
        this.sunColorTint = BakeColorTemperature(this.skyDirectionalLight);
        this.moonColorTint = BakeColorTemperature(this.moonDirectionalLight);
        ReadMoonShadingLight();

        this.windHandler = new GlobalWindHandler(this.clouds);
        BindWaterMaterial();

        this.skyDiagnostics = new SkyDiagnostics(this, this.skyDirectionalLight, this.moonDirectionalLight, this.clouds, this.windHandler, this.playerPositionHandler);

        this.currentParticleSystem = this.rainParticleSystem;
        this.psEmission = this.rainParticleSystem.emission;
        CreatePrecipitationAnchor();
        SetParticleSystem();

        currentPreset = BiomeLoader.GetAmbience(playerPositionHandler.GetCurrentBiomeCode());
        lastPreset = currentPreset;

        this.skyDirectionalLight.color = currentPreset.GetSunColor(0) * this.sunColorTint;
        this.moonDirectionalLight.color = currentPreset.GetMoonColor(0) * this.moonColorTint;

        this.weatherCast.SetFogNoise(this.timer.ToSeconds()*TimeOfDay.ticksForMinute, this.timer.days);
        this.weatherCast.SetWeatherNoise((int)((this.timer.days*1440) + this.timer.ToSeconds()), this.timer.days, GetMinuteFraction((int)this.timer.GetFakeTicks()));

        this.windHandler.InitRain(this.weatherCast.IsRaining());

        SetStats(this.timer.ToSeconds());
        ApplyWeatherChanges(0, this.timer.ToSeconds(), (int)this.timer.GetFakeTicks(), this.timer.days, currentPreset.IsSurface(), false);

        // The first commit also places the sun and moon
        this.sunRotationCommit = SUN_ROTATION_COMMITS - 1;
        CommitSky();
        this.skyCommitTimer = SKY_COMMIT_INTERVAL;

        this.timer.onTimeJump += RefreshAfterTimeJump;
    }

    /*
    The clock jumped (SetTime command): everything driven by the time of day is brought to the new time in this frame, instead of over the next ticks and
    Sky Commits. The world is as wet as the weather of the new time, since the clock skipped over the rain transition. The wind glides by itself (see GlobalWindHandler)
    */
    private void RefreshAfterTimeJump(){
        int time = this.timer.ToSeconds();
        uint days = this.timer.days;
        int savedTick = this.currentTick;
        float step = (float)this.updateTimer/FRAMES_TO_CHANGE;
        bool isSurface = this.currentPreset.IsSurface();

        this.delta = 0f;
        this.lastTime = time;

        this.weatherCast.SetFogNoise((int)((days*TimeOfDay.ticksForMinute*1440) + time*TimeOfDay.ticksForMinute), days);
        this.weatherCast.SetWeatherNoise((int)((days*1440) + time), days);
        this.windHandler.InitRain(this.weatherCast.IsRaining());

        // Every phase that Update spreads over the tick modulo (see SetStats, LerpStatus and ApplyWeatherChanges)
        for(int phase=0; phase < 6; phase++){
            this.currentTick = phase;

            if(this.isTransitioning)
                LerpStatus(time);
            else
                SetStats(time);

            ApplyWeatherChanges(step, time, phase, days, isSurface, this.isTransitioning);
        }

        this.currentTick = savedTick;
        this.lastTick = savedTick;

        // Also turns the sun and the moon
        this.sunRotationCommit = SUN_ROTATION_COMMITS - 1;
        CommitSky();
        this.skyCommitTimer = SKY_COMMIT_INTERVAL;
    }

    // How far into the current minute the client clock is, from the ticks of TimeOfDay
    private float GetMinuteFraction(int tick){
        return Mathf.Clamp01((float)tick / TimeOfDay.ticksForMinute);
    }

    void Update(){
        int time = timer.ToSeconds();
        currentTick = (int)timer.GetFakeTicks();
        delta += Time.deltaTime/2;

        // The wind runs every frame from the continuous clock, so Leaves and Foliage never see it jump
        this.windHandler.UpdateWind(timer.GetWorldMinutes(), Time.deltaTime, this.weatherCast.IsRaining());

        UpdateCaveFactor();
        UpdatePrecipitationAnchor();
        PlacePrecipitationEmitter();
        EmitSnow();
        UpdateLightVolumetricMultiplier();
        UpdateMoonLook();

        if(!isTransitioning){
            AmbientPreset target = BiomeLoader.GetAmbience(playerPositionHandler.GetCurrentBiomeCode());
            
            if(target != currentPreset){
                isTransitioning = true;
                currentPreset = target;
            }
            else{
                if(time != lastTime){
                    delta = 0f;
                }

                if(currentTick != lastTick){
                    SetStats(time);
                    ApplyWeatherChanges((float)this.updateTimer/FRAMES_TO_CHANGE, time, currentTick, this.timer.days, currentPreset.IsSurface(), isTransitioning);
                }

                lastTick = currentTick;
                lastTime = time;
            }
        }
        else{
            this.updateTimer++;

            if(currentTick != lastTick){
                LerpStatus(time);
                ApplyWeatherChanges((float)this.updateTimer/FRAMES_TO_CHANGE, time, currentTick, this.timer.days, currentPreset.IsSurface(), isTransitioning);
            }
            
            if(this.updateTimer == FRAMES_TO_CHANGE){
                isTransitioning = false;
                this.updateTimer = 0;
                lastPreset = currentPreset;
            }

            lastTick = currentTick;
        }

        UpdateSkyCommit();
        UpdateSkyLights();
        this.skyDiagnostics.Update();
    }

    // Read by SkyDiagnostics
    public int GetCurrentTick(){return this.currentTick;}
    public bool IsTransitioning(){return this.isTransitioning;}

    // Changes the current Particle System depending on the Current Ambient Preset
    private void SetParticleSystem(){
        if(this.currentPreset == null)
            return;

        if(this.currentPreset.IsSnowInstead() && this.currentParticleSystem != this.snowParticleSystem){
            this.snowParticleSystem.gameObject.SetActive(true);
            this.currentParticleSystem = this.snowParticleSystem;
            this.psEmission = this.snowParticleSystem.emission;
            this.rainParticleSystem.gameObject.SetActive(false);
        }
        else if(!this.currentPreset.IsSnowInstead() && this.currentParticleSystem != this.rainParticleSystem){
            this.rainParticleSystem.gameObject.SetActive(true);
            this.currentParticleSystem = this.rainParticleSystem;
            this.psEmission = this.rainParticleSystem.emission;
            this.snowParticleSystem.gameObject.SetActive(false);
        }
    }

    // Sets and changes Fog Attenuation based on Biome and Weather component
    private void ApplyWeatherChanges(float currentStep, int time, int currentTick, uint days, bool isSurface, bool isTransition){
        // Sampling the Weather Noise
        if(currentTick % 6 == 0){
            weatherCast.SetFogNoise((int)((days*TimeOfDay.ticksForMinute*1440) + (time*TimeOfDay.ticksForMinute+currentTick)), days);
            weatherCast.SetWeatherNoise((int)((days*1440) + time), days, GetMinuteFraction(currentTick));
        }

        // Fog Shape and Density & Rain
        else if(currentTick % 6 == 5){
            if(!isSurface){
                this.fog.meanFreePath.value = currentPreset.GetFogAttenuation(time);
                this.fog.maximumHeight.value = currentPreset.GetFogMaxHeight(time);
                this.fog.baseHeight.value = currentPreset.GetFogBaseHeight(time);
                SetPrecipitationRate(0f);
                return;
            }
            
            if(isTransition){
                this.fog.meanFreePath.value = MultiplyFog(Mathf.Lerp(lastPreset.GetFogAttenuation(time), currentPreset.GetFogAttenuation(time), currentStep), this.weatherCast.GetFogMultiplier());
                this.fog.maximumHeight.value = AddFog(Mathf.Lerp(lastPreset.GetFogMaxHeight(time), currentPreset.GetFogMaxHeight(time), currentStep), this.weatherCast.GetMaximumHeight());
                this.fog.baseHeight.value = Mathf.Lerp(lastPreset.GetFogBaseHeight(time), currentPreset.GetFogBaseHeight(time), currentStep);
                SetParticleSystem();
                SetPrecipitationRate(Mathf.Lerp(lastPreset.GetRainSpawnRate(this.weatherCast), currentPreset.GetRainSpawnRate(this.weatherCast), currentStep));
            }
            else{
                this.fog.meanFreePath.value = MultiplyFog(currentPreset.GetFogAttenuation(time), this.weatherCast.GetFogMultiplier());
                this.fog.maximumHeight.value = AddFog(currentPreset.GetFogMaxHeight(time), this.weatherCast.GetMaximumHeight());
                this.fog.baseHeight.value = currentPreset.GetFogBaseHeight(time);
                SetParticleSystem();
                SetPrecipitationRate(currentPreset.GetRainSpawnRate(this.weatherCast));
            }
        }

        // Fog Color. Cloud opacity and tints are written by CommitSky
        else if(currentTick % 6 == 1){
            if(!isSurface){
                this.fog.albedo.value = currentPreset.GetFogAlbedo(time);
                return;
            }

            if(isTransition){
                this.fog.albedo.value = SubColor(Color.Lerp(lastPreset.GetFogAlbedo(time), currentPreset.GetFogAlbedo(time), currentStep), this.weatherCast.GetSubtractiveFogColor());
            }
            else{
                this.fog.albedo.value = SubColor(currentPreset.GetFogAlbedo(time), this.weatherCast.GetSubtractiveFogColor());
            }
        }
    }

    // Calculates the status of ambientation features while there's a change in preset happening
    private void LerpStatus(int time){
        float currentStep = (float)this.updateTimer/FRAMES_TO_CHANGE;

        if(currentTick % 6 == 1){
            SetExposureLimits(Mathf.Lerp(lastPreset.GetExposureBase(), currentPreset.GetExposureBase(), currentStep));
            SetIndirectDiffuse(Mathf.Lerp(lastPreset.GetIndirectDiffuse(time), currentPreset.GetIndirectDiffuse(time), currentStep));
        }
        else if(currentTick % 6 == 2){
            this.whiteBalance.temperature.value = Mathf.Lerp(lastPreset.GetWhiteBalanceTemperature(), currentPreset.GetWhiteBalanceTemperature(), currentStep);
            this.whiteBalance.tint.value = Mathf.Lerp(lastPreset.GetWhiteBalanceTint(), currentPreset.GetWhiteBalanceTint(), currentStep);
            this.lgg.gain.value = LerpFloat4(lastPreset.GetGain(time), currentPreset.GetGain(time), currentStep);
        }
        else if(currentTick % 4 == 3){
            this.hdLight.angularDiameter = currentPreset.GetSunDiameter(time);
            SetLightVolumetrics(Mathf.Lerp(lastPreset.GetLightVolumetricDimmer(), currentPreset.GetLightVolumetricDimmer(), currentStep));
            Shader.SetGlobalFloat("_SkyLightMultiplier", currentPreset.GetFloorLighting(time));
            Shader.SetGlobalFloat("_VoxelLightFloor", Mathf.Lerp(lastPreset.GetVoxelLightFloor(), currentPreset.GetVoxelLightFloor(), currentStep));
            Shader.SetGlobalFloat("_VoxelLightAmbient", Mathf.Lerp(lastPreset.GetVoxelAmbient(), currentPreset.GetVoxelAmbient(), currentStep));
            SetShaftLight(lastPreset, currentPreset, currentStep, time);
        }
    }

    // Sets the ambient status based on a time value passed
    private void SetStats(int time){
        float finalTime = time + this.delta;

        if(currentTick % 6 == 0){
            if(currentPreset.HasFlare()){
                SetFlare(time);
                SetLensFlareIntensity(time, this.weatherCast);
            }
            else{
                DisableFlare();
            }
        }
        else if(currentTick % 6 == 1){
            SetExposureLimits(currentPreset.GetExposureBase());
            SetIndirectDiffuse(currentPreset.GetIndirectDiffuse(finalTime));
        }
        else if(currentTick % 6 == 2){
            this.whiteBalance.temperature.value = currentPreset.GetWhiteBalanceTemperature();
            this.whiteBalance.tint.value = currentPreset.GetWhiteBalanceTint();
            this.lgg.gain.value = currentPreset.GetGain(finalTime);
        }
        else if(currentTick % 4 == 3){
            this.hdLight.angularDiameter = currentPreset.GetSunDiameter(time);
            SetLightVolumetrics(currentPreset.GetLightVolumetricDimmer());
            Shader.SetGlobalFloat("_SkyLightMultiplier", currentPreset.GetFloorLighting(time));
            Shader.SetGlobalFloat("_VoxelLightFloor", currentPreset.GetVoxelLightFloor());
            Shader.SetGlobalFloat("_VoxelLightAmbient", currentPreset.GetVoxelAmbient());
            SetShaftLight(currentPreset, currentPreset, 1f, finalTime);
        }
    }

    /*
    One sky light at a time: HDRP's Physically Based Sky flickers between frames when the sun and the moon are both lit (intensity above 0) and both
    interact with the sky (see "Sky Flicker in Standalone Builds" in Common_Development_Problems.md). The surface presets hand the sky over through a gliding
    sun light and are never both lit (AmbientPreset.GlideProgress, CommitSky); this catches every other case, like Hell and Core, which light both all the time. The light that leaves
    the sky still lights the world and casts its shadows. A light with a visible disc stays in the sky; otherwise the brighter one does (a tie keeps the sun).
    A light at 0 lux is only a disc to HDRP, which is fine, so both stay in the sky whenever they aren't both lit
    */
    private void UpdateSkyLights(){
        bool sunLit = this.skyDirectionalLight.enabled && this.skyDirectionalLight.intensity > 0f;
        bool moonLit = this.moonDirectionalLight.enabled && this.moonDirectionalLight.intensity > 0f;
        bool sunInSky = true;
        bool moonInSky = true;

        if(sunLit && moonLit){
            bool sunDisc = this.hdLight.diameterOverride > 0f;

            if(sunDisc != this.moonDiscVisible){
                sunInSky = sunDisc;
                moonInSky = this.moonDiscVisible;
            }
            else if(this.moonDirectionalLight.intensity > this.skyDirectionalLight.intensity)
                sunInSky = false;
            else
                moonInSky = false;
        }

        if(this.hdLight.interactsWithSky != sunInSky)
            this.hdLight.interactsWithSky = sunInSky;
        if(this.hdLightMoon.interactsWithSky != moonInSky)
            this.hdLightMoon.interactsWithSky = moonInSky;
    }

    private void UpdateSkyCommit(){
        this.skyCommitTimer -= Time.deltaTime;

        if(this.skyCommitTimer > 0f)
            return;

        this.skyCommitTimer = SKY_COMMIT_INTERVAL;
        CommitSky();
    }

    /*
    Sky Commit: writes every value that is part of HDRP's sky hash (sky tints, star map, fog ambient light and anisotropy, cloud opacity and tints,
    the sun's intensity and rotation) in the same frame, a few times per second. The sky is rebuilt every frame (Update Period 0), and every change
    of that hash also makes HDRP swap its sky context, so spreading these writes over different ticks made it swap dozens of times per second.
    They all follow smooth curves, so steps of SKY_COMMIT_INTERVAL can't be seen. The wind still moves the clouds every frame (see GlobalWindHandler)
    */
    private void CommitSky(){
        int time = this.timer.ToSeconds();
        float step = this.isTransitioning ? (float)this.updateTimer/FRAMES_TO_CHANGE : 1f;
        // Transitions sample both presets at the synced minute, like LerpStatus. Otherwise the minute advances smoothly through delta, like SetStats
        float t = this.isTransitioning ? time : time + this.delta;
        AmbientPreset from = this.isTransitioning ? this.lastPreset : this.currentPreset;
        AmbientPreset to = this.currentPreset;
        bool isSurface = to.IsSurface();

        // Sky
        this.pbsky.horizonTint.value = Color.Lerp(from.GetHorizonTint(t), to.GetHorizonTint(t), step);
        this.pbsky.zenithTint.value = Color.Lerp(from.GetZenithTint(t), to.GetZenithTint(t), step);
        this.pbsky.groundTint.value = Color.Lerp(from.GetGroundTint(), to.GetGroundTint(), step);
        this.pbsky.spaceEmissionMultiplier.value = to.GetStarMapMultiplier(t);
        this.pbsky.spaceRotation.value = to.GetStarMapRotation(t);

        // Fog. Ambiences without sky don't blend their anisotropy
        this.fog.globalLightProbeDimmer.value = Mathf.Lerp(from.GetFogAmbientLight(t), to.GetFogAmbientLight(t), step) * GetCaveFogMultiplier();
        this.fog.anisotropy.value = Mathf.Lerp(isSurface ? from.GetFogAnisotropy(t) : to.GetFogAnisotropy(t), to.GetFogAnisotropy(t), step) * this.weatherCast.GetFogAnisotropyMultiplier();

        // Clouds. Weather only darkens the second layer of ambiences with sky
        Color cloudTint = Color.Lerp(from.GetCloudTint(t), to.GetCloudTint(t), step);
        this.clouds.layerA.opacityA.value = this.weatherCast.GetCloudLocalOpacity();
        this.clouds.layerB.opacityA.value = this.weatherCast.GetCloudLocalOpacity();
        this.clouds.opacity.value = to.HasClouds() ? this.weatherCast.GetCloudGlobalOpacity() : 0f;
        this.clouds.layerA.tint.value = cloudTint;
        this.clouds.layerB.tint.value = isSurface ? MultiplyColor(cloudTint, this.weatherCast.GetCloudBMultiplier()) : to.GetCloudTint(t);

        /*
        Sun and moon lights, with their colours, discs, shadows and rotations, in the same frame and from the same minute. On the surface the sun light glides
        into the moon during the twilight and hands over to it in one frame (see AmbientPreset.GlideProgress), so one of them is always lit and never both.
        Writing them in different ticks would leave a moment with both lit (flicker) or neither (a dark flash), and a lit light without its shadows would light the caves
        */
        bool sunLightLit = AmbientPreset.IsSunLightLit(t);

        this.skyDirectionalLight.intensity = Mathf.Lerp(from.GetSunIntensity(t), to.GetSunIntensity(t), step);
        this.skyDirectionalLight.color = Color.Lerp(from.GetSunColor(t), to.GetSunColor(t), step) * Color.Lerp(this.sunColorTint, this.moonColorTint, to.GetGlideBlend(t));
        this.hdLight.lightDimmer = Mathf.Lerp(from.GetSunDirectDimmer(t), to.GetSunDirectDimmer(t), step);
        SetSunDisc(to.GetSunDiameter(t), to.IsSunDiscVisible(t));
        this.moonDirectionalLight.color = Color.Lerp(from.GetMoonColor(t), to.GetMoonColor(t), step) * this.moonColorTint;
        SetMoon(Mathf.Lerp(from.GetMoonIntensity(t), to.GetMoonIntensity(t), step), to.GetMoonDiameter(t), Mathf.Lerp(from.GetMoonDiscIntensity(t), to.GetMoonDiscIntensity(t), step));
        this.hdLightMoon.lightDimmer = 1f;
        this.sunGlideBlend = to.GetGlideBlend(t);
        ApplyLightVolumetrics();
        EnableShadow(t);

        this.sunRotationCommit++;

        if(this.sunRotationCommit >= SUN_ROTATION_COMMITS || sunLightLit != this.sunLightWasLit){
            Vector3 cameraPosition = this.playerPositionHandler.cameraTransform.position;
            this.sunRotationCommit = 0;
            this.skyDirectionalLight.transform.rotation = to.GetSunOrientation(t, cameraPosition);
            this.moonDirectionalLight.transform.rotation = to.GetMoonOrientation(t, cameraPosition);
        }

        this.sunLightWasLit = sunLightLit;
    }

    // Bakes a light's colour temperature into a tint and turns the temperature off, so its colour can be written directly. Returns the tint
    private static Color BakeColorTemperature(Light light){
        if(!light.useColorTemperature)
            return Color.white;

        Color tint = Mathf.CorrelatedColorTemperatureToRGB(light.colorTemperature);
        light.useColorTemperature = false;
        return tint;
    }

    // Limits auto-exposure to a small window around the preset's base EV, so dark scenes are not normalized to mid-gray
    // Inside caves the camera can't brighten at all, so they stay dark until lit
    private void SetExposureLimits(float baseEV){
        this.exposure.limitMin.value = baseEV - AmbientPreset.EXPOSURE_ADAPT_BRIGHTEN * (1f - this.caveFactor);
        this.exposure.limitMax.value = baseEV + AmbientPreset.EXPOSURE_ADAPT_DARKEN;
    }

    private void SetIndirectDiffuse(float multiplier){
        if(this.indirectLighting == null)
            return;

        this.indirectLighting.indirectDiffuseLightingMultiplier.value = multiplier;
    }

    // The sun's disc and its flare in the sky. Hidden while the sun light glides, so they never travel across the sky (see AmbientPreset.IsSunDiscVisible)
    private void SetSunDisc(float diameter, bool visible){
        bool show = visible && diameter > 0f;
        this.hdLight.diameterOverride = show ? this.defaultSunDiscDiameter : 0f;
        this.hdLight.flareMultiplier = show ? this.defaultSunFlare : 0f;
    }

    /*
    Moon light and disc. The Physically Based Sky draws the disc from diameterOverride, not angularDiameter, so a diameter of 0 has to hide it here
    (like SetSunDisc). Otherwise a fully lit moon and its flare stay in the daytime sky and in every sky rebuild. Presets with a look of their own
    (like Core's New Moon) size their disc through the look. A moon with no light and no disc is turned off, so HDRP drops it from the light loop
    and the sky instead of drawing it for nothing
    */
    // Moon light and disc. discIntensity is the intensity the disc is drawn with while the moon gives no light (see ApplyMoonShading). Must be called after the moon's colour is set
    private void SetMoon(float intensity, float diameter, float discIntensity){
        this.moonDirectionalLight.intensity = intensity;
        this.hdLightMoon.angularDiameter = diameter;

        bool discVisible = IsMoonDiscVisible(diameter);

        if(discVisible != this.moonDiscVisible){
            this.moonDiscVisible = discVisible;
            ApplyMoonDisc();
        }

        this.moonBodyWanted = intensity == 0f && discVisible;
        this.moonDiscIntensity = discIntensity;
        ApplyMoonShading();

        bool active = intensity > 0f || discVisible;

        if(this.debugMoonMode == 1)
            active = true;
        else if(this.debugMoonMode == 2)
            active = false;

        if(this.moonDirectionalLight.enabled != active)
            this.moonDirectionalLight.enabled = active;
    }

    private bool IsMoonDiscVisible(float diameter){
        return diameter > 0f || this.currentPreset.GetMoonLook() != null;
    }

    // Shows the disc with the current look, or hides it
    private void ApplyMoonDisc(){
        if(this.moonDiscVisible){
            this.hdLightMoon.diameterMultiplerMode = this.currentMoonLook.diameterMultiplierMode;
            this.hdLightMoon.diameterOverride = this.currentMoonLook.diameterOverride;
        }
        else{
            this.hdLightMoon.diameterMultiplerMode = false;
            this.hdLightMoon.diameterOverride = 0f;
        }
    }

    /*
    How the moon's disc is shaded. HDRP draws a celestial light whose intensity is 0 as a body (disc only), and an Emission disc glows by its light's intensity,
    so the moon would be invisible while it gives no light: through the twilight glide and before moonrise. While it's a body, the disc is switched to
    Manual shading at phase 0 instead, whose earthshine term lights the disc evenly whatever the light's intensity is (PhysicallyBasedSkyRendering.hlsl,
    RenderSunDisk), set so the disc and its flare look exactly like the Emission moon at discIntensity. When the moon shines again, its look comes back.
    Looks that aren't Emission (like Core's dark Manual moon) don't depend on the intensity and are left as they are
    */
    private void ApplyMoonShading(){
        CelestialBodyLook look = this.currentMoonLook;
        bool body = this.moonBodyWanted && look.shadingSource == HDAdditionalLightData.CelestialBodyShadingSource.Emission;

        if(!body){
            if(this.moonBodyShading){
                this.hdLightMoon.celestialBodyShadingSource = look.shadingSource;
                this.hdLightMoon.moonPhase = look.moonPhase;
                this.hdLightMoon.earthshine = look.earthshine;
                this.hdLightMoon.surfaceTint = look.surfaceTint;
                this.hdLightMoon.flareTint = look.flareTint;
                this.hdLightMoon.flareMultiplier = look.flareMultiplier;
                this.moonBodyShading = false;
            }
            return;
        }

        // Emission draws the disc as lightColor * intensity * surfaceTint / solidAngle, and its flare as lightColor * intensity * flareMultiplier * flareTint / solidAngle
        float diameter = this.hdLightMoon.diameterMultiplerMode ? this.hdLightMoon.diameterMultiplier * this.hdLightMoon.angularDiameter : this.hdLightMoon.diameterOverride;
        float solidAngle = 2f * Mathf.PI * (1f - Mathf.Cos(diameter * 0.5f * Mathf.Deg2Rad));

        if(solidAngle <= 0f || this.moonShadingSunIntensity <= 0f)
            return;

        // Manual at phase 0 draws the disc as sunColor * sunIntensity * surfaceTint * earthshine * 0.01, and its flare as sunColor * sunIntensity * flareMultiplier * flareTint
        float scale = this.moonDiscIntensity / (solidAngle * this.moonShadingSunIntensity);
        Color lightColor = this.moonDirectionalLight.color.linear;

        this.hdLightMoon.celestialBodyShadingSource = HDAdditionalLightData.CelestialBodyShadingSource.Manual;
        this.hdLightMoon.moonPhase = 0f;
        this.hdLightMoon.earthshine = 100f * scale;
        this.hdLightMoon.surfaceTint = DivideColor(look.surfaceTint.linear * lightColor, this.moonShadingSunColor).gamma;
        this.hdLightMoon.flareTint = DivideColor(look.flareTint.linear * lightColor, this.moonShadingSunColor).gamma;
        this.hdLightMoon.flareMultiplier = look.flareMultiplier * scale;
        this.moonBodyShading = true;
    }

    // Reads the moon light's Manual shading light, which HDRP keeps internal. If it can't be read, HDRP's default for the scene's moon (white, 1) is kept
    private void ReadMoonShadingLight(){
        BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        FieldInfo colorField = typeof(HDAdditionalLightData).GetField("sunColor", flags);
        FieldInfo intensityField = typeof(HDAdditionalLightData).GetField("sunIntensity", flags);

        if(colorField != null && colorField.FieldType == typeof(Color))
            this.moonShadingSunColor = (Color)colorField.GetValue(this.hdLightMoon);
        if(intensityField != null && intensityField.FieldType == typeof(float))
            this.moonShadingSunIntensity = (float)intensityField.GetValue(this.hdLightMoon);
    }

    private static Color DivideColor(Color a, Color b){
        return new Color(b.r > 0f ? a.r / b.r : 0f, b.g > 0f ? a.g / b.g : 0f, b.b > 0f ? a.b / b.b : 0f, a.a);
    }

    /*
    Shaft Light of the voxel shaders (see VoxelLightShade). The illuminance (lux) becomes the brightness of a white diffuse surface
    facing the light (lux / PI = nits). The direction comes from the preset that has the light, so it doesn't jump in transitions
    */
    private void SetShaftLight(AmbientPreset from, AmbientPreset to, float step, float time){
        Color target = to.GetShaftLight(time);
        Color light = Color.Lerp(from.GetShaftLight(time), target, step);
        Vector3 direction = target.maxColorComponent > 0f ? to.GetShaftLightDirection(time) : from.GetShaftLightDirection(time);

        Shader.SetGlobalVector(SHAFT_LIGHT_ID, (Vector4)(light / Mathf.PI));
        Shader.SetGlobalVector(SHAFT_LIGHT_DIRECTION_ID, direction);
        Shader.SetGlobalVector(SHAFT_AMBIENT_ID, (Vector4)Color.Lerp(from.GetShaftAmbient(time), to.GetShaftAmbient(time), step));
    }

    // Sun and Moon don't light the fog of caves
    private void SetLightVolumetrics(float dimmer){
        this.lightVolumetricDimmer = dimmer;
        ApplyLightVolumetrics();
    }

    private void ApplyLightVolumetrics(){
        float dimmer = this.lightVolumetricDimmer * (1f - this.caveFactor);
        // The gliding sun light lights the fog like its direct light, and takes the moon's volumetrics on the way, so the hand-off matches
        this.hdLight.volumetricDimmer = Mathf.Lerp(this.sunVolumetricDimmer, this.moonVolumetricDimmer, this.sunGlideBlend) * dimmer * this.hdLight.lightDimmer;
        this.hdLightMoon.volumetricDimmer = this.moonVolumetricDimmer * dimmer;
    }

    private float GetCaveFogMultiplier(){
        return Mathf.Lerp(1f, CAVE_FOG_AMBIENT_KEPT, this.caveFactor);
    }

    /*
    Measures how enclosed the camera is through the Natural Voxel Light around it. Caves of every layer and biome
    have low natural light, so their fog loses the sky's light and auto-exposure can't brighten them.
    Keeps the last value while the light of the chunk isn't calculated
    */
    private void UpdateCaveFactor(){
        if(this.cl == null)
            return;

        this.caveSampleTimer -= Time.deltaTime;

        // Fullbright lights every voxel as level 15, so the camera is never in a cave (exposure, fog and Dark Adaptation)
        if(Configurations.FULLBRIGHT){
            this.caveTarget = 0f;
        }
        else if(this.caveSampleTimer <= 0f){
            this.caveSampleTimer = CAVE_SAMPLE_INTERVAL;

            int level = Mathf.Max(
                this.cl.GetLight(WorldOrigin.ToCastCoord(this.playerPositionHandler.cameraTransform.position)),
                this.cl.GetLight(WorldOrigin.ToCastCoord(this.playerPositionHandler.GetPlayerMiddlePoint().position))
            );

            if(level >= 0)
                this.caveTarget = 1f - Mathf.Clamp01((float)(level - CAVE_LIGHT_DARK) / (CAVE_LIGHT_OPEN - CAVE_LIGHT_DARK));
        }

        // Ambiences like Hell are enclosed but lit, so they limit how much the Cave Factor can darken them
        float darkness = this.currentPreset != null ? this.currentPreset.GetCaveDarkness() : 1f;
        this.caveFactor = Mathf.MoveTowards(this.caveFactor, this.caveTarget * darkness, Time.deltaTime * CAVE_FADE_SPEED);

        Vector3 camera = this.playerPositionHandler.cameraTransform.position;
        Shader.SetGlobalFloat(DARK_ADAPTATION_ID, DARK_ADAPTATION_INTENSITY * this.caveFactor);
        Shader.SetGlobalVector(DARK_ADAPTATION_CENTER_ID, new Vector4(camera.x, camera.y, camera.z, DARK_ADAPTATION_RADIUS));
    }

    private float GetAngle(Vector2 a){
        if(a.x > 0)
            return 360 - Vector2.Angle(Vector2.down, a);
        return Vector2.Angle(Vector2.down, a);
    }

    /*
    Creates the Custom simulation space of the Rain particle system. Snow falls slowly, so it's simulated in World space instead:
    its flakes stay where they are while the player walks through them
    */
    private void CreatePrecipitationAnchor(){
        this.precipitationAnchor = new GameObject("PrecipitationAnchor").transform;
        UpdatePrecipitationAnchor();

        ParticleSystem.MainModule rainMain = this.rainParticleSystem.main;
        rainMain.simulationSpace = ParticleSystemSimulationSpace.Custom;
        rainMain.customSimulationSpace = this.precipitationAnchor;

        // Snow is emitted from code (see EmitSnow), which doesn't stop when the system is culled. Automatic culling pauses a looping system
        // while no camera sees its bounds (often, with the flakes high above the player), so the flakes would pile up frozen in the air
        ParticleSystem.MainModule snowMain = this.snowParticleSystem.main;
        snowMain.simulationSpace = ParticleSystemSimulationSpace.World;
        snowMain.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;

        // The fall (y) and the wind (x, z) of the flakes are world directions. The snow emitter is also never rotated (see PlacePrecipitationEmitter):
        // with the rain's -90 tilt, a local-space velocity turned the fall sideways and the wind's z into a vertical drift
        ParticleSystem.VelocityOverLifetimeModule snowVelocity = this.snowParticleSystem.velocityOverLifetime;
        snowVelocity.space = ParticleSystemSimulationSpace.World;

        // Snow is drawn with the lit ParticleLit Shader Graph (Snowflake material), like the leaf emitters: it needs their vertex streams,
        // with the voxel light of each flake in Custom1 (see ApplySnowLight). SnowPS's Custom Data module stays disabled, so it never overwrites it
        ParticleSystemRenderer snowRenderer = this.snowParticleSystem.GetComponent<ParticleSystemRenderer>();
        snowRenderer.SetActiveVertexStreams(ParticleEmitter.VERTEX_STREAMS);
        snowRenderer.shadowCastingMode = ShadowCastingMode.Off;
        snowRenderer.receiveShadows = true;
    }

    // Rain is emitted by its Emission module. Snow is emitted by EmitSnow, so its Emission module is kept at 0
    private void SetPrecipitationRate(float rate){
        if(this.currentParticleSystem == this.snowParticleSystem){
            this.snowRate = rate;
            this.psEmission.rateOverTime = 0;
        }
        else{
            this.snowRate = 0f;
            this.psEmission.rateOverTime = rate;
        }
    }

    /*
    Runs every frame, so precipitation follows the player at any speed and frame rate.
    Rain is tilted by the wind and emitted upwind by about as far as it drifts while it falls, so it lands around the player. The tilt stops growing
    at RAIN_MAX_TILT, while rain and gusts take the wind over 3 times its maximum power: the distance must come from the tilt, never from the wind itself.
    Snow is emitted from code (see EmitSnow) and the wind carries its flakes through their velocity, like the leaf emitters (see ApplySnowMovement)
    */
    private void PlacePrecipitationEmitter(){
        Transform emitter = this.currentParticleSystem.gameObject.transform;
        Vector3 playerPos = this.playerPositionHandler.GetPlayerWorldPosition();

        if(this.currentParticleSystem == this.snowParticleSystem){
            this.snowWind = ApplySnowMovement();
            emitter.position = new Vector3(playerPos.x, playerPos.y + SNOW_SPAWN_HEIGHT, playerPos.z);
            emitter.rotation = Quaternion.identity;
            return;
        }

        Vector2 wind = GetNormalizedWind();
        Vector2 direction = wind.normalized;
        float tilt = RAIN_MAX_TILT * wind.magnitude;
        // The start speed is negative: drops leave through the back of the emitter
        float driftSpeed = Mathf.Abs(this.rainParticleSystem.main.startSpeedMultiplier) * Mathf.Sin(tilt * Mathf.Deg2Rad);
        float upwind = driftSpeed * RAIN_FALL_SECONDS;

        emitter.position = new Vector3(playerPos.x - direction.x * upwind, playerPos.y + PRECIPITATION_HEIGHT, playerPos.z - direction.y * upwind);
        emitter.rotation = Quaternion.Euler(tilt - 90f, GetAngle(direction), 0f);
    }

    /*
    Snow moves like the leaf emitters (see ParticleEmitter.ApplyModules): the wind carries the flakes through Velocity over Lifetime and makes
    their Noise flutter stronger. The fall itself is the y curve of SnowPS: a constant slow fall from where they spawn. Flakes that start inside
    terrain that wasn't loaded die on its inner faces once it is (Interior Collisions). Velocity uses Random Between Two Curves on every axis, since Unity needs the same mode on all of them:
    x and z are constant curves of 1 in SnowPS, and only their multipliers are written here, so their mode is never changed from code.
    Returns the wind velocity of the flakes
    */
    private Vector2 ApplySnowMovement(){
        Vector2 wind = GetNormalizedWind();
        Vector2 windVelocity = wind * SNOW_WIND_INFLUENCE;
        float strength = SNOW_NOISE * Mathf.Lerp(1f, SNOW_NOISE_AT_MAX_WIND, wind.magnitude);
        ParticleSystem.VelocityOverLifetimeModule velocity = this.snowParticleSystem.velocityOverLifetime;
        ParticleSystem.NoiseModule noise = this.snowParticleSystem.noise;

        velocity.xMultiplier = windVelocity.x;
        velocity.zMultiplier = windVelocity.y;
        noise.strengthX = strength;
        noise.strengthY = strength * SNOW_VERTICAL_NOISE;
        noise.strengthZ = strength;

        return windVelocity;
    }

    /*
    Emits the snowflakes of this frame at random points of the air around the player, from SNOW_SPAWN_DEPTH below to SNOW_SPAWN_HEIGHT above, like the
    leaf emitters: flakes fade in where they spawn (SnowPS's Color over Lifetime), so the air around the player is always full of snow, whatever the
    terrain upwind. Spawning only high above the player made flakes travel far with the wind and die on any higher ground between them and the player.
    The volume is moved upwind by half the drift of a flake during its lifetime, so the wind doesn't empty one side of the player.
    A point is only used if its voxel is in direct sunlight (natural light 15): inside the ground, a building, a cave or under an overhang the light is
    lower, so snow never starts under a roof, whatever its height. Points in chunks that aren't loaded or lit (light -1) are used too: they are at the
    edge of the loaded area, where nothing around the player can be enclosed
    */
    private void EmitSnow(){
        if(this.currentParticleSystem != this.snowParticleSystem || this.cl == null || this.snowRate <= 0f){
            this.snowBudget = 0f;
            return;
        }

        this.snowBudget += this.snowRate * Time.deltaTime;
        int count = Mathf.Min((int)this.snowBudget, SNOW_MAX_EMIT_PER_FRAME);
        this.snowBudget -= (int)this.snowBudget;

        // Flakes emitted past maxParticles are refused by Unity, and ApplySnowLight needs to know which flakes are new
        ParticleSystem.MainModule main = this.snowParticleSystem.main;
        count = Mathf.Min(count, main.maxParticles - this.snowParticleSystem.particleCount);

        if(count <= 0)
            return;

        Vector3 player = this.playerPositionHandler.GetPlayerWorldPosition();
        float upwind = 0.5f * main.startLifetimeMultiplier;
        float centerX = player.x - this.snowWind.x * upwind;
        float centerZ = player.z - this.snowWind.y * upwind;
        float top = Mathf.Min(player.y + SNOW_SPAWN_HEIGHT, SNOW_WORLD_TOP);
        float bottom = Mathf.Min(player.y - SNOW_SPAWN_DEPTH, top);
        float half = SNOW_SPAWN_AREA / 2f;
        Vector3 pos;
        CastCoord coord;
        int light;
        int emitted = 0;

        for(int i = 0; i < count; i++){
            pos = new Vector3(centerX + UnityEngine.Random.Range(-half, half), UnityEngine.Random.Range(bottom, top), centerZ + UnityEngine.Random.Range(-half, half));
            coord = WorldOrigin.ToCastCoord(pos);
            light = this.cl.GetLight(coord);

            if(light >= 0 && light < SNOW_SKY_LIGHT)
                continue;

            // Same voxel light as the leaf emitters (ParticleEmissionHandler.GetVoxelLight): the open sky, plus the light of torches and other blocks
            if(light < 0)
                this.snowLights[emitted] = new Vector4(1f, 0f, 0f, 0f);
            else
                this.snowLights[emitted] = new Vector4(1f, Mathf.Max(0, this.cl.GetLight(coord, false) - 1) / 15f, 0f, 0f);

            this.snowEmitParams.position = pos;
            this.snowParticleSystem.Emit(this.snowEmitParams, 1);
            emitted++;
        }

        ApplySnowLight(emitted);
    }

    /*
    Writes the voxel light of the flakes emitted this frame into their Custom1 data, which the ParticleLit Shader Graph reads from TEXCOORD0.zw.
    Particles emitted from script are added at the end of their system, and nothing is simulated before this runs, so they're the last ones
    */
    private void ApplySnowLight(int emitted){
        if(emitted == 0)
            return;

        int total = this.snowParticleSystem.GetCustomParticleData(this.snowCustomData, ParticleSystemCustomData.Custom1);
        int start = total - emitted;

        for(int i = 0; i < emitted; i++){
            if(start + i >= 0)
                this.snowCustomData[start + i] = this.snowLights[i];
        }

        this.snowParticleSystem.SetCustomParticleData(this.snowCustomData, ParticleSystemCustomData.Custom1);
    }

    private void UpdatePrecipitationAnchor(){
        Vector3 pos = this.playerPositionHandler.GetPlayerWorldPosition();
        this.precipitationAnchor.SetPositionAndRotation(new Vector3(pos.x, 0f, pos.z), Quaternion.identity);
    }

    public float GetLightVolumetricMultiplier(){return this.lightVolumetricMultiplier;}

    // Global wind divided by its maximum power: its direction, with a length from 0 to 1
    public Vector2 GetNormalizedWind(){
        if(this.windHandler == null)
            return Vector2.zero;

        return Vector2.ClampMagnitude(this.windHandler.GetGlobalWind() / this.windHandler.GetMaxWindPower(), 1f);
    }

    // Gust blowing now, from 0 (none) to 1 (peak of the strongest). Already part of the wind above
    public float GetGustLevel(){
        if(this.windHandler == null)
            return 0f;

        return this.windHandler.GetGustLevel();
    }

    // How wet rain (or snow) left the world, from 0 to 1. Only voxels under the open sky of biomes with natural dampness get wet
    public float GetWetness(){
        if(this.windHandler == null)
            return 0f;

        return this.windHandler.GetWetness();
    }

    // Strength from 0 to 1 of the rain (or snow) falling here. Always 0 in ambiences without sky or without precipitation, like the desert
    public float GetSurfaceRainStrength(){
        if(this.currentPreset == null || !this.currentPreset.IsSurface() || !this.currentPreset.HasPrecipitation())
            return 0f;

        return this.weatherCast.GetRainStrength();
    }

    // Whether the current ambience is under the open sky
    public bool IsSurfaceAmbience(){
        return this.currentPreset != null && this.currentPreset.IsSurface();
    }

    // Whether the precipitation of the current ambience is snow instead of rain
    public bool IsSnowInstead(){
        return this.currentPreset != null && this.currentPreset.IsSnowInstead();
    }

    // Weather fog only exists on surface presets (see AddFog), so caves keep the full volumetrics while it rains outside
    private void UpdateLightVolumetricMultiplier(){
        float target = 1f;

        if(this.currentPreset != null && this.currentPreset.IsSurface())
            target = Mathf.Lerp(1f, RAIN_LIGHT_VOLUMETRIC_DIMMER, this.weatherCast.GetRainStrength());

        this.lightVolumetricMultiplier = Mathf.MoveTowards(this.lightVolumetricMultiplier, target, Time.deltaTime * LIGHT_VOLUMETRIC_FADE_SPEED);
    }

    private void TransformDelta(){
        if(this.delta > 1f)
            this.delta = 1f;
    }

    // An operation that adds Biome fog to Random and Weather fog only if in surface chunks
    private float AddFog(float biomeFog, float additionalFog){
        if(this.currentPreset.IsSurface()){
            return biomeFog+additionalFog;
        }
        return biomeFog;
    }

    // Scales the biome's fog mean free path by the weather. Only surface ambiences have weather
    private float MultiplyFog(float biomeFog, float multiplier){
        if(this.currentPreset.IsSurface()){
            return biomeFog*multiplier;
        }
        return biomeFog;
    }

    // Subtracts two color
    private Color SubColor(Color main, Color sub){
        return main - sub;
    }

    // Multiply color with scalar
    private Color MultiplyColor(Color main, float scalar){
        return main*scalar;
    }

    private float4 LerpFloat4(float4 a, float4 b, float t){
        Color x = new Color(a.x, a.y, a.z, a.w);
        Color y = new Color(b.x, b.y, b.z, b.w);
        Color output = Color.Lerp(x, y, t);

        return new float4(output.r, output.g, output.b, output.a);
    }

    // Sets the current Lens Flare
    private void SetFlare(int x){
        this.dayFlare.enabled = AmbientPreset.IsSunUp(x);
        this.nightFlare.enabled = x >= 1020 || !AmbientPreset.IsSunUp(x) && x < 720;
    }

    // Shadows go to the sun light while it is the lit light (see AmbientPreset.IsSunLightLit), and to the moon otherwise. Written only when they change
    private void EnableShadow(float t){
        bool allowed = this.currentPreset.HasCelestialShadows();
        bool sun = allowed && AmbientPreset.IsSunLightLit(t);
        bool moon = allowed && !AmbientPreset.IsSunLightLit(t);

        if((this.skyDirectionalLight.shadows != LightShadows.None) != sun)
            this.hdLight.EnableShadows(sun);
        if((this.moonDirectionalLight.shadows != LightShadows.None) != moon)
            this.hdLightMoon.EnableShadows(moon);
    }

    // Switches how the moon is drawn whenever the active preset changes
    private void UpdateMoonLook(){
        if(this.currentPreset == this.moonLookPreset)
            return;

        this.moonLookPreset = this.currentPreset;
        CelestialBodyLook look = this.currentPreset.GetMoonLook();

        if(look == null)
            look = this.defaultMoonLook;

        look.ApplyTo(this.hdLightMoon);

        // The look overwrites the disc size and its shading, so the disc is shown or hidden and shaded again for the new preset
        this.currentMoonLook = look;
        this.moonDiscVisible = IsMoonDiscVisible(this.hdLightMoon.angularDiameter);
        ApplyMoonDisc();
        this.moonBodyShading = false;
        ApplyMoonShading();
    }

    // Sets the current Lens Flare
    private void DisableFlare(){
        this.dayFlare.enabled = false;
        this.nightFlare.enabled = false;
    }

    // Sets Lens Flare intensity
    private void SetLensFlareIntensity(int x, WeatherCast wc){
        if(x >= 360 && x < 420){
            nightFlare.intensity = Mathf.Lerp(1f, 0.4f, (x-360)/60f) * wc.GetFlareMultiplier();
        }
        else if(x >= 1020 && x < 1080){
            nightFlare.intensity = Mathf.Lerp(0.4f, 1f, (x-1020)/60f) * wc.GetFlareMultiplier();
        }
        else{
            nightFlare.intensity = 1f * wc.GetFlareMultiplier();
        }

        if(x >= 240 && x <= 300){
            dayFlare.intensity = Mathf.Lerp(0.4f, 1f, (x-240)/60f) * wc.GetFlareMultiplier();
        }
        else if(x >= 1140 && x < 1200){
            dayFlare.intensity = Mathf.Lerp(1f, 0.4f, (x-1140)/60f) * wc.GetFlareMultiplier();
        }
        else{
            dayFlare.intensity = 1f * wc.GetFlareMultiplier();
        }
    }
}
