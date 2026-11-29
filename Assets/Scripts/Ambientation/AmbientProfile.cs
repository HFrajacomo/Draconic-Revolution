using System;

/*
Ambient profile: one JSON per ambience in "Resources/World Generation/Ambience/", registered in AMBIENT_LIST and used by biomes by name.
Values that change along the day have one entry per phase (sunrise, day, sunset, night) or per day and night. Equal entries keep them still.
Colors are [r, g, b] or [r, g, b, a] arrays
*/
[Serializable]
public class AmbientProfile{
	public bool isSurface;
	public bool hasFlare;
	public bool hasClouds = true;
	public bool celestialShadows = true;
	public float caveDarkness;
	public float lightVolumetricDimmer;
	public float voxelLightFloor;
	public float voxelAmbient;
	public ExposureProfile exposure;
	public SkyProfile sky;
	public FogProfile fog;
	public CloudProfile clouds;
	public ColorGradingProfile colorGrading;
	public LightingProfile lighting;
	public SunProfile sun;
	public MoonProfile moon;
	public PrecipitationProfile precipitation;
}

[Serializable]
public class PhaseColorProfile{
	public float[] sunrise;
	public float[] day;
	public float[] sunset;
	public float[] night;
}

[Serializable]
public class PhaseFloatProfile{
	public float sunrise;
	public float day;
	public float sunset;
	public float night;
}

[Serializable]
public class DayNightProfile{
	public float day;
	public float night;
}

[Serializable]
public class ExposureProfile{
	public float baseValue;
	public float offset;
}

[Serializable]
public class SkyProfile{
	public PhaseColorProfile horizonTint;
	public PhaseColorProfile zenithTint;
	public float[] groundTint;
	public bool starsAlwaysVisible;
}

[Serializable]
public class FogProfile{
	public PhaseFloatProfile attenuation;
	public float[] albedo;
	public DayNightProfile ambientLight;
	public float baseHeight;
	public float maximumHeight;
	public float anisotropy;
}

[Serializable]
public class CloudProfile{
	public PhaseColorProfile tint;
}

[Serializable]
public class ColorGradingProfile{
	public float whiteBalanceTemperature;
	public float whiteBalanceTint;
	public PhaseColorProfile gain;
}

[Serializable]
public class LightingProfile{
	public DayNightProfile indirectDiffuse;
	public DayNightProfile floorLighting;
	public bool surfaceShafts;
}

[Serializable]
public class SunProfile{
	public string mode;
	public float[] rotation;
	public DayNightProfile intensity;
	public float diameter;
	public float[] color;
}

[Serializable]
public class MoonProfile{
	public string mode;
	public float[] rotation;
	public float anchorHeight;
	public float anchorDistance;
	public float anchorYaw;
	public DayNightProfile intensity;
	public DayNightProfile diameter;
	public float[] color;
	public bool hasLook;
	public CelestialLookProfile look;
}

[Serializable]
public class CelestialLookProfile{
	public string shadingSource;
	public float moonPhase;
	public float moonPhaseRotation;
	public float earthshine;
	public bool diameterMultiplierMode;
	public float diameterMultiplier;
	public float diameterOverride;
	public float[] surfaceTint;
	public float flareSize;
	public float flareFalloff;
	public float[] flareTint;
	public float flareMultiplier;
}

[Serializable]
public class PrecipitationProfile{
	public int spawnRate;
	public bool snow;
}
