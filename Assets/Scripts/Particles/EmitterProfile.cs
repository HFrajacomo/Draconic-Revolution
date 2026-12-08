using System;

/*
Particle emitter profile: one JSON per emitter in "Resources/Particles/Emitters/", registered in EMITTER_LIST.
An emitter listens to an Anchor (see AnchorProfile) and spawns particles from its voxels near the camera while the Anchor's level
is between minLevel and maxLevel and the player is in one of its biomes.
"particle" holds the parameters of minLevel. levelModifiers change them for a single level, on top of "particle" (they don't stack between levels).
Ranges are [min, max] arrays and colors are [r, g, b] or [r, g, b, a] arrays
*/
[Serializable]
public class EmitterProfile{
	public string anchor;                      // Codename of the Anchor this emitter listens to
	public string[] biomes;                    // BIOME_LIST codenames it triggers in. Empty for every biome
	public int minLevel = 1;                   // Anchor levels this emitter is active in
	public int maxLevel = 1;
	public float transitionSeconds = 2f;       // How long its parameters ease when the level changes or the emitter stops
	public EmitterParticleProfile particle;
	public EmitterBlockVariantProfile[] blockVariants;
	public EmitterWindProfile wind;
	public float rainRateMultiplier = 1f;      // Rate multiplier at full rain
	public EmitterLevelModifierProfile[] levelModifiers;
}

[Serializable]
public class EmitterParticleProfile{
	public string texture;                     // Texture in "Resources/Particles/Textures/". It's drawn with a copy of the shared ParticleBase material
	public int sheetColumns = 1;               // Texture sheet: every row is a variant (see blockVariants), every column a random look of that variant
	public int sheetRows = 1;
	public int maxParticles = 30;
	public float rate = 2f;
	public float[] size;
	public float[] fallSpeed;
	public string lifetimeMode = "FIXED";      // EmitterLifetimeMode
	public float[] lifetime;
	public int maxDropScan = 32;               // Blocks searched below the Anchor for the ground (UNTIL_GROUND)
	public float[] rotationSpeed;
	public float noiseStrength;
	public float noiseFrequency = 0.5f;
	public float fadeIn = 0.1f;                // Fraction of the lifetime spent fading in
	public float fadeOut = 0.2f;               // Fraction of the lifetime spent fading out
}

[Serializable]
public class EmitterBlockVariantProfile{
	public string block;                       // Block of the Anchor
	public int sheetRow;                       // Row of the texture sheet its particles use
	public float[] tint;                       // Color multiplied with the particle's texture
}

[Serializable]
public class EmitterWindProfile{
	public bool affectsMovement;
	public float movementInfluence;            // Horizontal speed at full wind, in blocks per second
	public bool affectsRate;
	public float rateAtMaxWind = 1f;           // Rate multiplier at full wind
	public bool affectsNoise;
	public float noiseAtMaxWind = 1f;          // Noise strength multiplier at full wind
}

[Serializable]
public class EmitterLevelModifierProfile{
	public int level;
	public string parameter;                   // EmitterParameter
	public string operation;                   // EmitterOperation
	public float value;
}
