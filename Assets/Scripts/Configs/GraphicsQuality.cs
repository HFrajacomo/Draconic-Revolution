using UnityEngine;

/*
Quality options of the Graphics tab and their presets. The options are kept in Configurations (saved in config.cfg) and applied by
GraphicsSettingsApplier.ApplyQuality when a game starts
	A preset only writes the six quality options. Any option the player changes afterwards makes the preset Custom, unless the six values
	match a preset again. The preset is always worked out from the options (PresetOf), so config.cfg can't disagree with itself
	Ultra is the game's look before these options existed, with Ambient Occlusion raised to High and TAA instead of SMAA
See Game Details/Graphics_Options.md
*/
public static class GraphicsQuality{
	// Presets, in the order of the Preset setting. CUSTOM is shown when the options match no preset
	public static readonly int PRESET_LOW = 0;
	public static readonly int PRESET_MEDIUM = 1;
	public static readonly int PRESET_HIGH = 2;
	public static readonly int PRESET_ULTRA = 3;
	public static readonly int PRESET_CUSTOM = 4;
	public static readonly int PRESET_COUNT = 4;

	/*
	Levels of each option, in the order of its setting in Options
		Shadows: Low, Medium, High, Ultra. Never off: the sun's shadows are part of the look
		Ambient Occlusion and Reflections: Off, Low, Medium, High
		Fog Quality: Low, Medium, High. Never off: biomes and weather need their fog
		Anti-Aliasing: Off, FXAA, SMAA, TAA
		Post-processing: Low, High
	*/
	public static readonly int SHADOW_LEVELS = 4;
	public static readonly int AO_LEVELS = 4;
	public static readonly int REFLECTION_LEVELS = 4;
	public static readonly int FOG_LEVELS = 3;
	public static readonly int AA_LEVELS = 4;
	public static readonly int POST_LEVELS = 2;

	public static readonly int AO_OFF = 0;
	public static readonly int REFLECTIONS_OFF = 0;
	public static readonly int AA_OFF = 0;
	public static readonly int AA_FXAA = 1;
	public static readonly int AA_SMAA = 2;
	public static readonly int AA_TAA = 3;

	// Each preset's options: Shadows, Ambient Occlusion, Reflections, Fog Quality, Anti-Aliasing, Post-processing
	private static readonly int[][] PRESETS = {
		new int[]{0, 1, 0, 0, 1, 0}, // Low: Low shadows, Low AO, no reflections, Low fog, FXAA, Low post-processing
		new int[]{1, 2, 1, 1, 2, 1}, // Medium
		new int[]{2, 2, 2, 2, 2, 1}, // High
		new int[]{3, 3, 3, 2, 3, 1}, // Ultra: the look before these options existed, with full-resolution (High) AO and TAA
	};

	/*
	Graphics memory (MB) from which AutoDetect picks Medium, High and Ultra: about 2, 4 and 8 GB.
	A little under the round sizes, since cards report a bit less than their size (an 8 GB card can report 7.9 GB)
	*/
	private static readonly int[] AUTO_DETECT_MEMORY = {1800, 3600, 7500};


	// The preset the current options match, or PRESET_CUSTOM
	public static int PresetOf(){
		for(int p = 0; p < PRESET_COUNT; p++){
			int[] row = PRESETS[p];

			if(row[0] == Configurations.shadowQuality && row[1] == Configurations.ambientOcclusion && row[2] == Configurations.reflections
				&& row[3] == Configurations.fogQuality && row[4] == Configurations.antiAliasing && row[5] == Configurations.postProcessing)
				return p;
		}

		return PRESET_CUSTOM;
	}

	// Writes a preset's options. PRESET_CUSTOM (or any other value) changes nothing
	public static void ApplyPreset(int preset){
		if(preset < 0 || preset >= PRESET_COUNT)
			return;

		int[] row = PRESETS[preset];

		Configurations.SetShadowQuality(row[0]);
		Configurations.SetAmbientOcclusion(row[1]);
		Configurations.SetReflections(row[2]);
		Configurations.SetFogQuality(row[3]);
		Configurations.SetAntiAliasing(row[4]);
		Configurations.SetPostProcessing(row[5]);
		Configurations.graphicsPreset = preset;
	}

	// First run only (no config.cfg yet): a preset from the graphics card's memory
	public static void AutoDetect(){
		int memory = SystemInfo.graphicsMemorySize;
		int preset = PRESET_LOW;

		for(int i = 0; i < AUTO_DETECT_MEMORY.Length; i++){
			if(memory >= AUTO_DETECT_MEMORY[i])
				preset = i + 1;
		}

		ApplyPreset(preset);
		Debug.Log($"[GraphicsQuality] First run: {memory} MB of graphics memory, preset {preset} (0 Low to 3 Ultra)");
	}

	// A level kept inside an option's range, so a hand-edited config.cfg can't ask for one that doesn't exist
	public static int ClampLevel(int level, int levels){
		return Mathf.Clamp(level, 0, levels - 1);
	}
}
