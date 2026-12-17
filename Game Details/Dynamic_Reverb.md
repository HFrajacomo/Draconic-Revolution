# Dynamic Reverb

In a voxel world, any space can be dug, built or flooded at any time, so reverb zones cannot be placed by hand. Instead, a single `AudioReverbZone` sits on the Camera, which is also where `ChunkLoader` parents the AudioListener. Every frame, `DynamicReverb` ([DynamicReverb.cs](../Assets/Scripts/Audio/DynamicReverb.cs)) measures the space around the listener and rewrites the zone's I3DL2 parameters with standard room-acoustics formulas.

The system only measures **size, shape and openness**. Surfaces have no acoustic materials: every block that stops sound shares one average absorption. Settings live in [Resources/Audio/DYNAMIC_REVERB.json](../Assets/Resources/Audio/DYNAMIC_REVERB.json), where every parameter is commented. The system is client only: `AudioLoader` loads the settings and `PlayerPositionHandler.Update` runs it.

Sources with `bypassReverbZones` (2D music, 2D SFX and 2D voice) are not affected. 3D sources (block SFX, player footsteps, 3D voices and 3D music) are.

## The Probe

- **Rays:** `rayCount` rays (64 by default) cover the whole sphere evenly, using a Fibonacci-sphere distribution. Each ray represents the same solid angle, `ΔΩ = 4π / N`. The directions are fixed.
- **Walk:** each ray walks the voxel grid with a voxel DDA (Amanatides & Woo, the same walk as `PlayerRaycast.CastVoxels`). It reads the chunk's `VoxelData` directly and caches the last chunk, so the chunk dictionary is only searched when a ray crosses into another chunk.
- **What stops sound:** solid blocks and solid objects stop a ray (a closed door seals a room). Liquid surfaces also stop it while the listener is out of the liquid. Air, leaves, grass blades and other non-solid voxels let it through. The voxel flags are copied from `BlockEncyclopediaECS` into managed arrays once.
- **Hit:** the ray stores its distance, the plane bin of the face it entered (6 bins: the axis-aligned direction the surface faces), and `cosθ` between the ray and that face.
- **Open:** a ray that travels `maxDistance` blocks, leaves the world vertically, or enters a chunk that isn't loaded escapes into open air.
- **Round-robin:** `raysPerFrame` rays are re-cast each frame, while the metrics are recomputed every frame from the whole buffer. Changes in the world therefore spread in over `rayCount / raysPerFrame` frames, without a separate smoothing system. The first measurement casts the whole sphere at once.
- **Listener inside a solid block** (for example a third-person camera clipping into a wall): no rays are cast and the last reverb stays.

## Room Metrics

Distances are converted to metres with `metersPerBlock`.

| Metric | Formula | Notes |
|---|---|---|
| Volume | `V = Σ ΔΩ·d³ / 3` | Exact for the space visible from the listener |
| Surface | `S = Σ ΔΩ·d² / max(cosθ, minGrazingCosine)` | A grazing ray covers more wall than its solid angle at that distance |
| Openings | `S_open = Σ ΔΩ·maxDistance²` over the open rays | Open air works like an open window: it absorbs everything |
| Mean absorption (per band) | `ᾱ = (S_wall·α_surface + S_open) / S` | Low, mid and high bands use `surfaceAbsorptionLow/Mid/High` |
| Wall planes | `p = min(d·cosθ)` per plane bin | Voxel walls are axis-aligned, so the hits in each bin lie on planes |
| Plane coverage | Solid angle of the hits within `planeTolerance` of the plane | Says how much of the view a wall fills |
| Irregularity | Mean of `min(1, (d·cosθ − p) / p)` over the hits | 0 for a box room, high for a cave |

## Mapping to the AudioReverbZone

`r` is `referenceDistance`, the typical distance between listener and source, and `c` is 343 m/s.

| Parameter | Formula |
|---|---|
| `decayTime` | Eyring: `RT60 = 0.161·V / (−S·ln(1−ᾱ_mid) + 4·m_mid·V)` |
| `decayHFRatio` | `RT60_high / RT60_mid`, where the high band uses `airAbsorptionHigh`. Large spaces lose their highs through the air |
| Late level | Room constant `R = S·ᾱ/(1−ᾱ)`. Diffuse-field level against the direct sound at `r`: `lateDb = 10·log₁₀(16π·r² / R_mid) + lateOffsetDb` |
| Early level | Image source of each wall plane: `E = Σ w·(1−α_mid)·r² / (r² + 4p²)`, where `w = min(1, coverage / fullReflectionSolidAngle)` and the floor is scaled by `groundReflectionScale`. `earlyDb = 10·log₁₀E + earlyOffsetDb` |
| `room` | `max(earlyDb, lateDb)`, the master level |
| `reflections`, `reverb` | `earlyDb` and `lateDb`, each relative to `room` |
| `roomHF`, `roomLF` | `10·log₁₀(R_mid / R_high)` and `10·log₁₀(R_mid / R_low)` |
| `reflectionsDelay` | Energy-weighted mean over the planes of `(√(r² + 4p²) − r) / c` |
| `reverbDelay` | One mean free path, `4V/S / c` |
| `diffusion` | `lerp(minDiffusion, 100, irregularity·irregularityGain)`. Flat-walled rooms flutter, caves are smooth |
| `density` | `lerp(minDensity, 100, V / fullDensityVolume)`. Small rooms sound boxier |

Levels are clamped to the ranges Unity accepts. The late gain stands for the *overall* energy of the tail (as in EAX/EFX), so decay time is not subtracted from it. The zone's distances are set once to `1` and `2`: the zone moves with the listener, so the listener always gets the full effect. A parameter is only sent to the audio engine when it changes by more than a small epsilon.

## Expected Results (default settings)

| Space | Decay | Character |
|---|---|---|
| Open field | about 1.2 s, but at about −35 dB | Only a faint floor reflection |
| Small 3×3×3 room | about 0.7 s | Loud, short and boxy |
| House (7×4×7) | about 1.4 s | Clear room sound |
| Hall (20×10×30) | about 3.8 s | Long tail, about −10 dB |
| Cavern (about 40 m) | about 5.5 s | Long, dark (`decayHFRatio` about 0.5) and fully diffuse |
| Canyon open to the sky | short tail at about −18 dB | Strong side-wall reflections |

Calibration lives in the JSON. `surfaceAbsorptionMid` sets how live the whole world is, `lateOffsetDb` and `earlyOffsetDb` set the loudness of the tail and of the reflections, and `referenceDistance` scales both.

## Performance

The system is allocation-free and runs on the main thread. Its per-frame cost grows with `raysPerFrame × maxDistance`. A ray visits about 1.5 × `maxDistance` cells on average. The worst case is an open field, where the upward rays travel the full distance: about 600 to 1,150 cell reads per frame with the defaults, which is tens of µs. Indoors the rays stop within a few cells. `rayCount` only changes how fast a full refresh is and the O(N) metrics pass. Burst is not used, because chunk voxels are managed arrays and copying them would cost more than the walk itself.

## Future Work

- Sound occlusion and obstruction of 3D sources: low-pass and volume when a wall is between the source and the listener.
- Per-block acoustic materials, for example reflective stone and absorbing snow, dirt or leaves.
- Smoothing of the parameters, and an underwater profile.
