# Graphics Options

The Video and Graphics tabs of [Options](Journal_Menus.md#options) hold the settings that adapt the game to the player's hardware and screen. They are saved in the client's `config.cfg` and applied by [GraphicsSettingsApplier.cs](../Assets/Scripts/Configs/GraphicsSettingsApplier.cs). Everything here is client-only: the Server has no window.

The options come in phases (see the plan in this page's history):

| Phase | Options | Status |
|---|---|---|
| 1 | Display: Window Mode, Resolution, VSync, FPS Limit, Brightness | done |
| 2 | Quality (Graphics tab): Preset, Shadows, Ambient Occlusion, Reflections, Fog Quality, Anti-Aliasing, Post-processing | done |
| 3 | Resolution (Graphics tab): Render Scale | done |

## Display options (Phase 1)

| Option | `config.cfg` | Values | Applied |
|---|---|---|---|
| Window Mode | `window_mode` | 0 Fullscreen (exclusive), 1 Borderless Window (default), 2 Windowed | Menu start, Save |
| Resolution | `resolution_width`, `resolution_height`, `refresh_rate` | pixels and whole Hz. 0 is the monitor's own (native) resolution and refresh rate, the default | Menu start, Save |
| VSync | `vsync` | 1 on, 0 off (default) | Menu start, Save |
| FPS Limit | `fps_cap` | 0 no limit (default), or 30, 60, 120, 144, 165, 240 | Menu start, Save |
| Brightness | `brightness` | -100 to 100, in hundredths of an EV (100 is twice as bright) | When a game starts, Save inside a world |

- **When they apply:** `MenuManager.Start` calls `GraphicsSettingsApplier.ApplyDisplay()` right after `Configurations.LoadConfigFile()`, and `OptionsMenu.Save` calls it after saving. The window is only changed when it differs from the saved settings, so calling it again is free.
- **Resolution list:** `GetResolutions()` lists `Screen.resolutions`, one entry per size and whole-Hz refresh rate, largest and fastest first. A saved resolution the monitor no longer offers (another monitor, a hand-edited file) falls back to the same size at its fastest rate, then to the native resolution.
- **VSync and the FPS Limit:** Unity ignores `Application.targetFrameRate` while VSync is on, so the FPS Limit is dimmed until VSync is turned off. With no limit, `targetFrameRate` is -1.
- **Brightness:** `AmbientHandler.RefreshBrightness` adds `brightness / 100` to the exposure compensation (`AmbientPreset.EXPOSURE_METERING_COMPENSATION`). HDRP subtracts the compensation from the metered EV, so a positive value brightens. Biome exposure, auto-exposure limits and caves keep working and are only shifted. The [stages](Menu_Stages.md#sky) behind the Main Menu and Character Creation use it too. The rest of the Menu scene has its own volume, without Brightness.

## Quality options and presets (Phase 2)

They're in the Graphics tab, kept in `config.cfg` and listed in [GraphicsQuality.cs](../Assets/Scripts/Configs/GraphicsQuality.cs) (levels, presets, auto-detect). `ChunkLoader.Awake` applies them when a game starts, through `GraphicsSettingsApplier.ApplyQuality`, and `GameSettingsApplier` applies them again when they're changed [inside a world](Game_Menu.md#settings-inside-a-world). `MenuStageSkybox` applies them to the menu's camera whenever a stage is shown.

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
| Reflections | `ScreenSpaceReflection.enabled`, and its `quality` (tiers 0–2: 16, 32 and 64 ray steps). Off also sets `enabledTransparent` to false: HDRP switches reflections on transparent surfaces separately, and water and ice are transparent. The sky's reflection stays at every level: it's HDRP's fallback and costs nothing. The first-person arms and attachments are drawn where SSR can't see them, so they're never reflected (see [First_Person_Overlay.md](First_Person_Overlay.md)) |
| Fog Quality | `Fog.quality` (volumetric budget tiers 0.166, 0.33, 0.666) |
| Anti-Aliasing | the player camera's `HDAdditionalCameraData.antialiasing` (SMAA at High quality) |
| Post-processing | `Bloom.quality` (tier 0 or 2) |

**Shadow distance.** `HDShadowSettings.maxShadowDistance` is `min(300, (Render Distance + 1) × 16)` at every level (`GraphicsSettingsApplier.GetShadowDistance`). Shadows past the loaded world have nothing to fall on, and spreading the cascades to 300 blocks blurred the shadows near the player. `FoliageRenderer` reads the distance and cascades from the camera's volume stack, so grass shadows follow.

**Memory.** Lower levels save GPU time. Video memory drops for the sun's shadow map (64 MB at Ultra, 4 MB at Low); Reflections and fog buffers stay partly allocated, since `HDRPAsset.asset` still supports them.

## Render Scale (Phase 3)

| Option | `config.cfg` | Values |
|---|---|---|
| Render Scale | `render_scale` | 50 to 100, the percentage of the resolution the world is drawn at. 100 (default) turns scaling off completely |

It isn't part of the presets. `GraphicsSettingsApplier.SetRenderScale` applies it with the quality options, to the player's camera and to the menu's camera behind stages. Canvases are overlays, so the UI is always at full resolution. At 75% the graphics card draws 56% of the pixels, and at 50% a quarter of them.

- **Upscaler:** under 100%, FSR 1 always enlarges the image. It works on every graphics card and with every Anti-Aliasing option. There is no option to pick another one, on purpose.
- **HDRP Asset:** `HDRPAsset.asset` has Dynamic Resolution enabled from 50% to 100%, with FSR 1 as its filter and no advanced upscalers. It's of the Software type, which works the same in DirectX 11 and 12 and suits a scale that doesn't change by itself. Cameras only use it if they ask for it (`allowDynamicResolution`), and only `SetRenderScale` does.

## UI Theme

UI Theme, in the Game tab, picks the look of the menus, the journal and the hotbars. It's saved as `ui_theme`, the theme's code (`wood` by default), and `Configurations.SetUITheme` passes it to [UITheme.cs](../Assets/Scripts/UI/UITheme.cs). A code that isn't in `THEME_LIST.txt` becomes `wood`. The menus change at once, and the journal and the hotbars have it in the next game. It isn't part of the presets, and never makes the Preset Custom. See [add_new_ui_theme.md](../SOPs/add_new_ui_theme.md).

## The Server's frame rate

`FPSLimiter` was removed. It forced VSync on, so on the client its frame rates never took effect, and players got their monitor's refresh rate. The headless Server relied on it for its only frame cap. `ChunkLoader_Server.Start` now sets `QualitySettings.vSyncCount = 0` and `Application.targetFrameRate = 60` (`SERVER_FRAME_RATE`). Without them the Server's loop would run uncapped and use a full CPU core.

## The Video and Graphics tabs (UI)

Both are built in code by [OptionsMenu.cs](../Assets/Scripts/UI/Menus/OptionsMenu.cs) (`BuildVideo` and `BuildGraphics`), like the rest of Options. See [Journal_Menus.md](Journal_Menus.md#options) for its rows, descriptions and usage bars.

## Adding an option

1. Add its field to [Configurations.cs](../Assets/Scripts/Configs/Configurations.cs): `Start` (default), `SaveConfigFile`, `HandleConfigDefaults` and `HandleConfigField`.
2. Apply it in `GraphicsSettingsApplier`, or where the system it changes reads it. If it's only read when a game starts, apply it in `GameSettingsApplier` too, for players who change it inside a world.
3. Add its row to `BuildVideo` or `BuildGraphics` in `OptionsMenu`, and its usage to `Resources/UI/OPTIONS_USAGE.json`. A quality option also goes in `GraphicsQuality.PRESETS`, and in `OptionsMenu.GetPresetUsage`.
4. Add its name and its `.description` to every language (`SOPs/add_new_language.md`) and run `DevScripts/Localization/localization_check.py`.
