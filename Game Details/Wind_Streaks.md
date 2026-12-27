# Wind Streaks

Wind streaks are thin, pale lines that sweep past the player with the wind. They show its direction and strength in open air, mostly during gusts. They only appear outside, never in a house, a cave or underwater.

They are **client visuals only**. The wind comes from the World Seed and the time, so it's the same on every client (see `GlobalWindHandler`), and there are no network messages. Each client places its own lines, so two players see the same wind but not the same lines.

They follow the **Particles** option, which is read when entering a world. With it off, `cl.windStreaks` is null.

## Pieces

| Piece | Where | What it does |
|---|---|---|
| `WindStreakRenderer` | `Assets/Scripts/VFX/` | Decides when and where a line starts, and draws all of them. Owned by `ChunkLoader` (`cl.windStreaks`) and ticked in its `LateUpdate` |
| `WindStreak` | `Assets/Scripts/VFX/` | One line: its path and the part of it that is visible |
| `WindStreakSettings` | `Assets/Scripts/VFX/` | Reads the settings and brings bad values back into range |
| `WIND_STREAKS.json` | `Assets/Resources/VFX/` | Every value to tune, each with a comment |
| `GetGustLevel()` | `GlobalWindHandler`, `AmbientHandler` | The gust blowing now, from 0 to 1 |

If the JSON or the material is missing, an error is logged and no lines are drawn.

## When a line starts

Each frame there is a chance of one new line:

`(steadyPerSecond + gustPerSecond * gust) * wind * outside * rain`

- **gust:** `GetGustLevel()`. Gusts last 3 seconds and come every 10 to 15 seconds on average.
- **wind:** 0 at `minWind`, 1 at `fullWind`. Weak wind has no lines.
- **outside:** `DynamicReverb.GetSkyOpenness()` between `enclosedOpenness` and `openOpenness`, the same measurement the wind sound uses. It's 0 in ambiences without a sky and with the head in water. It's sampled every 0.25 s and eased over `fadeSeconds`, and it also multiplies the opacity, so lines fade as the player walks in.
- **rain:** down to `rainFactor` in full rain or snow.

## Where it goes

The middle of the path is placed inside the horizontal view of the camera, between `minDistance` and `maxDistance`. Up to 6 places are tried. A place is refused if any checked point of the path:

- is closer to the camera than `minCameraDistance`,
- has less sky light than `minLight`, or is in a chunk that isn't loaded or lit yet,
- is in a solid voxel or a liquid. Leaves aren't solid, so lines pass through them.

Checked points are less than a block apart, so lines don't cross thin walls. This runs once, when the line starts. A block placed in the way later doesn't stop the line, but hides the part behind it.

## The path

The path is fixed when the line starts: the wind's direction at that moment, bent by a slow wave and sometimes one loop. `WindStreak.Shape` walks along it in small steps, turning by the angle of the wave and the loop at each distance. This gives round loops and equally spaced points.

The visible part is a window that moves along the path. Its head draws the line and its tail erases it. The line lives in the world, so turning the camera doesn't drag it. `FloatingOrigin` moves the paths with `ShiftOrigin`.

## Drawing

- Every line is a ribbon of 32 points that faces the camera. All of them share one mesh, rebuilt each frame and drawn with one `Graphics.RenderMesh`. Nothing is allocated after the start.
- Opacity fades at the tail, at the head, at both ends of the path and near the camera.
- A line thinner than `minPixelWidth` pixels is drawn at that width and more transparent instead, so far lines don't flicker.
- The material is a copy of `ParticleBase` (ParticleLit), like slash trails. Lines get the sun and the average Voxel Light of their path, so they're dim at night and never glow.
- The texture is made in code and is smooth on purpose, unlike the Point filtered textures of the game.

## Tuning

Edit `WIND_STREAKS.json` and enter the world again.

| Problem | Change |
|---|---|
| Hard to see | `opacity`, then `width` |
| Too many or too few in gusts | `gustPerSecond`, `maxStreaks` |
| Too many in normal wind | `steadyPerSecond` |
| Too many or too few loops | `loopChance`, `gustLoopChance` |
| Far lines flicker | `minPixelWidth` |
| Seen under roofs | `minLight` |
| Lines leave a smear behind (TAA) | `width` first. Else set `_ExcludeFromTUAndAA` on the material copy |

The cost grows with the number of lines, which `maxStreaks` limits. The Profiler shows it as `WindStreakRenderer`.
