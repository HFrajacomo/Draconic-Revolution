using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using System.Reflection;

/*
The sun and the moon of an ambience: their lights, discs, shadows, volumetrics and lens flares. AmbientHandler drives the ones of the Game scene along the day,
and MenuStageSkybox places the ones of the stages behind menus, so both skies look the same (see "Day and Night Cycle" in Voxel_Lighting.md)
	The moon is optional: stages have none, so their moon, hdMoon and nightFlare are null and everything about the moon is skipped
	It remembers how the lights are in the scene when it's created, since ambiences only change part of them
*/
public class SkyLights{
	private readonly Light sun;
	private readonly HDAdditionalLightData hdSun;
	private readonly Light moon;
	private readonly HDAdditionalLightData hdMoon;
	private readonly LensFlareComponentSRP dayFlare;
	private readonly LensFlareComponentSRP nightFlare;

	// Sky Test (F11, Debug Mode): 0 = Normal, 1 = moon forced on, 2 = moon forced off
	public int debugMoonMode = 0;

	private readonly float sunVolumetricDimmer;
	private readonly float moonVolumetricDimmer;
	private float volumetricDimmer = 1f;   // Preset's volumetric dimmer, kept so the moon's can follow its direct dimmer (see Commit)

	// Moon look (see CelestialBodyLook). The scene's look is used by presets that don't define one
	private readonly CelestialBodyLook defaultMoonLook;
	// The sun's disc is drawn with diameterOverride, so presets with a sun diameter of 0 hide it through it
	private readonly float defaultSunDiscDiameter;
	private readonly float defaultSunFlare;
	// Colour temperature tints of the scene's lights, baked into their colours so the gliding sun light can take the moon light's exact colour (see Commit)
	private readonly Color sunColorTint;
	private readonly Color moonColorTint;
	// Share of the moon in the gliding sun light (AmbientPreset.GetGlideBlend), for its volumetrics
	private float sunGlideBlend = 0f;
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


	public SkyLights(Light sun, HDAdditionalLightData hdSun, Light moon, HDAdditionalLightData hdMoon, LensFlareComponentSRP dayFlare, LensFlareComponentSRP nightFlare){
		this.sun = sun;
		this.hdSun = hdSun;
		this.moon = moon;
		this.hdMoon = hdMoon;
		this.dayFlare = dayFlare;
		this.nightFlare = nightFlare;

		this.sunVolumetricDimmer = hdSun.volumetricDimmer;
		this.defaultSunDiscDiameter = hdSun.diameterOverride;
		this.defaultSunFlare = hdSun.flareMultiplier;
		this.sunColorTint = BakeColorTemperature(sun);

		if(!HasMoon()){
			this.moonVolumetricDimmer = this.sunVolumetricDimmer;
			this.moonColorTint = Color.white;
			this.moonDiscVisible = false;
			return;
		}

		this.moonVolumetricDimmer = hdMoon.volumetricDimmer;
		this.moonColorTint = BakeColorTemperature(moon);
		this.defaultMoonLook = CelestialBodyLook.FromLight(hdMoon);
		this.currentMoonLook = this.defaultMoonLook;
		ReadMoonShadingLight();
	}

	private bool HasMoon(){return this.moon != null;}

	/*
	Writes both lights, with their colours, discs, shadows and volumetrics, in the same frame and from the same minute. Between two presets, step goes from 0 to 1
	Their rotations are written by Turn, which AmbientHandler calls less often
	*/
	public void Commit(AmbientPreset from, AmbientPreset to, float t, float step, float caveFactor){
		this.sun.intensity = Mathf.Lerp(from.GetSunIntensity(t), to.GetSunIntensity(t), step);
		this.sun.color = Color.Lerp(from.GetSunColor(t), to.GetSunColor(t), step) * Color.Lerp(this.sunColorTint, this.moonColorTint, to.GetGlideBlend(t));
		this.hdSun.lightDimmer = Mathf.Lerp(from.GetSunDirectDimmer(t), to.GetSunDirectDimmer(t), step);
		SetSunDisc(to.GetSunDiameter(t), to.IsSunDiscVisible(t));
		this.sunGlideBlend = to.GetGlideBlend(t);

		if(HasMoon())
			CommitMoon(from, to, t, step);

		ApplyVolumetrics(caveFactor);
		EnableShadow(to, t);
	}

	private void CommitMoon(AmbientPreset from, AmbientPreset to, float t, float step){
		this.moon.color = Color.Lerp(from.GetMoonColor(t), to.GetMoonColor(t), step) * this.moonColorTint;
		SetMoon(to, Mathf.Lerp(from.GetMoonIntensity(t), to.GetMoonIntensity(t), step), to.GetMoonDiameter(t), Mathf.Lerp(from.GetMoonDiscIntensity(t), to.GetMoonDiscIntensity(t), step));
		this.hdMoon.lightDimmer = 1f;
	}

	// The camera's world height decides how high an ANCHORED moon hangs (see AmbientPreset.GetMoonOrientation)
	public void Turn(AmbientPreset preset, float t, Vector3 cameraPosition){
		this.sun.transform.rotation = preset.GetSunOrientation(t, cameraPosition);

		if(HasMoon())
			this.moon.transform.rotation = preset.GetMoonOrientation(t, cameraPosition);
	}

	// Sun and Moon don't light the fog of caves
	public void SetVolumetrics(float dimmer, float caveFactor){
		this.volumetricDimmer = dimmer;
		ApplyVolumetrics(caveFactor);
	}

	private void ApplyVolumetrics(float caveFactor){
		float dimmer = this.volumetricDimmer * (1f - caveFactor);
		// The gliding sun light lights the fog like its direct light, and takes the moon's volumetrics on the way, so the hand-off matches
		this.hdSun.volumetricDimmer = Mathf.Lerp(this.sunVolumetricDimmer, this.moonVolumetricDimmer, this.sunGlideBlend) * dimmer * this.hdSun.lightDimmer;

		if(HasMoon())
			this.hdMoon.volumetricDimmer = this.moonVolumetricDimmer * dimmer;
	}

	/*
	One sky light at a time: HDRP's Physically Based Sky flickers between frames when the sun and the moon are both lit (intensity above 0) and both
	interact with the sky (see "Sky Flicker in Standalone Builds" in Common_Development_Problems.md). The surface presets hand the sky over through a gliding
	sun light and are never both lit (AmbientPreset.GlideProgress, Commit); this catches every other case, like Hell and Core, which light both all the time. The light that leaves
	the sky still lights the world and casts its shadows. A light with a visible disc stays in the sky; otherwise the brighter one does (a tie keeps the sun).
	A light at 0 lux is only a disc to HDRP, which is fine, so both stay in the sky whenever they aren't both lit
	*/
	public void UpdateSkyInteraction(){
		bool sunLit = this.sun.enabled && this.sun.intensity > 0f;
		bool moonLit = HasMoon() && this.moon.enabled && this.moon.intensity > 0f;
		bool sunInSky = true;
		bool moonInSky = true;

		if(sunLit && moonLit){
			bool sunDisc = this.hdSun.diameterOverride > 0f;

			if(sunDisc != this.moonDiscVisible){
				sunInSky = sunDisc;
				moonInSky = this.moonDiscVisible;
			}
			else if(this.moon.intensity > this.sun.intensity)
				sunInSky = false;
			else
				moonInSky = false;
		}

		if(this.hdSun.interactsWithSky != sunInSky)
			this.hdSun.interactsWithSky = sunInSky;
		if(HasMoon() && this.hdMoon.interactsWithSky != moonInSky)
			this.hdMoon.interactsWithSky = moonInSky;
	}

	// Switches how the moon is drawn whenever the active preset changes
	public void SetMoonLook(AmbientPreset preset){
		if(!HasMoon() || preset == this.moonLookPreset)
			return;

		this.moonLookPreset = preset;
		CelestialBodyLook look = preset.GetMoonLook();

		if(look == null)
			look = this.defaultMoonLook;

		look.ApplyTo(this.hdMoon);

		// The look overwrites the disc size and its shading, so the disc is shown or hidden and shaded again for the new preset
		this.currentMoonLook = look;
		this.moonDiscVisible = IsMoonDiscVisible(preset, this.hdMoon.angularDiameter);
		ApplyMoonDisc();
		this.moonBodyShading = false;
		ApplyMoonShading();
	}

	// Lens flares of the sun and the moon. weatherMultiplier dims them under clouds (see WeatherCast.GetFlareMultiplier)
	public void SetFlares(AmbientPreset preset, int x, float weatherMultiplier){
		if(!preset.HasFlare()){
			this.dayFlare.enabled = false;
			if(HasMoon())
				this.nightFlare.enabled = false;
			return;
		}

		this.dayFlare.enabled = AmbientPreset.IsSunUp(x);

		if(x >= 240 && x <= 300)
			this.dayFlare.intensity = Mathf.Lerp(0.4f, 1f, (x-240)/60f) * weatherMultiplier;
		else if(x >= 1140 && x < 1200)
			this.dayFlare.intensity = Mathf.Lerp(1f, 0.4f, (x-1140)/60f) * weatherMultiplier;
		else
			this.dayFlare.intensity = weatherMultiplier;

		if(HasMoon())
			SetMoonFlare(x, weatherMultiplier);
	}

	private void SetMoonFlare(int x, float weatherMultiplier){
		this.nightFlare.enabled = x >= 1020 || !AmbientPreset.IsSunUp(x) && x < 720;

		if(x >= 360 && x < 420)
			this.nightFlare.intensity = Mathf.Lerp(1f, 0.4f, (x-360)/60f) * weatherMultiplier;
		else if(x >= 1020 && x < 1080)
			this.nightFlare.intensity = Mathf.Lerp(0.4f, 1f, (x-1020)/60f) * weatherMultiplier;
		else
			this.nightFlare.intensity = weatherMultiplier;
	}

	/*
	Shadows go to the sun light while it is the lit light (see AmbientPreset.IsSunLightLit), and to the moon otherwise. Written only when they change
	A light at 0 lux (caves) gives no light to block, but HDRP would still draw every chunk into its shadow map, so its shadows are off.
	Must be called after both intensities are set, so a lit light always has its shadows, also while an ambience fades into another
	*/
	private void EnableShadow(AmbientPreset preset, float t){
		bool allowed = preset.HasCelestialShadows();
		bool sunShadows = allowed && AmbientPreset.IsSunLightLit(t) && this.sun.intensity > 0f;
		bool moonShadows = allowed && !AmbientPreset.IsSunLightLit(t) && HasMoon() && this.moon.intensity > 0f;

		if((this.sun.shadows != LightShadows.None) != sunShadows)
			this.hdSun.EnableShadows(sunShadows);
		if(HasMoon() && (this.moon.shadows != LightShadows.None) != moonShadows)
			this.hdMoon.EnableShadows(moonShadows);
	}

	// Bakes a light's colour temperature into a tint and turns the temperature off, so its colour can be written directly. Returns the tint
	private static Color BakeColorTemperature(Light light){
		if(!light.useColorTemperature)
			return Color.white;

		Color tint = Mathf.CorrelatedColorTemperatureToRGB(light.colorTemperature);
		light.useColorTemperature = false;
		return tint;
	}

	// The sun's disc and its flare in the sky. Hidden while the sun light glides, so they never travel across the sky (see AmbientPreset.IsSunDiscVisible)
	private void SetSunDisc(float diameter, bool visible){
		bool show = visible && diameter > 0f;
		this.hdSun.diameterOverride = show ? this.defaultSunDiscDiameter : 0f;
		this.hdSun.flareMultiplier = show ? this.defaultSunFlare : 0f;
	}

	/*
	Moon light and disc. discIntensity is the intensity the disc is drawn with while the moon gives no light (see ApplyMoonShading). Must be called after the
	moon's colour is set. The Physically Based Sky draws the disc from diameterOverride, not angularDiameter, so a diameter of 0 has to hide it here
	(like SetSunDisc). Otherwise a fully lit moon and its flare stay in the daytime sky and in every sky rebuild. Presets with a look of their own
	(like Core's New Moon) size their disc through the look. A moon with no light and no disc is turned off, so HDRP drops it from the light loop
	and the sky instead of drawing it for nothing
	*/
	private void SetMoon(AmbientPreset preset, float intensity, float diameter, float discIntensity){
		this.moon.intensity = intensity;
		this.hdMoon.angularDiameter = diameter;

		bool discVisible = IsMoonDiscVisible(preset, diameter);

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

		if(this.moon.enabled != active)
			this.moon.enabled = active;
	}

	private static bool IsMoonDiscVisible(AmbientPreset preset, float diameter){
		return diameter > 0f || preset.GetMoonLook() != null;
	}

	// Shows the disc with the current look, or hides it
	private void ApplyMoonDisc(){
		if(this.moonDiscVisible){
			this.hdMoon.diameterMultiplerMode = this.currentMoonLook.diameterMultiplierMode;
			this.hdMoon.diameterOverride = this.currentMoonLook.diameterOverride;
		}
		else{
			this.hdMoon.diameterMultiplerMode = false;
			this.hdMoon.diameterOverride = 0f;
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
				this.hdMoon.celestialBodyShadingSource = look.shadingSource;
				this.hdMoon.moonPhase = look.moonPhase;
				this.hdMoon.earthshine = look.earthshine;
				this.hdMoon.surfaceTint = look.surfaceTint;
				this.hdMoon.flareTint = look.flareTint;
				this.hdMoon.flareMultiplier = look.flareMultiplier;
				this.moonBodyShading = false;
			}
			return;
		}

		// Emission draws the disc as lightColor * intensity * surfaceTint / solidAngle, and its flare as lightColor * intensity * flareMultiplier * flareTint / solidAngle
		float diameter = this.hdMoon.diameterMultiplerMode ? this.hdMoon.diameterMultiplier * this.hdMoon.angularDiameter : this.hdMoon.diameterOverride;
		float solidAngle = 2f * Mathf.PI * (1f - Mathf.Cos(diameter * 0.5f * Mathf.Deg2Rad));

		if(solidAngle <= 0f || this.moonShadingSunIntensity <= 0f)
			return;

		// Manual at phase 0 draws the disc as sunColor * sunIntensity * surfaceTint * earthshine * 0.01, and its flare as sunColor * sunIntensity * flareMultiplier * flareTint
		float scale = this.moonDiscIntensity / (solidAngle * this.moonShadingSunIntensity);
		Color lightColor = this.moon.color.linear;

		this.hdMoon.celestialBodyShadingSource = HDAdditionalLightData.CelestialBodyShadingSource.Manual;
		this.hdMoon.moonPhase = 0f;
		this.hdMoon.earthshine = 100f * scale;
		this.hdMoon.surfaceTint = DivideColor(look.surfaceTint.linear * lightColor, this.moonShadingSunColor).gamma;
		this.hdMoon.flareTint = DivideColor(look.flareTint.linear * lightColor, this.moonShadingSunColor).gamma;
		this.hdMoon.flareMultiplier = look.flareMultiplier * scale;
		this.moonBodyShading = true;
	}

	// Reads the moon light's Manual shading light, which HDRP keeps internal. If it can't be read, HDRP's default for the scene's moon (white, 1) is kept
	private void ReadMoonShadingLight(){
		BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
		FieldInfo colorField = typeof(HDAdditionalLightData).GetField("sunColor", flags);
		FieldInfo intensityField = typeof(HDAdditionalLightData).GetField("sunIntensity", flags);

		if(colorField != null && colorField.FieldType == typeof(Color))
			this.moonShadingSunColor = (Color)colorField.GetValue(this.hdMoon);
		if(intensityField != null && intensityField.FieldType == typeof(float))
			this.moonShadingSunIntensity = (float)intensityField.GetValue(this.hdMoon);
	}

	private static Color DivideColor(Color a, Color b){
		return new Color(b.r > 0f ? a.r / b.r : 0f, b.g > 0f ? a.g / b.g : 0f, b.b > 0f ? a.b / b.b : 0f, a.a);
	}
}
