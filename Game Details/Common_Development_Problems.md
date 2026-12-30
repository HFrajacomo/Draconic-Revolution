# Common Development Problems

Some problems only happen while developing in the Unity Editor and look like engine or rendering bugs, but come from how the Editor is set up. This document lists them, what causes them and how to fix them, so nobody has to investigate them from scratch again.

### Topics

 - Server Profile Active in the Editor
 - Sky Flicker in Standalone Builds (root cause: Graphics Jobs; earlier triggers: the CPU ambient probe, and two lit celestial lights)
 - Blinking Menu Stages
 - Lens Flare Debug View Errors
 - Missing Buffer Warnings on Previews

## Server Profile Active in the Editor

### Symptoms

 - **Dark blinking on the surface.** The whole screen turns darker for an instant, over and over. It's worse at low sun (sunrise and sunset), happens more while turning the camera, and probably doesn't happen at night. Nothing is logged in the Console.
 - **The sun's lens flare is gone.** It only comes back when **Screen Space Occlusion** is turned off on the Sun's Lens Flare (SRP) component, and then it also shows through terrain.

### Cause

The **Windows Server** (Dedicated Server) profile is active in **File → Build Profiles** while the game is run in the Editor. This usually happens after making a Server build, when the Editor isn't switched back to the **Windows** profile afterwards.

With the Server profile active, the Editor compiles every script, including Unity's own packages, with the `UNITY_SERVER` define, and it uses the Server platform's settings. Client Standalone builds are compiled for the Windows platform, so they never have `UNITY_SERVER`, and **none of these problems happen in Standalone builds**. Only Play mode in the Editor is affected.

### Why the lens flare disappears

 1. HDRP stores the visibility of each lens flare in a small occlusion texture. Before creating it, `LensFlareCommonSRP.IsOcclusionRTCompatible()` (in `com.unity.render-pipelines.core`) checks if the platform supports it, and that check starts with `#if UNITY_SERVER return false;`. So with the Server profile, the texture is never created.
 2. HDRP's lens flare shader (`LensFlareDataDriven.shader`) only has a fallback that reads the depth buffer directly on OpenGL. On D3D12, D3D11 and Vulkan, it still reads the occlusion texture that doesn't exist, gets 0, and treats every flare with occlusion as fully hidden, every frame.

### Why the screen blinks

The sky's lighting (its ambient light and reflections) is rebuilt by HDRP whenever something in its sky hash changes. That includes the sun's exact rotation and intensity, the sky tints, the star map, every Cloud Layer value and the fog's ambient dimmer, and `AmbientHandler` changes one of these every few frames. On a rebuild, HDRP can light the terrain with an out-of-date ambient light for a frame while the new one is read back from the GPU, which shows as a dark blink. With the Server profile active, those rebuilds show up as blinks. With the Windows profile, and in Standalone builds, they don't.

As an extra protection, `AmbientHandler` writes every value of the sky hash together a few times per second (the Sky Commit), so HDRP swaps sky contexts rarely, even though the Physically Based Sky rebuilds every frame (**Update Mode: Realtime**, **Update Period** 0). See *Sky Updates* in [Voxel_Lighting.md](Voxel_Lighting.md).

### How to check

 - Open **File → Build Profiles**. The active profile is marked there, and it should be **Windows**.
 - Or look for `-define:UNITY_SERVER` in `Library/Bee/artifacts/<id>.dag/Assembly-CSharp.rsp`. If it's there, the Editor is compiling as a server.

### Fix

 1. Open **File → Build Profiles**, select **Windows** and click **Switch Profile**. Unity recompiles and reimports, which takes a while.
 2. Always develop and test with the **Windows** profile. Switch to **Windows Server** only to make a Server build, and switch back right after.

## Sky Flicker in Standalone Builds

### Root Cause: Graphics Jobs

The flicker below came back three times. The two fixes further down each removed a **trigger** that made it show more often, but not its cause. The cause is Unity's **Graphics Jobs** in the Windows Player.

**Third report (2026-12-22).** A Client build at 06:24 in a new world. The water blinked between its normal teal and a dark brown.
 - The moon was fully off: intensity 0, no disc, no look. So HDRP's sky had a single lit light, and the "two lit lights" trigger below didn't apply.
 - Screenshots of the two states had the same sky colour. The sunlit sand was slightly greener in the normal state, and the water much greener and bluer. So the visible sky didn't change, but the sky's **lighting** (its reflection cubemap and GPU ambient probe) dropped out on the dark frames. Water is lit mostly by that ambient light, so it shows the drop most.
 - The Dec 10 captures show the same shape. On single frames, the cubemap's horizon fell about 5× and the GPU ambient probe about 18%, both computed from that frame's inputs. On some frames, HDRP builds the sky's lighting from the wrong light data.

**Why only Players.** The Windows Player ran with Graphics Jobs in Split mode. `Player.log` shows `GfxDevice: creating device client; kGfxThreadingModeSplitJobs`. The Editor never flickered.

**What races.** HDRP 17.6's Physically Based Sky writes its data outside the render graph's order:
 - `PhysicallyBasedSkyRenderer.UpdateCelestialBodyBuffer` fills `_CelestialBodyDatas` with an immediate `GraphicsBuffer.SetData` while the graph is being recorded.
 - `SkyRenderer.DoUpdate` pushes `ShaderVariablesPhysicallyBasedSky` through a command buffer that runs at once (`Graphics.ExecuteCommandBuffer`, "called during render graph construction").
 - The graph's passes then read and write the same buffers: `RenderSkyToCubemap`, `UpdateAmbientProbe` and `SetGlobalSkyData`.

Split Graphics Jobs record those passes on worker threads, so the immediate writes can land out of order. Update Period 0 rebuilds the sky every frame, so every frame is another chance for the race, which shows as irregular bursts. It's the same class of D3D12 Graphics Jobs bug as the GPU hang in [Optimization.md](Optimization.md) (Unity's UUM-153790).

**A/B runs** of the same build (made with Graphics Jobs on, Split by default), each launched with a different threading flag:

| Launch flag | Threading mode (`Player.log`) | Water flicker | Menu UI |
|---|---|---|---|
| none (Split) | `kGfxThreadingModeSplitJobs` | Flickers | Works |
| `-force-gfx-direct` | `kGfxThreadingModeDirect` | Gone | Missing after leaving a world |
| `-force-gfx-jobs native` | `kGfxThreadingModeClientWorkerNativeJobs` | Gone | Works |
| `-force-gfx-jobs legacy` | `kGfxThreadingModeClientWorkerJobs` | Gone | Works |

**Graphics Jobs off breaks the menu.** Unticking Graphics Jobs in Player Settings (which the Editor follows too) left every menu blank, except its background:
 - The Frame Debugger showed the canvas still drawn (`Canvas.RenderSubBatch`, 3 draws), but only the background image appeared. The button and text draws put nothing on screen.
 - Nothing in the menu code depends on threading, so it's a second Unity bug, in the path without Graphics Jobs.
 - So Graphics Jobs can't simply be turned off.

**Fix:** Graphics Jobs stay **on** for Windows, with **Graphics Jobs Mode: Legacy** (Player Settings > Windows > Other Settings > Rendering). It passed both tests, and it's not one of the modes (Split and Native) that UUM-153790 hangs in.
 - Rendering keeps its render thread, and draws are still recorded in parallel on job workers.
 - Legacy schedules that work less directly than Native, so it may cost a little CPU time on the render thread compared to Native. The GPU's work is the same.
 - The Server runs `-batchmode -nographics` and has no graphics device, so it's unaffected.

**Status: fixed** (Legacy and Native both passed in a Client build). Pending: the Editor and a new Client build with the mode set in Player Settings.

**Rules:**
 - Keep Graphics Jobs on with **Legacy** mode for Windows. Split makes the sky flicker, and off (or `-force-gfx-direct`) loses the menu UI.
 - Native also passed, but UUM-153790 hangs the GPU with it. Re-test Split and Native in a Client build after each Unity upgrade before moving to them: watch the water at 06:00–07:00 (take an F8 capture), check the menu at startup and after leaving a world, and check for GPU hangs.
 - For a Player-only flicker or corruption that the Editor never shows, A/B the build with `-force-gfx-jobs legacy|native|split` (and `-force-gfx-direct`) to rule the threading mode in or out. `Player.log`'s `GfxDevice:` line names the mode that ran.
 - The fixes below stay in place. They're correct on their own and keep HDRP's sky work per frame small.

### The CPU Ambient Probe (first trigger)

Only Standalone Client builds show it, never the Editor, and only in some worlds. The sky's own light drops out on some frames, while direct sunlight stays the same:
 - areas lit only by the sky's ambient light, like under tree canopies and inside leaf blocks, flicker between normal and almost black;
 - water flickers between its normal color and a darker one, as if its sky reflection were turned off.

It isn't tied to a time of day.

**What the captures showed:**
 - The sky cubemap was the same on every frame, so HDRP wasn't switching sky contexts.
 - On about 12 of every 300 frames, the CPU ambient probe (`ambientR/G/B`) dropped to a darker value. Chunks, foliage and water all took their ambient light from that probe, which is why only the sky-lit areas flickered.
 - With Unity's **Realtime GI** on (plus a stale `SampleScene/LightingData.asset` from the HDRP upgrade), the probe fell about 100× darker, almost black.
 - With both turned off, the probe fell only about 2× darker, and bluer. Water, which is mostly lit by ambient light, still flickered.
 - Only Unity's own GI settings changed between the two captures, yet the dark value changed. So the dark probe doesn't come from HDRP's sky.

**Status: fixed.** A Client build with Adaptive Probe Volumes on (below) no longer flickers.

**Cause:** Unity's legacy environment system overwrites HDRP's CPU ambient probe.
 - Every frame, HDRP writes its probe to `RenderSettings.ambientProbe`. It then switches `RenderSettings.ambientMode` to Skybox with its live sky cubemap (`SkyManager.SetupAmbientProbe`).
 - In a Player this always happens. In the Editor it follows `Lightmapping.realtimeGI`, which is why the Editor never showed the flicker.
 - In Skybox mode, Unity sometimes recomputes the ambient probe from that skybox and replaces HDRP's value for some frames.
 - Our code can't stop this: there's no hook between HDRP's write and the draws.

**Fix:** the renderers don't read the CPU probe anymore.
 - The HDRP Asset's *Light Probe System* is set to **Adaptive Probe Volumes**, with no Probe Volumes baked.
 - Without APV data, HDRP's light loop lights every non-lightmapped pixel from its **GPU** ambient probe (`_AmbientProbeData`). HDRP computes that probe on the GPU from the same sky in the same frame, and Unity's legacy system never touches it.
 - Realtime GI and the Lighting Data Asset stay off as well.

**Side effect: caves too bright.** With APV on and opaques rendered in Deferred, caves snapped to a much-too-bright look as soon as the Cave Factor started.
 - The voxel shaders gate the sky ambient by Natural Light through Ambient Occlusion (`skyOcclusion`).
 - In Deferred with APV, the GBuffer only carries AO on pixels with no emission (`Lit.hlsl`, EncodeIntoGBuffer and DecodeFromGBuffer). On any other pixel HDRP uses an AO of 1.
 - In caves the voxel shaders always emit something: Dark Adaptation, `_VoxelLightAmbient`, Shaft Ambient and Extra Light. So the gate was dropped and cave walls got the full sky ambient.
 - HDRP 17 no longer has *Force Forward Emissive* for Lit.
 - *Lit Shader Mode: Forward* fixes it, but costs too much: the frame rate dropped a lot near ~130 torches.
 - **Fix:** the opaque voxel graphs turn on **Override Baked GI** and feed it HDRP's GPU ambient probe through `VoxelAmbientGI` (`VoxelLightIntensity.hlsl`). HDRP then treats the pixel as lightmapped and stores `ambient * AO + emission` in the GBuffer, as it did before APV. `DevScripts/Code Gen/add_voxel_ambient_gi.py` wires a graph. See the APV note in [Voxel_Lighting.md](Voxel_Lighting.md).

**Rules:**
 - Keep *Light Probe System* on **Adaptive Probe Volumes**, and don't bake Probe Volumes in the game scenes.
 - Keep *Lit Shader Mode* on **Deferred**, and keep Override Baked GI (`VoxelAmbientGI`) on every opaque voxel graph. A new opaque voxel graph without it gets the full sky ambient in caves.
 - Keep Realtime GI and baked Lighting Data off in the game scenes. HDRP's sky and the voxel lighting provide all the lighting. Nothing in the game uses Enlighten: there are no GI-static objects, light probe groups or reflection probes.
 - A capture can still show dips in `ambientR/G/B`, because that column is the CPU probe, which nothing reads now. Judge the fix by what's on screen.

### Two Lit Celestial Lights (water and screen flicker)

After the ambient probe fix above, a later Client build flickered again in a new way. This is a separate problem with a separate fix.

**Symptoms:**
 - Only Standalone Client builds show it, never the Editor.
 - Mostly the **water** flickers, between its normal color and a much brighter or darker one, frame by frame, in irregular bursts. The rest of the terrain looks almost normal.
 - With the Cloud Layer turned off, the **whole screen** flickers instead, between normal and nearly black.
 - On the surface it only happens at dawn and dusk. The first report was 06:00 to 07:00 in a new world, which starts at 06:00. It never happens at night or at midday.

#### Investigation

**First capture** (07:00, the moon fading out). The `SkyCapture` columns showed that HDRP's sky cubemap itself is rendered in one of two states on each frame, in irregular runs of 1 to 7 frames:
 - At the horizon, the sky reflection (`skyHorizonG`) jumped 0.29 → 0.55. At the zenith it changed by only 5%.
 - The GPU ambient probe (`gpuAmbient`) switched with it (about 18%), and the CPU probe (`ambientR/G/B`) showed the same switch about 3 frames later, when its readback arrived. So the cubemap's content really changed. It wasn't a wrong buffer being bound.
 - Each of the two states changed smoothly, and only when the 4 Hz Sky Commit fired. So HDRP was drawing the sky from one of two sets of inputs, not reading garbage.
 - The water showed it strongly because it mostly reflects the sky near the horizon. Shaded terrain only got the 18% ambient swing, which is hard to see.
 - The two states split apart two frames after the moon turned off (`moonEnabled` → 0).

**Ruled out** by the capture and by reading HDRP 17.6's source:
 - the wind's per-frame cloud writes (nothing lined up with them);
 - the frame time;
 - HDRP's main light (`GetMainLight` was the Sun on every frame);
 - a second camera or reflection probe (the game has neither);
 - a separate lighting sky (`skyLightingOverrideLayerMask` is empty, so `lightingSky == visualSky`);
 - the cloud texture (moving clouds didn't change the sampled values).

**Sky Tests** (`SkyDiagnostics`, F9 to F11, see below), pressed while the flicker was visible at 06:30. At that moment the moon was lit at 0.14 lux next to the 4-lux sun, 23° above the horizon:

| Test | Result | What it means |
|---|---|---|
| F11 Forced On | No change | The moon was already on |
| F11 Forced Off | **Flicker gone at once**, in three separate sessions | The moon being lit at the same time as the sun is the trigger |
| F9 Clouds off | **The whole screen flickered**, much harder | On glitched frames the sky drops the sun's light. The clouds were unaffected and had been hiding it |
| F10 Wind freeze | No change | Swapping the sky context every frame (sky-hash churn) is not the cause |

The capture taken during F9 put numbers on it:

| | Normal frames | Glitched frames |
|---|---|---|
| Horizon, clouds on | 0.192 | 0.039 |
| Horizon, clouds off | 0.176 | 0.0013 (about 135× darker) |
| Zenith, clouds off | 0.030 | 0.0003 |
| GPU ambient, clouds off | 0.180 | 0.0013 |

With clouds on, the glitched frames keep about 0.038 of cloud light. Take that away and the atmosphere alone falls from about 0.154 to almost 0. The atmosphere lost the sun's light while the clouds kept it. The 135× drop is about what a sky lit by a 0.14-lux moon alone would look like next to one lit by the 4-lux sun.

**Configurations that never flicker:**
 - **Night:** the moon is lit and the sun stays in the sky at **0 lux**.
 - **Midday:** the sun is lit and the moon's Light is off.

HDRP's PBR sky treats a 0-lux directional light as a **body**: its disc is drawn but it doesn't light the atmosphere. So one lit light plus any number of bodies is fine. Two lit lights are not.

#### Cause

HDRP's Physically Based Sky flickers between frames in a Player when **two celestial lights are lit at once** (enabled, intensity above 0, `interactsWithSky` on).

`PhysicallyBasedSkyRenderer.UpdateCelestialBodyBuffer` sorts the directional lights each frame:
 - **lights** are enabled, interact with the sky and have an intensity other than 0. They light the atmosphere;
 - **bodies** have an intensity of 0. Only their disc is drawn.

A light with `interactsWithSky` off is in neither list, so the sky ignores it completely, but it still takes part in the light loop.

Where the surface sun and moon overlapped, before the fix:

| Light | Lit from | Lit until |
|---|---|---|
| Sun (`BehaviourSunsetIntensity`) | 04:00 (full from 05:00) | 20:00 (fading from 19:00) |
| Moon (old `BehaviourMoonsetIntensity`) | 18:00 (full from 19:00) | 07:00 (fading from 06:00) |

They overlapped **04:00–07:00 and 18:00–20:00**. Hell (sun 5 + moon 5) and Core (sun 0.8 + moon 0.4) light both all the time.

**Exactly how HDRP goes wrong isn't pinned down.** The distant sky (camera rendering space) is read from a Sky-View LUT:
 - `RenderSkyViewLut` rebuilds it only when the hash of the lights' direction and color changes;
 - the LUT is stored divided by `_CelestialLightExposure` (`SkyLUTGenerator.compute`, kernel `SkyViewLUT`);
 - it's scaled back by the `_CelestialLightExposure` in the global `ShaderVariablesPhysicallyBasedSky` constant buffer when the sky is drawn (`PhysicallyBasedSkyEvaluation.hlsl`, `EvaluateDistantAtmosphere`);
 - that constant buffer is pushed from more than one place (`DoUpdate` through its own immediately executed command buffer, and `SetGlobalSkyData`);
 - the celestial body buffer is filled with an immediate `SetData`.

With two lit lights, some frames are drawn with the wrong light set or scale. In the captures that showed up as the sun being dropped, or the sky drawn brighter. Fixing it inside HDRP would mean embedding and maintaining the whole HDRP package, so the fix removes the trigger instead.

#### Fix

HDRP's sky never sees two lit celestial lights. It has two parts.

**1. Surface hand-off.** The moonlight fits into the hours when the sun is at 0 lux.

> **Update:** this first version left a dark gap at 04:00 and 20:00, with both lights at 0. An instant swap at the horizon then fixed the darkness but made the sky colour jump. Now the sun light glides into the moon during the twilight (20:00–20:45 and 03:15–04:00): it turns towards the moon, fades to its intensity and takes its colour, and the moon light takes over in one frame when they're identical. One light is always lit and never both. See "Day and Night Cycle" in [Voxel_Lighting.md](Voxel_Lighting.md). The table below is the first version.


| Time | Sun | Moonlight (new) | Moon disc (`BehaviourMoonsetDiameter`, unchanged) |
|---|---|---|---|
| 00:00–03:00 | 0 | night (0.15) | night size |
| 03:00–04:00 | 0 | fades out | shrinks, then hides |
| 04:00–05:00 | fades in | 0 | hidden |
| 05:00–17:00 | day (4) | 0 | hidden |
| 17:00–19:00 | day | 0 | shown, as a 0-lux body |
| 19:00–20:00 | fades out | 0 | shown, as a 0-lux body |
| 20:00–21:00 | 0 | fades in | shown |
| 21:00–24:00 | 0 | night | shown |

 - The moonlight reaches 0 exactly when the sun starts rising (04:00), and starts exactly when the sun reaches 0 (20:00).
 - The disc keeps its own timing. From 17:00 to 20:00 it's drawn while the sun is lit, as a 0-lux body, which is the night setup with the sun and moon swapped.
 - The surface shaft light for caves (`SurfaceShaftLight` and `SurfaceShaftLightDirection`, used by `surfaceShafts`) is a shader value, not a celestial light, so it may blend the sun and the moon freely: the sun part dims over its last 10° into the horizon (`SurfaceShaftSun`) and the moon part grows as the twilight fades (`SurfaceShaftMoon`), so cave shafts don't get a dark dip at the handover.

**2. One sky light at a time** (`SkyLights.UpdateSkyInteraction`, run every frame right after `UpdateSkyCommit`). This covers every case the curves don't: Hell, Core, biome transitions that blend two presets, and the F11 Forced On test.
 - A light counts as lit when its Light component is enabled and its intensity is above 0.
 - When both are lit, one of them gets `HDAdditionalLightData.interactsWithSky = false`:
   - if only one of them has a visible disc (the sun's `diameterOverride > 0`, or the moon's `moonDiscVisible`), that one stays in the sky;
   - otherwise the brighter one stays, and a tie keeps the sun.
 - The light that leaves the sky still lights the world and casts its shadows as before. Only the atmosphere, the sky reflection and the sky ambient stop seeing it.
 - When they aren't both lit, both get `interactsWithSky` back.
 - The value is only written when it changes.

What the rule does in each preset:

| Preset | Sun | Moon | Sky light |
|---|---|---|---|
| Plains, Forest, Desert, Ocean, Snow, Taiga | 4 by day, 0 at night | 0.15 at night, 0 by day | Never both lit, so the rule stays idle |
| Hell | 5, no disc | 5, no disc | Sun (tie). The moon leaves the sky |
| Core | 0.8, no disc | 0.4, New Moon disc | Moon (it has the disc). The sun leaves the sky |
| Caverns, Ice Caverns | 0 | 0 | Neither is lit |

**Side effects:**
 - On the surface, the moon no longer lights 04:00–07:00 or 18:00–20:00. The first version made 04:00 and 20:00 the darkest moments, which the swap at the horizon fixed (see the update above).
 - Hell's sky and sky ambient come from its sun only, and Core's from its New Moon only. Their world lighting doesn't change. If Core's ambient looks too dark or the wrong tint, retune its `moon` or `sky` values in `BASE_Core.json`.

**Not used:**
 - Changing the Physically Based Sky's Update Period. Period 0 is intentional, because it fixes another sky problem in AmbientHandler.
 - Patching HDRP. It would mean embedding the whole package and redoing the patch on every Unity upgrade.

**Status: fixed** as a trigger. The flicker came back with a single lit light, and the root cause turned out to be Graphics Jobs (see *Root Cause: Graphics Jobs* above). The Sky Capture and Sky Tests stay bound until a Client build without Graphics Jobs confirms the fix.

#### Rules
 - Never light the sun and the moon in the sky at the same time. A disc at 0 lux is fine.
 - `CYCLE` suns and moons hand over through the gliding sun light (`AmbientPreset.GlideProgress`, `IsSunLightLit`): never give them curves that overlap or leave a gap, and never crossfade two lit lights.
 - Write both lights (intensities, colours, discs, shadows, and both rotations at the hand-off) together in `AmbientHandler.CommitSky` (`SkyLights.Commit` and `Turn`). Writing them in different ticks leaves frames with both lit or neither.
 - Keep `SkyLights.UpdateSkyInteraction` running every frame. Don't set `interactsWithSky` anywhere else, or the two will fight.
 - A preset that wants two lit lights (like Hell or Core) is allowed. Only one of them lights the sky, so tune the sky's look with the one that stays.

#### If it comes back
1. Check `Player.log`'s `GfxDevice:` line. It should say `kGfxThreadingModeClientWorkerJobs` (Legacy). If it says `SplitJobs`, the mode was changed: see *Root Cause: Graphics Jobs* above, and run the build with `-force-gfx-jobs legacy` to confirm.
2. In a Client build with Debug Mode on, press **F8** during the flicker.
3. In the CSV, check whether `skyHorizonG` and `gpuAmbientG` alternate between two values. Check `sunIntensity`, `moonEnabled` and `moonIntensity` to see whether both lights were lit.
4. Press **F9**. If clouds off makes the glitch stronger, it's the sky's atmosphere again.
5. Press **F11** to Forced Off. If the flicker stops, a path that lights both lights has bypassed `SkyLights.UpdateSkyInteraction`. Look for code that changes a light's intensity, `enabled` or `interactsWithSky` after `SkyLights.UpdateSkyInteraction` runs.

### Sky Capture

`CAPTURE_ENABLED` in `SkyDiagnostics` binds or unbinds it. It's currently bound.

With **Debug Mode** on (Options), press **F8** while the flicker is happening. `SkyDiagnostics` records the sky state HDRP used on each of the next 300 frames, then writes it to `SkyCapture_<date>.csv` in the same folder as `Player.log` (`%USERPROFILE%\AppData\LocalLow\Miraboa Studios\Draconic Revolution\`). The columns:
 - `skyCubemap`: the sky cubemap HDRP lit the frame with. An ID that alternates means HDRP is switching between two sky contexts.
 - `ambientR/G/B`: the CPU ambient probe HDRP set for the frame.
 - `mainLight`: the directional light HDRP treats as the sun.
 - The sun, the moon and the Cloud Layer values that are part of HDRP's sky hash, plus AmbientHandler's tick and whether a biome transition is running.
 - `apvL1/apvL2`: whether the `PROBE_VOLUMES_L1/L2` shader keywords were on. This is a best-effort check, since HDRP sets them through a command buffer.
 - `gpuAmbientR/G/B`: the L0 terms of HDRP's GPU ambient probe (`_AmbientProbeData`), in packed form. This is the probe that lights the screen with APV on. Compare it from frame to frame, not with `ambientR/G/B`.
 - `skyUpR/G/B` and `skyHorizonR/G/B`: the sky reflection (`_SkyTexture`) looking up and at the horizon. The water reflects it.

`SkyProbeCapturePass`, a temporary HDRP Custom Pass, reads the GPU columns with `Resources/Compute/SkyProbeCapture.compute` and reads them back asynchronously. A frame whose readback didn't arrive leaves those cells empty.

Taking a second capture without flicker gives a baseline to compare against.

### Sky Tests

They use the same switch and Debug Mode as the capture. Each key turns one suspect off, so pressing it **while the flicker is visible** shows whether that suspect causes it. Each press logs a `[SkyTest]` line to `Player.log`. Nothing is saved, so a restart resets them all:
 - **F9: Cloud Layer on/off.** Tests the Cloud Layer, including its bake cache, its lighting and its probe.
 - **F10: freeze the cloud wind.** `GlobalWindHandler` stops writing the clouds' scroll speed and orientation, so HDRP's sky hash stays the same between Sky Commits and HDRP stops swapping its sky context every frame. Leaves, foliage and water keep their wind.
 - **F11: moon mode**, cycling Normal → Forced On → Forced Off (`AmbientHandler.debugMoonMode`, used by `SkyLights.SetMoon`). Tests the moon switching on and off.

A capture records which tests were on in its `testClouds`, `testWindFrozen` and `testMoonMode` columns.

## Blinking Menu Stages

**Symptom:** the stage behind the Main Menu blinks, over and over, although its sun and sky never move. Seen in the Editor on 2026-12-29, with the **Windows** profile active, Graphics Jobs in **Legacy** mode and no moon, so it's neither of the two problems above.

**Cause:** the sky of a stage is a copy of the Game scene's, which rebuilds the sky's lighting every frame (**Update Mode: Realtime**, **Update Period** 0). Changing only the Update Mode to **On Changed** in Play mode stopped the blinking. Why some of those rebuilds go wrong inside HDRP, when nothing changes between them, isn't known.

**Fix:** `MenuStageSkybox.StopSkyRebuilds` sets the stage's copy to **On Changed**. The Game scene's profile keeps **Realtime** with period 0, which it needs (see *Sky Updates* in [Voxel_Lighting.md](Voxel_Lighting.md)).

**How to isolate a blink like this:** in Play mode, select the object with the Volume (**Menu Stage Skybox**, under `MenuStage`) and change one override at a time.

## Lens Flare Debug View Errors

Setting **Rendering Debugger → Rendering → Fullscreen Debug Mode** to **LensFlareDataDriven** spams the Console with:

```
Render Graph Execution error
InvalidOperationException: [AddUnsafePass] This API cannot be called when Render Graph records a pass.
```

This is a bug in HDRP 17.6 itself: `LensFlareDataDrivenPass` (in `HDRenderPipeline.PostProcess.cs`) pushes the debug texture while it's still recording its own pass. It isn't caused by the project and doesn't affect the normal lens flare. That debug mode can't be used in this HDRP version, so set it back to **None**.

## Missing Buffer Warnings on Previews

Reimporting shaders, or browsing their materials in the Project window, used to log D3D12 warnings like:

```
d3d12: Vertex Shader "Shader Graphs/Foliage" requires a buffer (SRV) "_VisibleFoliage" at index 0, but none provided. Skipping draw calls to avoid crashing.
```

The game always binds these buffers at runtime: `FoliageRenderer`, `ItemShadowRenderer` and `ChunkAnimatedObjects` draw with their own material copies and call `SetBuffer` on them. But the Editor also draws the bare material assets for Project window and Inspector previews (`AssetPreviewUpdater`, also inside asset import workers like `[Worker2]`) and Shader Graph previews, and those have no buffers. Editing a shared include (like `VoxelLightIntensity.hlsl`) reimports every shader that uses it and regenerates those previews, so the warnings appear in bursts.

`ShaderBufferFallback` (in `Scripts/Editor`, editor only) binds a tiny zeroed global buffer for every StructuredBuffer the game's shaders read. A material's own buffer always wins over a global, so runtime rendering is unchanged. **A shader that reads a new StructuredBuffer must add it to `ShaderBufferFallback`**, with the stride of its runtime buffer, or its previews will log this warning again.
