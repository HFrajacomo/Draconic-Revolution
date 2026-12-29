# First-Person Overlay

The local player's first-person meshes (the arms and the first-person attachments: weapons, shields, carried items) are not drawn by the player camera. Two HDRP custom passes draw them, at points of the frame where **Screen Space Reflections can't see them**. Before this, water sometimes showed wavy copies of the first-person weapon.

It is **client rendering only**: no network messages, no Server code.

## Why SSR saw the weapon

HDRP's SSR works only from what is on screen:

1. **Rays are marched through the depth pyramid**, a mip chain of the opaque depth. HDRP compiles SSR with `SSR_TRACE_TOWARDS_EYE` and `SSR_TRACE_BEHIND_OBJECTS` (`ScreenSpaceReflections.compute`), so rays that go back toward the camera are traced too. Water's ripple normals send many rays that way, and they hit the first-person weapon, which sits just in front of the camera.
2. **The colour of a hit comes from the previous frame's colour pyramid.** Any hit on the weapon's pixels, or one that reprojects to where the weapon was last frame, returns the weapon's colour. PBR Accumulation (the scene's SSR mode) then blends several frames, so the copies multiply.

No HDRP setting takes an object out of SSR: a material's "Receive SSR" only decides whether that surface *shows* reflections. The only way is to keep the meshes out of both pyramids.

## How it works

| Step | Injection point | Pass | What it draws |
|---|---|---|---|
| A | `AfterOpaqueAndSky` | `FirstPersonDepthPass` | The meshes' depth (tested against the world), their motion vectors, and the stencil mark (HDRP's `UserBit0`) on the pixels where they're in front of the world |
| B1 | `BeforeTransparent` | `FirstPersonColorPrepPass` | On the marked pixels: the meshes' depth again (once with no depth test, then with LessEqual, which leaves the nearest one), plus black SSAO and SSR textures for the next pass |
| B2 | `BeforeTransparent` | HDRP's `DrawRenderersCustomPass` (made in code) | The meshes' lit colour, forward pass, on the marked pixels |

Why at those points (see the frame order in HDRP's `HDRenderPipeline.RenderGraph.cs`):

- **A comes after the depth pyramid**, so SSR's rays go through the meshes as if they weren't there. **It comes before the transparent depth prepass**, so water's depth still loses to a blade above the surface and wins over a blade under it.
- **B comes after the colour pyramid** (built just before `BeforeTransparent`), so the pyramid holds the world behind the meshes, never the meshes themselves. **It comes before the transparents**, so water is drawn afterwards and covers the parts of a blade under its surface, as it always did.
- **B1 restores the depth** because water's depth prepass ran between A and B: on a submerged blade's pixels, the depth is water's. The stencil mark is what lets B1 write only where the meshes really are in front of the world.
- **SSAO and SSR are replaced with black textures** (no occlusion, no reflection) during B2 because they were computed for the world behind the meshes. The transparent passes bind their own textures again.
- **B2 uses the clustered light lists**, not the tile ones (see [Light lists](#light-lists)).
- **Motion vectors** are written in A, so TAA and motion blur stay right on meshes that move with the camera.

Only the player camera runs the passes (`CustomPassVolume.targetCamera`). The Scene view and other cameras are not affected.

## Light lists

HDRP builds two lists of the lights (torches and every other light except the sun and moon) that reach each part of the screen:

| List | How the screen is split | Which lights it keeps |
|---|---|---|
| Tile (FPTL) | 16x16 pixel tiles | Only those that reach something in the depth buffer |
| Clustered | Bigger tiles, also split by depth from the camera | Those that reach each depth slice, with or without a surface there |

Both are built before step A, so they only know the world **behind** the first-person meshes. With the tile list, a torch in the player's hand was dropped wherever that world was sky or out of the torch's range. Those tiles showed up as dark squares on the weapon, which looked like pixelated shadows.

So B2 must use the clustered list, like the transparents do. `DrawRenderersCustomPass` picks the list from its queue type: opaque queues (`AllOpaque`) use the tiles and every other one uses the clusters. That's why `CreateColorPass` sets `All`, even though the `FP-Viewmodel` layer only has opaque meshes.

The clustered list has a fixed amount of memory for the whole screen, shared with water and the other transparents. A room packed with dozens of torches could fill it and lose some lights.

## Layers

| Layer | Index | What goes there | Drawn by |
|---|---|---|---|
| `FP-Viewmodel` | 14 | **Opaque** first-person meshes: the arms' `SkinnedMeshRenderer` (`CharacterBuilder`) and every renderer of a first-person attachment (`AnimationHandler.BuildAttachments` via `FirstPersonOverlay.SetViewmodelLayer`) | The overlay only. `FirstPersonOverlay` removes it from the player camera's culling mask |
| `FP-Character` | 12 | First-person VFX (`EntityVFXData`), first-person slash trails, the rig's bones | The camera, as usual. These are transparent, and transparent objects never reach SSR's pyramids |

A new opaque first-person mesh must go on `FP-Viewmodel` (`FirstPersonOverlay.SetViewmodelLayer`), or it will be reflected again. A VFX prefab with an **opaque** part would be reflected too: give that part the `FP-Viewmodel` layer.

The death camera (`PlayerDeathHandler`) hides layer 12 through the culling mask, and hides the meshes with `FirstPersonOverlay.SetVisible(false)`.

## Requirement: Lit Shader Mode = Both

B2 uses the opaque materials' **Forward** pass. With `HDRPAsset.asset` Lit Shader Mode set to *Deferred Only*, HDRP strips that pass from builds (`LitShaderPreprocessor`), and the first-person meshes would vanish in a Client build while still showing in the Editor. The asset is set to **Both**. *Both* also keeps the variant with the clustered light list, which *Deferred Only* can strip too. The cameras' Frame Settings still say Deferred, so the world is still rendered deferred. The cost is more shader variants (longer builds, a somewhat bigger build), with no runtime cost.

## Trade-offs

- The first-person meshes get no SSAO, SSGI or contact shadows. On a viewmodel this doesn't show.
- Opaque fog is applied before B, so they get no distance fog. At about 1 m away it was always close to none.

## Cost per frame

A few small draws per frame: two depth draws and one motion vector draw in A, two depth draws and one lit draw in B, for a handful of meshes. Forward lighting of those pixels replaces their deferred lighting. The custom passes also cull a single layer. The difference isn't measurable.

## Files

- `Assets/Scripts/Rendering/FirstPerson/FirstPersonOverlay.cs`: builds the two volumes (owned by `ChunkLoader`, `cl.firstPersonOverlay`), the layer constants and the stencil states
- `Assets/Scripts/Rendering/FirstPerson/FirstPersonDepthPass.cs`: step A
- `Assets/Scripts/Rendering/FirstPerson/FirstPersonColorPrepPass.cs`: step B1
