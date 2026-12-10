# Common Development Problems

Some problems only happen while developing in the Unity Editor and look like engine or rendering bugs, but come from how the Editor is set up. This document lists them, what causes them and how to fix them, so nobody has to investigate them from scratch again.

### Topics

 - Server Profile Active in the Editor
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

### Sky Capture

**Currently unbound:** F8 does nothing, even in Debug Mode. To use it again, set `CAPTURE_ENABLED` to true in `SkyDiagnostics`.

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
