# Graphics Options

The Video and Graphics tabs of Options hold the settings that adapt the game to the player's hardware and screen. They are saved in the client's `config.cfg` and applied by [GraphicsSettingsApplier.cs](../Assets/Scripts/Configs/GraphicsSettingsApplier.cs). Everything here is client-only: the Server has no window.

The options come in phases (see the plan in this page's history):

| Phase | Options | Status |
|---|---|---|
| 1 | Display: Window Mode, Resolution, VSync, FPS Limit, Brightness | done |
| 2 | Quality (Graphics tab): Preset, Shadows, Ambient Occlusion, Reflections, Fog Quality, Anti-Aliasing, Post-processing | done |

## Display options (Phase 1)

| Option | `config.cfg` | Values | Applied |
|---|---|---|---|
| Window Mode | `window_mode` | 0 Fullscreen (exclusive), 1 Borderless Window (default), 2 Windowed | Menu start, Save & Exit |
| Resolution | `resolution_width`, `resolution_height`, `refresh_rate` | pixels and whole Hz. 0 is the monitor's own (native) resolution and refresh rate, the default | Menu start, Save & Exit |
| VSync | `vsync` | 1 on, 0 off (default) | Menu start, Save & Exit |
| FPS Limit | `fps_cap` | 0 no limit (default), or 30, 60, 120, 144, 165, 240 | Menu start, Save & Exit |
| Brightness | `brightness` | -100 to 100, in hundredths of an EV (100 is twice as bright) | when a game starts |

- **When they apply:** `MenuManager.Start` calls `GraphicsSettingsApplier.ApplyDisplay()` right after `Configurations.LoadConfigFile()`, and `OptionsMenu.SaveAndLeaveMenu` calls it after saving. The window is only changed when it differs from the saved settings, so calling it again is free.
- **Resolution list:** `GetResolutions()` lists `Screen.resolutions`, one entry per size and whole-Hz refresh rate, largest and fastest first. A saved resolution the monitor no longer offers (another monitor, a hand-edited file) falls back to the same size at its fastest rate, then to the native resolution.
- **VSync and the FPS Limit:** Unity ignores `Application.targetFrameRate` while VSync is on, so the FPS Limit dropdown is greyed out until VSync is turned off. With no limit, `targetFrameRate` is -1.
- **Brightness:** `AmbientHandler.Start` adds `brightness / 100` to the exposure compensation (`AmbientPreset.EXPOSURE_METERING_COMPENSATION`). HDRP subtracts the compensation from the metered EV, so a positive value brightens. Biome exposure, auto-exposure limits and caves keep working and are only shifted. The Menu scene has its own volume, so Brightness shows in game only.

## Quality options and presets (Phase 2)

They're in the Graphics tab, kept in `config.cfg` and listed in [GraphicsQuality.cs](../Assets/Scripts/Configs/GraphicsQuality.cs) (levels, presets, auto-detect). `ChunkLoader.Awake` applies them once when a game starts, through `GraphicsSettingsApplier.ApplyQuality`, since they only change in the main menu.

| Option (`config.cfg`) | Levels | Low | Medium | High | Ultra |
|---|---|---|---|---|---|
| Shadows (`shadow_quality`) | 0 Low, 1 Medium, 2 High, 3 Ultra. **Never off**: the sun's shadows are part of the look | Low | Medium | High | Ultra |
| Ambient Occlusion (`ambient_occlusion`) | 0 Off, 1 Low, 2 Medium, 3 High (full resolution) | Low | Medium | Medium | High |
| Reflections (`reflections`) | 0 Off, 1 Low, 2 Medium, 3 High | Off | Low | Medium | High |
| Fog Quality (`fog_quality`) | 0 Low, 1 Medium, 2 High. Never off: biomes need their fog | Low | Medium | High | High |
| Anti-Aliasing (`anti_aliasing`) | 0 Off, 1 FXAA, 2 SMAA, 3 TAA | FXAA | SMAA | SMAA | TAA |
| Post-processing (`post_processing`) | 0 Low, 1 High | Low | High | High | High |

- **Ultra is the game's look from before these options existed, with Ambient Occlusion raised from Medium to High and TAA instead of SMAA**, and is the default of an existing `config.cfg`.
- **Presets:** `graphics_preset` is 0 Low, 1 Medium, 2 High, 3 Ultra or 4 Custom. It's always worked out again from the six options (`GraphicsQuality.PresetOf`) when `config.cfg` is read, so a hand-edited file can't disagree with itself. Picking a preset writes the six options; changing one option makes the preset Custom, unless they match a preset again. Display options, Render Distance, Foliage Distance, Particles and Grass Shadows aren't part of presets.
- **Auto-detect:** only when `config.cfg` doesn't exist yet (a new install). `GraphicsQuality.AutoDetect` picks a preset from `SystemInfo.graphicsMemorySize`: under about 2 GB Low, then Medium, from about 4 GB High, from about 8 GB Ultra (thresholds 1800, 3600 and 7500 MB, since cards report a little under their size).

**What each option changes.** `ApplyQuality` makes a global `Volume` named "Graphics Settings Volume", at priority 100 (above the scene's volume at 0 and the vignette volumes from 1), with a runtime profile. It overrides only quality parameters, so everything the biomes drive (fog colour and density, exposure, sky...) still comes from the scene's profile and `AmbientHandler`.

| Option | Changes |
|---|---|
| Shadows | the sun's and moon's `HDAdditionalLightData` resolution level (`HDRPAsset` tiers: 1024, 2048, 3072, 4096), and `HDShadowSettings.cascadeShadowSplitCount` (2, 3, 4, 4) |
| Ambient Occlusion | `ScreenSpaceAmbientOcclusion.quality` (HDRP tiers 0–2: 4, 6 and 16 steps, High at full resolution). Off sets its `intensity` to 0 |
| Reflections | `ScreenSpaceReflection.enabled`, and its `quality` (tiers 0–2: 16, 32 and 64 ray steps). Off also sets `enabledTransparent` to false: HDRP switches reflections on transparent surfaces separately, and water and ice are transparent. The sky's reflection stays at every level: it's HDRP's fallback and costs nothing |
| Fog Quality | `Fog.quality` (volumetric budget tiers 0.166, 0.33, 0.666) |
| Anti-Aliasing | the player camera's `HDAdditionalCameraData.antialiasing` (SMAA at High quality) |
| Post-processing | `Bloom.quality` (tier 0 or 2) |

**Shadow distance.** `HDShadowSettings.maxShadowDistance` is `min(300, (Render Distance + 1) × 16)` at every level (`GraphicsSettingsApplier.GetShadowDistance`). Shadows past the loaded world have nothing to fall on, and spreading the cascades to 300 blocks blurred the shadows near the player. `FoliageRenderer` reads the distance and cascades from the camera's volume stack, so grass shadows follow.

**Memory.** Lower levels save GPU time. Video memory drops for the sun's shadow map (64 MB at Ultra, 4 MB at Low); Reflections and fog buffers stay partly allocated, since `HDRPAsset.asset` still supports them.

## The Server's frame rate

`FPSLimiter` was removed. It forced VSync on, so on the client its frame rates never took effect, and players got their monitor's refresh rate. The headless Server relied on it for its only frame cap. `ChunkLoader_Server.Start` now sets `QualitySettings.vSyncCount = 0` and `Application.targetFrameRate = 60` (`SERVER_FRAME_RATE`). Without them the Server's loop would run uncapped and use a full CPU core.

## The Video and Graphics tabs (UI)

The tab is a `GridLayoutGroup` of label and control pairs, inside the Options scroll view. `OptionsMenu.ToggleDiv` points that scroll view at the tab it opens (its `content` used to stay on the Game tab), so a tab taller than the view can be scrolled.

The Display rows are built by **Editor Tools/Options/Build Video Tab** ([VideoTabSetup.cs](../Assets/Scripts/EditorTools/VideoTabSetup.cs)), which can be run again safely:
- labels are copies of `FOV_label`, bound to their `options.video.*` keys;
- dropdowns are made and styled like the Language tab's (`LocalizationSetup.CreateDropdown`/`StyleDropdown`);
- the VSync toggle is a copy of `particles_toggle`, and the Brightness slider a copy of `FOV_slider` (-100 to 100).

Copies come with their source's scene events (`ToggleParticles`, `UpdateFOV`). The tool removes them, and `OptionsMenu.Awake` wires the Display rows in code. The dropdown texts are rebuilt when the language changes (`Localization.LanguageChanged`).

The Graphics tab is built by **Editor Tools/Options/Build Graphics Tab** (same file), which can also be run again safely:
- the tab is a copy of the Admin tab, emptied, placed after the Video tab; its button is a copy of the Admin tab's button, after the Video one, retargeted to open it (`LocalizationSetup.RetargetToggleDiv`, `AddToButtonGroup` and `FitTabButtons`, which shrinks the six buttons to fit);
- it holds the seven quality dropdowns, then Foliage Distance, Particles and Grass Shadows, moved from the Video tab with their scene events;
- it wires `OptionsMenu.graphicsTab`, `graphicsButton` and the dropdowns.

Run **Editor Tools/Localization/Bind Scene Texts** afterwards: the paths of the three moved labels changed (they're updated in `LocalizationSetup.SCENE_TEXTS`).

## Adding an option

1. Add its field to [Configurations.cs](../Assets/Scripts/Configs/Configurations.cs): `Start` (default), `SaveConfigFile`, `HandleConfigDefaults` and `HandleConfigField`.
2. Apply it in `GraphicsSettingsApplier`, or where the system it changes reads it.
3. Add its row to `ROWS` (Video tab) or `QUALITY_ROWS` (Graphics tab) in `VideoTabSetup`, run the tool, then add its field and listener to `OptionsMenu`. A quality option also goes in `GraphicsQuality.PRESETS`.
4. Add its texts to every language (`SOPs/add_new_language.md`) and run `DevScripts/Localization/localization_check.py`.
