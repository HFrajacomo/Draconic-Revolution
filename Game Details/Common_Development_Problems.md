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

As an extra protection, the Physically Based Sky in the Game profile is set to **Update Mode: Realtime** with an **Update Period** of 1 second, so HDRP rebuilds the sky's lighting at most once per second instead of dozens of times. Keep it that way (see *Sky Updates* in [Voxel_Lighting.md](Voxel_Lighting.md)).

### How to check

 - Open **File → Build Profiles**. The active profile is marked there, and it should be **Windows**.
 - Or look for `-define:UNITY_SERVER` in `Library/Bee/artifacts/<id>.dag/Assembly-CSharp.rsp`. If it's there, the Editor is compiling as a server.

### Fix

 1. Open **File → Build Profiles**, select **Windows** and click **Switch Profile**. Unity recompiles and reimports, which takes a while.
 2. Always develop and test with the **Windows** profile. Switch to **Windows Server** only to make a Server build, and switch back right after.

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
