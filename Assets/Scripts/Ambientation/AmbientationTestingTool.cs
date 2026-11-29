using UnityEngine;
using Unity.Mathematics;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;

public class AmbientationTestingTool: MonoBehaviour{
	// What ambience is being tested? A name from AMBIENT_LIST
	public string ambienceName = "BASE_Desert";
	private AmbientPreset preset;

	// Unity Reference
	public TimeOfDay timer;
	public VolumeProfile volume;
	public Light skyDirectionalLight;
	public HDAdditionalLightData hdLight;

	public int stopTimeAt = -1;
	private int lastTimeAt = -1;
	private int lastTime = 0;

    // Skybox Parameters
    private PhysicallyBasedSky pbsky;
    private CloudLayer clouds;
    private WhiteBalance whiteBalance;
    private Fog fog;
    private LiftGammaGain lgg;
    private Exposure exposure;
    private IndirectLightingController indirectLighting;

	// Physically based sky
	public Color horizonTint_sunrise;
	public Color horizonTint_day;
	public Color horizonTint_sunset;
	public Color horizonTint_night;

	public Color zenithTint_sunrise;
	public Color zenithTint_day;
	public Color zenithTint_sunset;
	public Color zenithTint_night;

	// Fog
	public float fogAttenuation;
	public Color fogAlbedo;
	public float fogBaseHeight;
	public float fogAmbientLight;
	public float fogMaximumHeight;

	// Cloud Layer
	public Color cloudTint_sunrise;
	public Color cloudTint_day;
	public Color cloudTint_sunset;
	public Color cloudTint_night;

	// White Balance
	public float wbTemperature;
	public float wbTint;

	// Lift, Gamma, Gain
	public Color gain_sunrise;
	public Color gain_day;
	public Color gain_sunset;
	public Color gain_night;

	// Directional Light
	public float lightIntensity;
	public float2 sunRotation;
	public Color sunColor;

	// Exposure (EV offset from the surface/underground base. Positive is darker)
	public float expOffset;

	// Rain
	public int rainSpawnRate;

	void Start(){
        this.volume.TryGet<PhysicallyBasedSky>(out this.pbsky);
        this.volume.TryGet<CloudLayer>(out this.clouds);
        this.volume.TryGet<WhiteBalance>(out this.whiteBalance);
        this.volume.TryGet<Fog>(out this.fog);
        this.volume.TryGet<LiftGammaGain>(out this.lgg);
        this.volume.TryGet<Exposure>(out this.exposure);
        this.volume.TryGet<IndirectLightingController>(out this.indirectLighting);

        this.exposure.compensation.value = AmbientPreset.EXPOSURE_METERING_COMPENSATION;
	}

	void Update(){
		int time = this.timer.ToSeconds();

		// Ambiences are loaded by the scene's GameLoader, which may start after this tool
		if(this.preset == null){
			if(!AmbientLoader.Has(this.ambienceName))
				return;

			this.preset = AmbientLoader.Get(this.ambienceName);
			SetValues(this.preset);
		}

		preset.SetValues(this);

		if(stopTimeAt >= 0){
			time = stopTimeAt;
		}

		SimulateNormally(time);
		lastTimeAt = stopTimeAt;
		lastTime = time;
	}

	void OnDestroy(){
		if(this.preset != null)
			Print();
	}

	private void SimulateNormally(int time){
		this.pbsky.horizonTint.value = preset.GetHorizonTint(time);
		this.pbsky.zenithTint.value = preset.GetZenithTint(time);
		this.fog.meanFreePath.value = preset.GetFogAttenuation(time);
		this.fog.albedo.value = preset.GetFogAlbedo(time);
		this.fog.globalLightProbeDimmer.value = preset.GetFogAmbientLight(time);
		this.fog.baseHeight.value = preset.GetFogBaseHeight(time);
		this.clouds.layerA.tint.value = preset.GetCloudTint(time);
		this.whiteBalance.temperature.value = preset.GetWhiteBalanceTemperature();
		this.whiteBalance.tint.value = preset.GetWhiteBalanceTint();
		this.lgg.gain.value = preset.GetGain(time);
		this.skyDirectionalLight.intensity = preset.GetSunIntensity(time);
		this.skyDirectionalLight.color = preset.GetSunColor(time);
		this.skyDirectionalLight.transform.rotation = Quaternion.Euler(preset.GetSunRotation(time).x, 0, preset.GetSunRotation(time).y);
		this.hdLight.angularDiameter = preset.GetSunDiameter(time);

		float exposureBase = preset.GetExposureBase();
		this.exposure.limitMin.value = exposureBase - AmbientPreset.EXPOSURE_ADAPT_BRIGHTEN;
		this.exposure.limitMax.value = exposureBase + AmbientPreset.EXPOSURE_ADAPT_DARKEN;

		if(this.indirectLighting != null)
			this.indirectLighting.indirectDiffuseLightingMultiplier.value = preset.GetIndirectDiffuse(time);
	}

	// Logs the edited values as JSON fields of the ambient profile, so they can be pasted into its file in "Resources/World Generation/Ambience/"
	private void Print(){
		string o = $"Ambience {this.ambienceName}\n";

		o += "\"horizonTint\": " + PrintPhases(this.horizonTint_sunrise, this.horizonTint_day, this.horizonTint_sunset, this.horizonTint_night, false) + "\n";
		o += "\"zenithTint\": " + PrintPhases(this.zenithTint_sunrise, this.zenithTint_day, this.zenithTint_sunset, this.zenithTint_night, false) + "\n";
		o += "\"fog\" (day values): \"attenuation\".day = " + Q(this.fogAttenuation) + ", \"baseHeight\": " + Q(this.fogBaseHeight) + ", \"maximumHeight\": " + Q(this.fogMaximumHeight) + ", \"albedo\": " + PrintColor(this.fogAlbedo, false) + ", \"ambientLight\".day = " + Q(this.fogAmbientLight) + "\n";
		o += "\"clouds\": {\"tint\": " + PrintPhases(this.cloudTint_sunrise, this.cloudTint_day, this.cloudTint_sunset, this.cloudTint_night, false) + "}\n";
		o += "\"whiteBalanceTemperature\": " + Q(this.wbTemperature) + ", \"whiteBalanceTint\": " + Q(this.wbTint) + "\n";
		o += "\"gain\": " + PrintPhases(this.gain_sunrise, this.gain_day, this.gain_sunset, this.gain_night, true) + "\n";
		o += "\"exposure\": {\"offset\": " + Q(this.expOffset) + "}\n";

		Debug.Log(o);
	}

	private string PrintPhases(Color sunrise, Color day, Color sunset, Color night, bool withAlpha){
		return "{\"sunrise\": " + PrintColor(sunrise, withAlpha) + ", \"day\": " + PrintColor(day, withAlpha) + ", \"sunset\": " + PrintColor(sunset, withAlpha) + ", \"night\": " + PrintColor(night, withAlpha) + "}";
	}

	private string PrintColor(Color c, bool withAlpha){
		if(withAlpha)
			return "[" + Q(c.r) + ", " + Q(c.g) + ", " + Q(c.b) + ", " + Q(c.a) + "]";
		return "[" + Q(c.r) + ", " + Q(c.g) + ", " + Q(c.b) + "]";
	}

	private string Q(float a){
		return a.ToString(System.Globalization.CultureInfo.InvariantCulture);
	}

	private void SetValues(AmbientPreset p){
    	horizonTint_day = p._ht_d();
    	horizonTint_sunrise = p._ht_sr();
    	horizonTint_sunset = p._ht_ss();
    	horizonTint_night = p._ht_n();

    	zenithTint_day = p._zt_d();
    	zenithTint_sunrise = p._zt_sr();
    	zenithTint_sunset = p._zt_ss();
    	zenithTint_night = p._zt_n();
    	
    	fogAttenuation = p._fa();
    	fogBaseHeight = p._fbh();
    	fogAlbedo = p._falb();
    	fogAmbientLight = p._fal();
    	fogMaximumHeight = p._fmh();

    	cloudTint_day = p._ct_d();
    	cloudTint_sunrise = p._ct_sr();
    	cloudTint_sunset = p._ct_ss();
    	cloudTint_night = p._ct_n();

    	wbTemperature = p._wbte();
    	wbTint = p._wbti();

    	gain_day = p._g_d();
    	gain_sunrise = p._g_sr();
    	gain_sunset = p._g_ss();
    	gain_night = p._g_n();

    	lightIntensity = p._li();
    	sunRotation = p._sr();
    	sunColor = p._sc();

    	expOffset = p._eo();

    	rainSpawnRate = p._rsp();
	}
}