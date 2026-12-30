
# World Generation

If you are here, you are probably very curious about Procedural Generation. I don't blame you. This game pretty much started because of my curiosity on this topic. So let's go!

![](../RepoImages/WorldGeneration.png)

## Procedural vs Random Generation
There is a very common misconception about what Procedural Generation actually is. As a programmer, it's common to think that using a simple *Random()* function a lot of times will eventually generate you a very good world in which you can play. That is, indeed, true if you have a lot of free time to generate stuff. And this is what we call 'Random Generation'.

Now, for this generation to become *Procedural*, you need to be able to regenerate the same data everytime, given an initial condition. A *seed* is a common term for defining a Key value that serves as a global Randomness controller. You can replicate an entire world if you just happen to know its seed.

**In short, every world has a seed value**!

Now that we have the World Seed, we can start doing actual Procedural Generation. But what are we generating? **We are generating the Heightmaps!** Whenever we use our *Random()* function to generate something, we are generating the height of a certain column of blocks. You can see that it's pretty easy to generate a terribly chaotic terrain with that. A column of blocks can generate at height 0, while the one just by it's side can be at height 255. How do we balance it to generate a smoothly transitioned terrain?

The answer to this question is...

## Perlin Noise

![](../RepoImages/Perlin.png)

This right here is the visual representation of a 2-dimensional Perlin Noise function. Pretty neat, right? But what does it do?

Perlin Noise is a considerably fast and smooth noise function, very suitable to the task of generating heightmaps. Imagine that we are sampling a pixel in that image everytime we call our custom *Random()* function. If the pixel we picked is darker, its value is closer to height 0. If it's brighter, then its closer to height 255. All we have to do now, is to use the Chunk coordinates and World Seed in our custom *Random()* function to offset the Perlin Noise just enough to get an interesting heightmap curve.

## Noise Maps
Okay, we have procedurally generated numbers now. What is next? 
**Noise Maps**, of course!

We can consistently generate noise fields to generate and mix different terrain traits!
We have a total of 12 Noise Maps:

 1. Base Map (base height)
 2. Erosion Map
 3. Peaks Map (Peaks and Valleys + Ridges)
 4. Temperature Map
 5. Humidity Map
 6. Patch Map
 7. Cave Map
 8. Cave Mask Map
 9. Blend Map
 10. Warp Map
 11. Rock Map
 12. River Map (widths, depths and meanders of the rivers)

### The Surface
Basic Perlin noise makes terrain out of round blobs. To get wild, Tectonic-like terrain, the Surface is built by `TerrainShape` out of 4 ideas:

 1. **Better noise:** `TerrainNoise` uses Perlin noise with 16 gradient directions (instead of 4 diagonals, which leave a 45° bias) and real **fBm**: 3 to 5 octaves, each with double the frequency and half the weight of the previous one. Every octave is also rotated and shifted, so octaves never line up on the same grid.
 2. **Domain warping:** before sampling, positions are moved by a smooth noise offset from the **Warp** Map. A large, slow warp (~220 blocks) bends coastlines, erosion and climate, and a small one (~36 blocks) bends ridges and valleys. Nothing ends up circular anymore. The warp is kept slower than the position changes, so it never folds the terrain.
 3. **Peaks and Valleys + Ridges:** the Peaks Map is folded with `1 - |3|w| - 2|`, turning blobs into long bands: valleys follow the lines where the noise crosses zero, and peak bands run next to them. The folded value is then reshaped with `1 - (1 - |pv|)^sharpness`, which widens the flat peaks and valley floors so they are common, while keeping the slope between them bounded. On top of those bands, **ridged noise** draws continuous mountain crests.

	**Slopes depend on Erosion:** the sharpness comes from a spline of Erosion, so hillsides are gradual up to medium Erosion and get steeper towards alpine terrain. Mountains blend between a wide ridge field (gentle slopes) and a narrow one (steep slopes), also by an Erosion spline: foothill ranges are broad, and alpine ranges are sharp.
 4. **Nested splines:** the final height is a sum of splines:
	- **Base** sets the base height: ocean floor, coast (around -0.3) and inland. Past a narrow coastal shelf the ocean drops fast, so most of it is deep water. Flat and steep segments of its spline add landforms along the Base contours: an undersea ridge, wide beaches, inland plains ending in an escarpment, and upland and high plateaus.
	- **Hills and valleys** come from a Peaks and Valleys spline that is itself chosen by **Erosion**. Every Erosion key has its own spline, and the result blends the 2 around the Erosion value. Each erosion range has its own landform: gentle plains, benched hills, terraced hills, mesas, deep valleys, canyons and alpine peaks. Valleys that dig below sea level flood into long lakes and inlets.
	- **Mountains** are ridged crests whose height is a spline of Erosion. They only grow inland, on peak bands.
	- A little **detail** noise, stronger on rugged land.

Erosion goes from flat (-1) to rugged (1). Sea level is 60 (`seaLevel` in the Surface profile). Heights above 225 are smoothly compressed towards 250 (`softCap` and `maxHeight`), so mountain tops never become flat plateaus and trees still fit in the chunk.

All the frequencies, amplitudes and spline knots live in the layer's generation profile (see *Data-Driven Generation*), so the terrain can be tuned without touching the generation code.

### The Hell and the Core
Hell and Core use the same noise tools, with their own warps:

- **Hell** keeps its original floor and ceiling splines, erosion multiplier and Deep Cliffs (open floors). Its floor relief now comes from tightly packed, strongly warped ridged noise with a fine jagged layer on top, instead of round bumps, and the ceiling has long ridges hanging from it.
- **Core** keeps its original top and bottom splines and the erosion pits. Its shapes are warped and ridges hang from its bottom.

### The Biomes
To figure out what biome should be placed in what given chunk, 5 values are sampled at the chunk center: **Base, Erosion, Peaks and Valleys, Temperature** and **Humidity**, all from -1 to 1. Surface, Hell and Core biomes read the exact same Base, Erosion and Peaks and Valleys values (from `TerrainShape`) that their terrain is built with, so biomes always match the terrain. Temperature and Humidity are sampled at the warped position (when the profile's `climate.followTerrainWarp` is on), so climate regions bend along with the land. The Underground has no terrain shape, so its Erosion and Peaks and Valleys come from 2-octave Perlin noise (`biomeValues` in its profile). With `biomeValues.followSurface` (on by default), its Base, Temperature and Humidity are the exact values the Surface above picks its biome from (`WorldGenerator.BiomeValues`), so cave biomes follow the surface biomes: Ice Caves under the snowy biomes, Basalt Caves under hot land and seas, Submerged Caves under the Ocean. Its own Erosion and Peaks and Valleys then split the area under each surface biome into shares, so not every snowy area has Ice Caves under it. Without the flag, its Base is its own noise and its climate uses its own `climate` settings at the unwarped position.

The biome is picked with **multi-noise climate boxes**: every biome profile lists one or more boxes, each a `[min, max)` range on each of the 5 values plus a `priority` (a range ending at 1 includes 1).

 1. Among the boxes of the chunk's layer that contain the 5 values, the one with the highest priority wins. On ties, the biome that comes first in `BIOME_LIST` wins.
 2. If no box contains them, the biome with the nearest box wins.

Priorities make it easy to lay biomes over each other. On the Surface, the seas, Plains and Snowy Plains have priority 0, forests (hilly land) 1, Taiga, Desert and Savannah (climates) 2, and the Highlands (mountains) 3. Beaches and flooded valleys belong to the oceans at priority 4, so land biomes don't spread into the water. The Badlands (hot Highlands) also have priority 4, to win over the Grassy Highlands, and never overlap the boxes of the oceans. Together the boxes cover every value, so no chunk falls back to the nearest one. The boxes of the other layers reproduce the old Base/Erosion and Temperature/Humidity tables.

**Plateaus:** a Surface biome can flatten its peaks into a flat bed (`plateau`, like the mesas of the Badlands), with `SurfacePlateau`. Heights up to `height - ease` are kept, the next `2*ease` blocks are squeezed into the last `ease` blocks with a slope that eases from 1 to 0, and anything higher is exactly `height`. The eased height of the 4 nearest chunk centers is blended bilinearly, so the plateau ramps into the biomes around it over about a chunk, and neighbor chunks always agree. It shapes the terrain height itself, before decoration, outcrops and caves, and the predicted height maps and the ground of the outcrops use it too, so nothing floats over the old peaks.

### The Caves
To dig out caves, lots of techniques were planned: **simple 3D perlin subtraction, Topology Analysis State Machine Cluster™** (TASMC, which was discarded, but deserved a Game Detail document of its own!) **and Conditional Noise Slices**. None of them achieved the desired result.

Caves are dug by two systems with distinct names:
- **NoiseCaves**: every voxel decides on its own from 3D noise whether it is air. They dig the caves of the Surface, Underground and Hell.
- **PerlinWormCaves**: tunnels that follow a path steered by noise and are carved along it, on top of the NoiseCaves. They have a start, an end, branches and rooms, and the Cave Entrances lead from the Surface ground into the Underground.

#### NoiseCaves
The NoiseCaves use the **Cave** and **Cave Mask** maps, which are the only noise maps sampled in 3D. The `GenerateNoiseCavesJob` digs them, with the settings of the `noiseCaves` section of each layer's generation profile.

The old caves kept the voxels where a single noise was inside a narrow band. The voxels close to one value of a noise form a thin, curved shell, so those caves were sheets and crevices instead of tunnels, and the cave mask cut them with flat faces. NoiseCaves are made of **carvers** instead, and a voxel is dug when any carver says so:

 1. **Cheese** (chambers): an fBm of 3D noise, with every octave rotated around the Y axis (`CaveNoise.Fbm3D`) and spread back to a roughly uniform -1 to 1. Voxels above a threshold are dug. The threshold is a spline of the height, so chambers can be common deep down and rare near the top. A `yStep` higher than the `step` makes chambers wider than they are tall.
 2. **Spaghetti** (tubes): two independent 3D noises, `a` and `b`. Each one is 0 on a curved sheet, and two sheets meet along a curve, so the voxels where `sqrt(a² + b²)` is below a width form a round tube. `b` reads the Cave Mask table on a rotated grid, so the two noises never share axes. A third noise changes the width along the tube. A layer has up to 4 spaghetti carvers, like wide tunnels and thin noodles. A tube reaches about `width / step` blocks from its center sideways, and `width / yStep` blocks up and down.

Every carver is scaled by a **weight** from 0 to 1, which is the product of:
- **The cave region**: the Cave Mask noise, spread to a roughly uniform 0 to 1, goes through a `smoothstep` from the region's `threshold` to `threshold + fade`. Each carver has a `regionInfluence`, so tunnels can run between the regions while chambers stay inside them.
- **depthFade**: a spline of the blocks below the top of the column (the ground on the Surface and in Hell, the top of the layer in the Underground). On the Surface, it narrows the tubes near the ground, so only the widest ones break through and become cave entrances.
- **heightFade**: a spline of the height, so caves fade out above the bottom of the layer instead of ending on a flat floor.

A lower weight makes the tubes narrower and raises the cheese threshold towards 1, and at 0 nothing is dug. So caves taper out at the edge of the regions instead of ending in flat cuts.

**Speed:** the noises change much slower than a block, so they are sampled on a lattice of 4×4×4 voxels and interpolated, like the rock deposits. Only the comparisons run per voxel, so the walls stay sharp. Each job index is a slab of 4 X columns, and it only samples the rows between the lowest voxel that can be dug and the highest top of its columns. A chunk samples about ten times less noise than the old caves, which sampled every voxel, and the splines are evaluated once per height and depth in each slab instead of once per voxel. Since the noises are interpolated every 4 blocks, every `step` must stay below about 0.05.

**Safety:** caves never dig into, right below or next to (inside the chunk) the voxels of `keepAwayFrom`, so seas, oases and lava lakes don't drain into them. With `updateHeightMap`, the height map is recalculated after digging, so structures spawn on the real ground. Everything only depends on world coordinates and the seed, so tunnels continue across chunk borders, whatever order the chunks are generated in.

**Where:** on the Surface the NoiseCaves are dug after decoration and outcrops, and in Hell after decoration. The Underground has no terrain shape: the `GenerateUndergroundChunkJob` fills it with stone, the NoiseCaves are dug through it, and its biomes then decorate it (like the fluids of the Submerged Caves). The snow and ice of the Ice Caves come from their Cave Decoration (see below).

#### PerlinWormCaves
NoiseCaves are decided voxel by voxel, so they can't make a cave with a start and an end, a branch, a room or a passage that is sure to connect. PerlinWormCaves are **worms**: paths that wander through the ground, each leaving a chain of ellipsoids that are then dug out. Every type is an entry of `Generation/PERLIN_WORM_CAVES.json`, and the biome profiles set how often each one spawns (`perlinWormCaves`). The current types are:
- `CAVE_ENTRANCES` (Surface): starts on dry ground, dives in at an angle, and then levels out deep down. It may continue into the Underground (`canDescend`), so some entrances lead to the cave biomes.
- `WINDING_PASSAGES` (Underground): starts anywhere in the layer, and branches into a network that ends in rooms.

**Sites** (`PerlinWormSite`): every type splits its start layer into its own grid of cells (`cellSize`), and every cell rolls how many worms it has (`count`). The position, yaw and length of a worm are hashes of the world seed, the type, the cell and the worm. The worm only exists if it passes the chance of the biome **at its start**. `GROUND` worms start on the top voxel of the ground predicted by the terrain sampler (the one the outcrops use), and are dropped at or below the sea, so entrances never start underwater. `VOLUME` worms start at a height in `startHeight`. Nothing depends on generated voxels, so a worm is the same whatever order the chunks are generated in.

**Paths** (`SimulatePerlinWormsJob`): a worm walks in steps of half its radius. At every step:
- Its **yaw** turns by `turn` degrees per block, times 1D Perlin noise read along the path (`turnStep` is its frequency). Its **pitch** turns the same way (`pitchTurn`), is pulled back towards horizontal (`pitchDamping`), and never passes `maxPitch`.
- Past the **soft bounds** (`bounds`), the pitch is steered back towards them. For `GROUND` types they are relative to the start height, and for `VOLUME` types they are heights in the start layer. `GROUND` worms first hold a fixed slope (`dive`).
- The **hard bounds** are the layers the type may dig: its own, plus the one below with `canDescend`. Every ellipsoid is kept inside them, so a worm is never cut flat at the border of a layer it can't reach.
- The **radius** follows another noise between `radius` [min, max], and narrows over the last `taper` blocks. `VOLUME` worms also narrow at their start, and `GROUND` worms keep a full mouth.
- **Branches** (`branches` [min, max]) split off between 20% and 80% of the path, turned 45° to 120° away. They are `branchLengthScale` times as long as what is left of their parent and `branchRadiusScale` times as wide, and branch again up to `branchDepth` levels.
- **Rooms** are single big ellipsoids (`rooms`): with `endChance` at the end of each path, and with `junctionChance` where a branch splits off. They have their own radius, `yScale` and `floor`.

**Shape:** every ellipsoid reaches `radius` sideways, `radius * yScale` up, and `radius * yScale * floor` down, so a `floor` below 1 flattens the bottom of the tunnels into walkable floors. `roughness` bumps the radius with noise, which roughens the walls.

**Speed:** worms are drawn once per cell, not per chunk. The `WorldGenerator` keeps the drawn cells in an LRU cache (`Constants.SERVER_PERLIN_WORM_CACHE_CELLS`) keyed by type and cell. Before every terrain round, the cells that the round's chunks need and that aren't cached yet are drawn together in one job. A path never ends farther from its start than its length, so the loader computes how far each type can reach (`maxReach`) and a chunk only looks at the cells in that range. That reach can be at most 4 cells. A chunk then gathers the ellipsoids whose boxes touch it, after testing the box of each worm, and the `CarvePerlinWormCavesJob` digs them. It runs one X column per index, and finds the part of each column inside each ellipsoid directly, with one square root and one noise sample, without testing voxels one by one. Chunks that no worm reaches don't schedule it.

**Safety:** like the NoiseCaves, worms never dig bedrock, nor into, right below or next to (inside the chunk) the voxels of their type's `keepAwayFrom` (`CaveCarving`), so the Cave Entrances never drain a sea or an oasis. The height map follows the worms when the layer's `noiseCaves.updateHeightMap` is on. Ellipsoids use global heights (`layer * 256 + height`), so a worm that crosses from the Surface into the Underground is dug by the chunks of both layers, without a seam.

**Where:** on the Surface after the NoiseCaves, in the Underground after the NoiseCaves and before decoration (so the cave biomes decorate, flood and seal the worms like any other cave), and in Hell after the NoiseCaves (Hell has no types yet).

#### Cave Decoration
Biomes can cover the floors, walls and ceilings of their caves with the rules of their `caveDecoration` (`CAVE_COVER` rules). The normal decoration can't do it: on the Surface it runs before the caves are dug, and a `REPLACE` rule with `exposedOnly` only looks up and down, so it never reaches the walls. The `DecorateCavesJob` runs once, **after both cave systems**, so it sees their final shape: a worm that crosses a cheese chamber is covered the same way as the chamber, and nothing is covered twice.

A voxel listed in a rule's `replace` becomes its `block` when it touches **cave air** on one of the rule's `faces`, inside its `patch`:
- `FLOOR`: cave air above it, within `depth` voxels (1 to 4) through solid voxels, so floors can get a thick layer.
- `CEILING`: the same, below it.
- `WALL`: cave air on one of its 4 sides. Walls are one voxel deep.

The first matching rule of the column's biome wins, like `REPLACE` rules, and biome borders blend like the rest of the decoration. On the Surface, cave air is air below the top voxel of its column: shafts and skylights open to the sky aren't covered, so cave entrances keep their natural ground and the cover starts where the cave gets a roof. In the other layers, all air is cave air. Fluids are never cave air, so the flooded passages of the Submerged Caves stay bare.

The snowy Surface biomes (Snowy Plains, Snowy Forest and Snowy Highlands) and the Ice Caves cover about a third of their cave faces with snow and ice patches, so Stone stays the main voxel of the caves.

**Where:** Surface: after the PerlinWormCaves, before the rock deposits (so deposits only replace the stone the cover left). Underground: after decoration, so after the fluid fills. Hell: after the PerlinWormCaves. Chunks whose biomes have no cave rules don't schedule the job.

**Limit:** a wall only sees the air inside its own chunk, like the cave `keepAwayFrom` checks. Where a wall lies flat against a chunk border, its air is in the neighbour chunk, so a small spot of it can stay bare. Walls that cross a border at an angle are covered normally. Only solid voxels are swapped for solid voxels, so the result doesn't depend on timing and the height map doesn't change.

### The Structures
Structures don't use a noise map. Where they go is decided by a hash of the world seed and the chunk position (see *Generating Structures*), so neighboring chunks get unrelated placements. The **Patch** Map is used by the biome decoration rules instead.

### Biome Borders
Biomes are assigned per chunk, so their borders would be straight lines following the chunk grid. The **Blend** Map hides that grid (see `BiomeBlend`):

 1. **Warp:** before deciding which biome a block column belongs to, its position is moved by a smooth, low frequency offset of up to half a chunk (8 blocks). Borders become wide curves that wander into both biomes. The offset changes slower than the position, so the warp never folds into thin slivers or small islands.
 2. **Membership:** the warped point weights the biomes of the 4 nearest chunk centers by how close it is to each, and takes the strongest one. Where only 2 biomes meet, the border is the (warped) chunk edge, but where 3 or 4 biomes meet, the corners become rounded instead of square.

Only the 3x3 chunks around a column are ever looked at, and the result only depends on world coordinates, the seed and the chunk biomes, so neighbor chunks always agree no matter which one is generated first.

## Spline Interpolation
In order to make the terrain more interesting and have more variation and more *controlled* variation, spline interpolation was chosen to modify the Noise Maps. So now, every Noise Field has a Spline Interpolated function that defines how the values are spread in the Field, basically shaping the Noise Map to have whatever distribution we want.

![](../RepoImages/SplineInterpolation.png)

## Octaves and Sigmoid Approximation Transformation
Sampling multiple Noise Maps that apply different traits to a terrain can generate interesting terrain. But having multiple different samplings from the same map can add even more detail. These additional samplings are called ***Octaves***.
The Surface, Hell and Core terrain use fBm (see *The Surface*): 3 to 5 rotated octaves, each with half the weight of the previous one. The cheese chambers of the NoiseCaves use a 3D fBm (see *NoiseCaves*). The climate maps still use the base sampling and one octave.

Since we use the weighted mean of the samples, the Random() function's distribution goes from Uniform to Normal. To transform the octave sum result back to a Uniform distribution, we use Sigmoid Approximation, which is the computationally fastest and closest we can get to a Normal transformation. More octaves give a narrower bell, so every fBm map has its own sigmoid gain (`spread`) in its generation profile.

## Bilinear Interpolation

Great! Now we have Procedural terrain being generated given the Seed and chunk coordinates. We probably won't trip into any trouble, will we? **Wrong!**

 1. Sampling all block columns using Perlin Noise can be very slow
 2. If you want to generate a more chaotic biome, the results may be dissapointing. Extremely non-smooth terrain is a big no no.

How do we fix these problems though? With the power of Mathematics! More specifically, **Billinear Interpolation**! 

![](../RepoImages/Bilinear.png) 

In short, billinear interpolation is like 'filling in-between' of 4 pivot points set in a 2D plane. 
To make our code faster, we don't need to sample 16x16 block columns for every chunk. We can sample only 4x4 of them, evenly spaced, and use Billinear Interpolation to fill in the blanks around them.
Since we are 'filling in the holes' based on our pivot points (that were sampled using the Perlin Noise), we get a very smooth terrain, with no 'flying blocks'.

## Multi-Layer Terrain

Now that we have a very smooth terrain, you probably wanna know how we managed to work with different blocks in their generation, right? Of course you do!

When we are generating a chunk, every biome has a set of layers that it needs. A Plains biome has a low altitude grass layer, that is immediately followed by a Dirt layer 1 block below it. After that, there's a Stone Layer 5 blocks below the Grass layer.... and so on.

So the first step is to generate the terrain using only the layer's `fill` block (stone), its `fluid` and air.

After it has been done, the `DecorateChunkJob` runs the biome's **decoration rules**, in the order they are written in the biome profile:

|Rule|What it does|
|--|--|
|`LAYERS`|Replaces the top voxels of a column with a stack of blocks (like Grass 1 + Dirt 4). Only the first matching `LAYERS` or `LAYERS_RANDOM` rule applies|
|`LAYERS_RANDOM`|Same as `LAYERS`, but every voxel of a layer picks its block from a weighted list (like Dirt 70% / Gravel 30%) with the **Patch** noise. The noise is first turned into an even roll through its measured distribution (`PatchNoiseDistribution`), so the chances are the real shares of the voxels|
|`CEILING_LAYERS`|Same as `LAYERS`, from the bottom of the ceiling up (Hell only)|
|`SEA_SURFACE`|Places a block at sea level over submerged columns (like ice over cold oceans)|
|`REPLACE`|Swaps some voxels of the column for another one (like stone into basalt). The first matching rule wins. `maxDepth` limits it to the voxels near the top of the column|
|`FLUID_FILL`|Fills the chunk with a fluid up to a level, from the floor or in all air (lava lakes, submerged caves). An `ALL_AIR` fill can have a `barrier` that seals the neighbouring chunks without the fluid (see *Fluid Barriers*)|
|`FLUID_RIM`|Turns the voxels near the layer's fluid into a block (basalt around lava). Hell only, runs last, and a biome has at most one (see *Fluid Rims*)|
|`FLUID_BARRIER`|Walls the biome's chunks off from the layer's fluid of neighbouring chunks with a block (basalt walls around the Deep Cliff chasms). A biome has at most one (see *Fluid Barriers*)|

Any rule can be limited to the parts where the **Patch** noise is inside a range (`patch`), which makes patches of stone on highlands or basalt in caves. `LAYERS` and `LAYERS_RANDOM` can also be limited to columns above or below the sea, or to high ground at or above a height (`where`).

Column rules use each column's own blended biome (see *Biome Borders*), so the whole layer stack changes together: when a desert reaches into a plains chunk, both its sand and the sandstone below it come along. That's what smooths out the biome transitions on the Surface and in Hell. `FLUID_FILL` is still decided by the chunk's own biome, so lava lakes don't get walls where a column without lava meets them.

### Fluid Rims

A `FLUID_RIM` rule turns its `replace` voxels into its `block` near the lava, using the rule of the column's blended biome. A lava column reaches the voxels from `below` blocks under its floor up to `above` blocks over the lava surface, within `width` blocks horizontally. That covers the shore, the walls under steep shores and the lakebed. `width` is a `[min, max]` range (1 to `HellRim.MAX_WIDTH`, 4): voxels within `min` are always rim, and the others pick their reach in the range with the **Patch** noise (`patchStep`, `patchYStep`), which frays the edge.

The lava a rim follows is often in a neighbouring chunk. Whether a column holds lava only depends on the biome of the chunk that owns it (the level of its `FLUID_FILL`, whose rule is kept per biome in `BiomeLoader.fluidRules`) and on the column's height. So when a biome of the 3x3 chunks around a Hell chunk has a rim and another one fills lava (`WorldGenerator.HasFluidRim`), the `GenerateHellChunkJob` also builds a **rim height map**: the heights of a band of `HellRim.PAD` (4) columns around the chunk. It uses the same world-aligned pivots as the neighbouring chunks, and only samples the 24 outer ones. The pivots are whole heights and the interpolation weights are multiples of 1/16, so the interpolated heights are exact and match the height maps of those chunks. Rims therefore have no seams at chunk borders. Rims ignore `FLUID_FILL` rules with `onlyAtBorders`, since whether a neighbour fills its fluid would then depend on chunks this one doesn't know.

For each column, the `DecorateChunkJob` records the distance to the nearest lava column at each height. It only covers the heights up to the column's own ground, because the voxels above it are lava or air. So open lava costs a few voxels per neighbour, and only the walls of shores have long spans. The reach noise is only sampled between `min` and `max`. Chunks without rims around them skip all of this.

### Fluid Barriers

An `ALL_AIR` fill floods every air voxel up to its level, and the Underground's NoiseCaves cross chunk borders freely. Without anything else, every tunnel that runs from a Submerged Caves chunk into a dry chunk would end in a flat, vertical wall of water on the chunk line. Water doesn't flow during generation, so the wall would stay.

Real flooded caves (sumps) only hold their water because rock closes them off below their surface. A fill with a `barrier` copies that: **the neighbouring chunks seal themselves**. When a side neighbour's biome fills the layer's fluid higher than a chunk does (its fill rule is found through `BiomeLoader.fluidRules`), the `DecorateChunkJob` of that chunk turns the air of its columns near the border into the `barrier` block (limestone around the Submerged Caves), from above its own fluid level up to the neighbour's level. The flooded side keeps its flat surface, and the water always meets rock. Above the level, tunnels stay open, so the water surface can be seen where a tunnel crosses it. Digging through a barrier lets the water out through the liquid simulation, like a real breach.

`barrierWidth` is a `[min, max]` range (1 to 16) measured from the border. Voxels closer than `min` are always sealed, and the others pick their width in the range with the **Patch** noise (`patchStep`, `patchYStep`), so the barrier is an uneven rock wall instead of a plane on the chunk grid. The border column is 0.5 blocks away, so it is always sealed. Only side neighbours count: water only meets another chunk across a face, so a chunk diagonal to a flooded one is sealed by the two chunks between them. Every chunk only changes its own voxels, and only from world coordinates and the 3x3 biomes, so no chunk needs another one's tunnels and the generation order doesn't matter. Only the first fill of the layer's fluid can have a barrier (the one `fluidRules` picks). It must be an `ALL_AIR` fill without `onlyAtBorders`, since neighbours couldn't otherwise tell whether the fill happens.

A barrier can also come from the dry side: a biome with a `FLUID_BARRIER` rule (`block`, `barrierWidth`, `patchStep`, `patchYStep`) walls its own chunks off from every side neighbour that fills the layer's fluid higher, whatever that fill's mode is. Deep Cliff uses it: its chasms reach the bedrock, and the Lava Ocean around them fills lava `FROM_FLOOR` up to Y 136 in columns that are already deep at the chunk border. Without it, every border would show a lava wall as tall as the chasm. With it, the chasm's edges become a lumpy basalt wall from the bottom up to the lava surface, and stay open above it. A chunk's own `FLUID_BARRIER` wins over the neighbour fill's `barrier`, so only the biomes that ask for it get walls of their own look (the Highlands next to the same lava get none). The wall doesn't raise the height map, so the Hell caves, which dig down from it, never cut through it.

Then, the floor under the fluid is covered with the profile's `fluidFloor` (sand and clay patches on the Surface), or with the riverbed of the column's biome under rivers (see *Rivers*). Columns under a river count as below the sea for the `where` of the column rules, so riverbanks don't get grass under the water, but `SEA_SURFACE` rules only cover columns under the sea.

Structures that sit on the surface (like trees) only spawn in columns that have their chunk's biome, so a forest's trees don't grow on sand that a desert pushed into it.

After that, rock outcrops rise over the Surface, and then caves are dug out.

### Rivers
Rivers start above the sea and run downhill to it, carved into the terrain so their water never spills. Where they stall in a basin, the basin can fill into a lake that the river leaves from its spill point, and biomes can also start standalone lakes (see **Lakes** below). Every type is an entry of `Generation/RIVERS.json`, and the biome profiles set how often each one starts there and how its rivers look (`rivers`). There is one type now, `SURFACE_RIVERS`. The data is layer-generic, so lava rivers in Hell can come later, but only Surface types load for now.

**Sources** (`RiverSite`): like the PerlinWormCaves, every type splits its layer into its own grid of cells (`cellSize`), and every cell rolls how many sources it has (`count`). Position, heading and length are hashes of the world seed, the type, the cell and the source. A source only exists if it passes the `chance` of the biome **at the source**, and its ground (predicted with the plateaus, like the outcrops read it) is `sourceHeight` blocks above the sea. A source first rolls the biome's `lakeChance`, which makes it a **standalone lake** instead (see **Lakes**). Sources whose ground is at least `mountain.minGround` above the sea roll the biome's `springChance` and `gorgeChance` instead, and may become **mountain sources**:
- **Spring:** the water starts `mountain.depth` blocks inside the mountain, in a flooded chamber (`chamberRadius`), and flows out through a closed tunnel with an arch of air over the water (`headroom`) and at least `roof` voxels of rock above it. Where the rock gets thinner, the ceiling gets lower, and where the mountain over the middle of the path is no more than `roof + 2` over the water, the tunnel comes out into a normal river through a **cave mouth** in the mountainside. Over the last `mouthLength` blocks the vault flares like a cave mouth: it gets up to twice its headroom where the rock allows, the rock over it thins from `roof` to `mouthRoof`, and its ceiling and the edge of the mouth move in and out by `mouthJitter` blocks of noise, so it breaks out of the hillside unevenly. The banks of the open river never cut the land whose nearest water is the tunnel, so the hillside around and over the tunnel stays, and the valley ends in a cliff with the mouth in it. Inside the tunnel, columns with thinner rock over them get a lower ceiling instead of breaking through, so a tunnel never opens single columns to the sky. The water keeps its height through the tunnel (falls never happen inside one), so it leaves the mountain high on its side, and usually falls down from the mouth (see **Waterfalls**).
- **Gorge:** the water starts `mountain.depth` blocks under the top, so the river cuts an open canyon. Its walls rise `gorge.wallSlope` per block where the canyon is deep, and ease into the biome's `bankSlope` as it gets shallower.

**Paths** (`SimulateRiverPathsJob`): a river walks in steps of `step` blocks over the terrain sampler, without plateaus. At every node it tests `candidates` headings within `maxTurn` of its heading, `lookahead` blocks ahead, and takes the lowest score: the terrain height there, plus `momentum` for turning, minus 1D river noise for turning to its side (`meanderTurn`, `meanderStep`). The first heading looks around the whole source, so rivers leave downhill. A path ends `mouthExtension` nodes after it reaches the sea, when its length runs out, or when the terrain ahead keeps rising more than `maxClimb` above the lowest ground it passed (a dead end). Before that, a river that stalls in a basin may fill it into a lake (see **Lakes**). With `mustReachSea`, every river flows into the sea, a lake or another river: a path that ends before the sea and joins no other river (see **Confluences**) is cut back to its last lake, which then has no outlet, or dropped when it filled none. The walk itself never cuts a path, it only tells whether it reached the sea, since a dead end may still flow into another river first.

**Shape** (`ShapeRiversJob`): every node gets the shape of the biomes of the 4 chunk centers around it, weighted bilinearly (like the plateaus), so widths and depths ease across biome borders. Every field of a biome's `shape` overrides the type's own, and fields left out keep it (`BiomeLoader.BuildRivers`). The river noise picks the width between `width` [min, max], `widthByErosion` scales it (wider on flat land), `widthGrowth` widens it downstream, the river starts at `sourceWidth` of it and widens to the full width over `sourceTaper` blocks, and the max width caps it. Wider parts are deeper (`depth`), and `depthNoise` makes the bed uneven along the river. Across the channel, the water is `depth·(1 − ratio^p)` deep at a share `ratio` of the half width from the middle, with `p` from 2 (a round bowl, `bedFlatness` 0) to 16 (`bedFlatness` 1), so the bed stays flat and only rises to 1 deep at the edges. Normal sources start near their ground: the first nodes whose water would sit more than `sourceSink` deeper than 2 blocks under their ground (on a slope the river has to cut into, or where a wide channel covers lower ground) are left out, and the river is shaped again from the first node that fits, so it never starts in a pit.

**Surface:** the height of the top water voxel of each node is set in 3 passes:
- **Cap:** 2 blocks under the lowest terrain pivot under the node's channel and its rim (the pivots of `GenerateSurfaceChunkJob`). Generated columns interpolate their 4 pivots, so they are never lower than the lowest one, and the banks always rise **at least 2 voxels** over the water. The second voxel is spare: the liquid simulation can raise the flow at a curved step by one voxel when a block update reaches it, and the banks still hold it. Ocean pivots count as one block over the sea, and a river never goes below the sea level, so rivers end level with the sea. Every river also stays under the easing of every plateau (`RiverTypeData.maxSurface`), since plateaus only lower the ground above it, so the paths can ignore them.
- **From the mouth up:** a node is at most `maxDrop` per block above the next one (at most 0.25), so rivers start cutting into gentle slopes early instead of stepping down fast. Where that would cut a trench into a steep slope, the node becomes a **waterfall** instead and keeps its water near its own ground (see **Waterfalls**).
- **From the source down:** a node is never above the one before it, so rivers only flow downhill. Mountain sources start `mountain.depth` under their ground.

Lakes split a river into **reaches**, and these passes run per reach, from the last one up: a reach ends level with the lake it flows into (or the sea) instead of the sea, and the reach leaving a lake starts at most at the lake's level (see **Lakes**).

**Waterfalls:** where the ground drops steeply, the water falls from one node to the next instead of trenching into the slope.
- **Selection** (`ShapeRiversJob.LimitDrops`): the cap pass also keeps, per node, the cap over the boxes of the node and the one before it (`capUp`) and over its own box only (`own`). Going from the mouth up, a node becomes a fall (`RiverNode.FALL`, for the segment to the next node) when its `capUp` is at least the shape's `fallHeight` over the next node's surface, and the ground drops at least `fallSlope` per block between their own caps. Its surface is then its `capUp` instead of the `maxDrop` limit. So falls are placed from the bottom of a slope up wherever the trench would get `fallHeight` deep: a long steep slope becomes a cascade of falls with short pools between them, a cliff one tall fall, and a coastal cliff falls straight into the sea. A mountain-top normal source keeps its head, since its water now stays near its ground. `fallHeight` under 3 turns falls off.
- **Validation** (`ValidateFalls`): after the other passes, a fall whose real drop is under `fallHeight` (or 3), that touches a tunnel, ends in a lake or ends the reach is cleared. A river that joins another one onto a fall segment ends in one of its two pools, since its surface isn't interpolated.
- **Falls into other water:** a river that joins another river (or a lake) by a waterfall falls into that water. The carve knows which river or lake every stretch flows into (`WorldGenerator.GatherRiverNodes`), and counts that water as the tier below the stretch's last fall (`CarveRiversJob.AboveFall`), so it gets its curtain and is never dammed off from it.
- **Spills** (`CarveRiversJob.Spills`): wherever open or lake water touches open or lake water more than 2 blocks lower without a planned fall between them, the higher one falls into the lower one too. That covers a river that outranks a lower one (so it can't join it, while the lower one can't climb into it), a river passing a lake that isn't the one it joins, a join whose drop was too small to plan a fall (under `fallHeight`), and a river bending back into its own lower stretch. The decision reads the surfaces as the segments and lakes stamped them, before the envelope, so every chunk agrees. A spill counts as a fall for the envelope, the curtain and the banks, so the drop is a cliff with a curtain, never a wall. A lake can be the top of a spill.
- **Tiers:** the carve counts the falls along each stretch, and every column of a stretch gets its **tier**: how many falls come before it. Only the relative tier within a stretch matters, so every chunk agrees. A fall segment splits at its **fall line**, through the middle of the segment and across it: columns upstream of it get the top node's surface, the rest the bottom node's surface and the next tier, with no slope between them. Every segment keeps to its own side of the fall lines of the falls near enough for its channel to reach (within the widest shore, in nodes), so the round ends of wide channels never put upper water over the cliff, or lower water into the upper pool. The dams and the envelope skip pairs of columns of the same stretch with different tiers, so falls are never walled off or lowered away.
- **The curtain** (`BuildFalls`, `WriteFalls`): every open or lake column with a straight neighbour above a fall into it (an earlier tier of the same stretch, a river joining it by a fall, or a spill) whose water is at least 2 rows higher is under a fall. From the voxel over its own water up to that higher row, its air becomes **Falling 3** water, with Still 3 at the top, next to the upper river's water. The liquid simulation (`VX_LiquidBehaviour`) keeps it standing: a Still 3 voxel over air or falling water, with a Still 3 neighbour, feeds the Falling 3 under it and never spreads sideways; a Falling 3 voxel with liquid above and below it is a pivot that never spreads sideways either; and the lowest one rests on the Still 3 of the river below. So the curtain needs no banks beside it. A Falling 3 voxel next to 2 Still 3 voxels at its height becomes Still 3, which only happens at inside corners of the cliff and changes nothing. The upper column next to a fall is never made a step, so it stays Still 3, and fall columns get no step flow and never freeze.

**Carving** (`CarveRiversJob`): runs after the terrain and before the decoration, over a window of the chunk plus a pad on every side (`RiverTypeData.pad`: the widest valley plus 34 blocks), since water outside the chunk changes it. The `WorldGenerator` gathers the stretches of river whose channels reach the window.
1. **Field:** every column within the half width of a segment gets the surface interpolated along it, in quarter blocks. Each shore wanders out by up to `shoreWander` blocks and in by as much (never past half the half width), by a noise of frequency `shoreStep` read at the column's own position, so the two sides of a river never mirror each other and every chunk agrees. The cap counts the widest shore, and tunnels keep their exact width. The bed of every column (its depth and how central it is in its channel) comes from the segment it is most central to, not from the one that gives it its surface: the surface drops along the river, so at every bend the round edge of the next segment wins the surface of the middle of the river, and its shallow edge would stand there as a spike. Overlapping segments and rivers so join into one smooth bed. Fall segments split at their fall line, and segments keep to their side of the falls near them (see **Waterfalls**). Where channels overlap, the lowest surface wins.
2. **Spills and dams:** open or lake water next to open or lake water more than 2 blocks lower falls into it (see **Spills** under **Waterfalls**), so waters that touch at different heights merge by a waterfall instead of being walled off. Only a river column next to a tunnel's water more than 2 blocks lower (or a tunnel column next to lower water) stays dry, a dam, since tunnel water has rock over it. Lakes are never dammed.
3. **Envelope:** every water column is lowered until it is at most a quarter block above any water column next to it. The surface then drops one row at a time, and **steps are at least 4 columns apart**. Lowering never spills, since the cap leaves room. The water above a fall or a spill keeps its height. Where the envelope lowers it by other neighbours anyway, the drop left at a spill is a step (1 row) or a lower fall.
4. **Carve:** open water is dug to its bed, flat across the channel and shallower only near its sides (`bedFlatness`). Every bank column is cut to the bowl of its nearest water, `lip + bankSlope·(d−1) + bankCurve·(d−1)²` blocks over the water at `d` blocks from it, out to `valleyWidth`: banks start gentle at the water and get steeper as they climb to the terrain. `lip` comes from a noise of frequency `bankStep`: where it is under `levelShore` the bank stands at `bankHeight`'s min (0, level with the water, so players can walk out), and elsewhere it rises in patches from min+1 to max. No column next to water goes below the voxel over it, which holds still water. Next to a step, to water with the flow of a step placed over it, and to tunnels, they keep 2 voxels over it instead, for that flow. The steps and their flow only depend on the field, so they are found before the carve (step 6 writes them), and every other shore can stay level with the water. This keeps the water contained at steps and dams, and the rock beside tunnels is never cut. At waterfalls and spills, the water below a fall casts no bowl on land whose nearest water is above it: its bowl would cut the land beside the upper water down to its own level, leaving only thin walls around the upper water. So the land follows the bowl of its nearest water, and the drop is one cliff across the valley at the fall. Terrain higher than the bank at `valleyWidth` stays as a cliff, so valleys need to be wide enough for the banks to reach the hills around. The cap only keeps the ground 2 over the water within a rim of 2 blocks around the channel, so past it the terrain can dip below the bank, such as on the downhill side of a river running along a slope. That land is **filled** with the layer's stone up to a slope falling `fillSlope` per block from the bank, out to `valleyWidth` (the walls still cut it, so it never rises over a bank), and the ground eases up into the bank instead of leaving a ridge with a hollow behind it. Lakes fill behind their shores the same way, with their own `fillSlope`. Columns of the sea are never filled. Gorges fade `bankCurve` out where they are deep, so their walls stay straight. The height map and the ground map follow, so structures and rocks see the new ground. Tunnel and chamber water keeps the mountain over it. A river level with the sea digs its bed into the columns of the sea as well (the carve only ever digs there), so on flat coasts, where the ground dips under the sea level column by column, the sea floor never stands in the river's channel as pillars.
5. **Falls:** the curtains of the waterfalls are written into the air over the water below them (see **Waterfalls**).
6. **Steps:** where the surface drops a row, the top water voxel of the upper column becomes **directional Level 2 water** towards the lower one, and the flow the liquid simulation would spread from the step is placed on the row above the lower water (`LiquidStateRules`, shared with `VX_LiquidBehaviour`, so both always agree). A directional voxel needs one Still 3 voxel behind it and no second one beside it, or the simulation would turn it back into Still 3. Steps are 4 columns apart and that flow travels at most 4 voxels, so it never reaches another step. The states go into the chunk's metadata in `FinishChunk`.
7. **Ice:** in biomes with an `ice` block, calm open water freezes in patches: the top water voxel of a river or lake column becomes the ice block where the patch noise (`patchStep`) of the column's biome is within its `riverPatch` or `lakePatch` range. Only columns with no step, flow or lip near them (the same calm test as the banks), not under a fall, at least 2 voxels of water and above the sea level freeze, so steps always stay open water and the water under the ice keeps a fluid bed. Ice is solid to the liquid simulation, so the still water under it stays inert. Lakes have wider ranges than rivers, so they freeze more. The type's `ice` is the default (`"block": "NONE"` for none) and a biome's `ice` overrides it field by field: Snowy Plains, Snowy Forest and Snowy Highlands freeze, while Taiga rivers stay open. The `SEA_SURFACE` decoration skips river columns whose water stands above the sea, so sea ice never lands inside a river.

**Riverbeds:** the bed of the column's own biome (`bed`: `floorBlock`, `depth` and clay patches) covers the floor under the water, with the clay noise of the layer's `fluidFloor` but without its height limits (`RiverBed`). The `DecorateChunkJob` lays it under open water, and the `CarveRiversJob` under tunnels and chambers, which the decoration never reaches. A biome's `bed` overrides the type's own field by field, and `"clayBlock": "NONE"` removes the clay.

**Lakes** (`RiverLake`): a lake lives on the terrain pivots, the 4 block grid `GenerateSurfaceChunkJob` interpolates.
- **Fill to spill:** the `SimulateRiverPathsJob` fills a basin from its lowest pivot, lowest pivot first (8 neighbours), raising the level to every pivot it fills. Until then every pivot it fills is at least as high as the one before, so the first pivot lower than the level is past the rim: the **spill point**, at the rim height `S`. The lake's pivots are the filled ones under `S`, and its water stands at `S − 2`. Every pivot next to the lake that isn't in it was waiting while the lake's pivots were filled, so it is **at least `S`**: generated columns interpolate their 4 pivots, so a column next to the water that isn't under it is at least level with the top water voxel, and the columns past them 2 voxels over it. That holds the lake like the cap holds the rivers. A basin is no lake when it reaches the sea, gets wider than `lakes.maxSize`, holds a pivot that a plateau could change, or is smaller or shallower than `minArea` and `minDepth`.
- **Exact prediction:** every lake keeps the heights of the pivots of its box, with a ring of one more pivot, and which of them are under the water. The interpolation weights are multiples of 1/16 and the pivots are whole numbers, so any chunk predicts the exact height of every column of the lake. A column is lake water when a corner of its quad is under the water and its height is at or below the level.
- **Stall lakes:** where the ground ahead rises more than `lakes.trigger` over the lowest ground a river passed, it follows the steepest way down over the pivots to the bottom of the basin and fills it. A basin is decided by the biome **at its lowest pivot** (`WorldGenerator.DecideRiverLake`): its `lake` `area`, `depth` and `maxErosion` (so lakes stay on flat land), then its `chance`. The Grassy and Snowy Highlands allow any erosion and deeper basins, so their basins between peaks become **tarns**: with `mustReachSea`, a river with a dead end in such a basin then ends in its tarn instead of being dropped, and the highlands keep their rivers. Biomes are only known on the main thread, so the walk runs in rounds: a river that meets an undecided basin stops, the main thread decides it, and the river is walked again with the decision. Every basin is the same in every round, so the rounds always agree. A rejected basin is cut through as before. An accepted one ends the reach with a node in the water, and the next reach starts with a node in the water by the spill point and one on the rim, so its channel cuts through the rim where the lake would spill. A river fills at most `maxPerRiver` lakes, and its next lake is always lower than the one before.
- **Standalone lakes:** a source that rolled `lakeChance` fills the basin around the lowest pivot within `lakes.search` blocks. It skips the biome's `chance`, rolls `outletChance` to overflow into a river from its spill point, and is dropped when its basin isn't a lake there. A lake whose outlet can't reach the sea (with `mustReachSea`) keeps its water, with no outlet.
- **Outlets:** the reach leaving a lake starts at most at its level, and the lake is then lowered to at most `maxOutletDrop` (at most 2) over the outlet's start, so the envelope only lowers the water near the outlet by a row or two.
- **Carving:** lake columns join the field at their level (`StampLake`) and count as open water for the envelope, the banks and the steps, so inlets and outlets get their steps like any river. They are never dammed, since their ground is the bed of the basin. The water fills the basin from the terrain up, and only digs where the envelope lowered it, or where it covers the channel of a river: there it keeps the river's bed, so the channel runs on through the lake's shallows instead of leaving the basin's floor standing in it as pillars, wherever a column of the lake wins over the river. The shores are bowls like the banks, with the lake's own `bankHeight`, `levelShore`, `bankSlope`, `bankCurve` and `valleyWidth`, and the bed is the river bed of each column's biome. A dry column next to water that is still lower than the floor next to it (a river of another type running past a lake at another level) is raised with the layer's stone: a **levee**, which keeps it contained.
- **Settings:** the type's `lakes` has the limits every lake shares (`trigger`, `maxSize`, `maxPerRiver`, `maxOutletDrop`, `search`, `minArea`, `minDepth`), which bound the memory and reach of lakes, and the default `lake` of the biomes. A biome's `lake` overrides it field by field.

**Confluences:** rivers of the same type that meet join, the smaller into the bigger one. Every river has a **rank**: the length of its walked path, with ties broken by its seed, its cell and its index, so no two rivers tie. Rivers that are only a lake rank above all, so any river can flow into them. A river is cut at the first node of its path within `joinDistance` of the **water** of a river that outranks it, or of the water of one of its lakes, **if that river still has its channel or lake there once it is finished itself** (`WorldGenerator.PlanRiver`). The distance is measured from the other river's shore, as far out as its shore wander goes (its finished half width + shoreWander there), not from its middle line, so two rivers whose channels run side by side join before a ridge of land is left between them: the land left is about `joinDistance` minus the smaller river's half width. The walked paths only find the segments that may be in reach, within `joinReach` (`joinDistance` + the widest half width of any biome + the most shore wander) of their middle line, so the bigger river is only finished once a node comes near it. For lakes, a node joins when its quad has a corner under water, or a pivot under water is within `joinDistance`. Its last node moves onto the other river's middle line (or the closest pivot of the lake), and its last reach ends level with the other river's surface there (or the lake's level), like a reach ending in a lake: the caps never go below that level, and the last node sits exactly at it whatever its cap (`ShapeRiversJob.JoinTail`), since the ground there is the bed the other river was cut into. The drops before it step down, or fall (see **Waterfalls**), to meet the water, so a river coming down from higher ground never ends over the bigger river and gets dammed off as a still pool. A river that joins the bigger one where that one falls ends in the pool on its side of the fall line, a quarter of the segment away from it. Of two crossing rivers, the smaller one ends at the crossing, so a path never splits. Two rivers that fill the same basin keep only one lake, since the smaller one ends in the bigger one's copy. Rivers never join through a tunnel, from a reach end into a lake, or a channel (or, from outside its water, a lake) whose water is above their own ground.
- **Stages:** rivers are made in 2 stages, each with its own LRU cache. **Walked cells** (`RiverWalkCell`, `Constants.SERVER_RIVER_WALK_CACHE_CELLS`) hold the sources, paths and lakes of a cell, which only depend on the seed and the cell. **Shaped rivers** (`ShapedRiver`, `Constants.SERVER_RIVER_SHAPE_CACHE_RIVERS`) are cut at their joins and shaped. To know whether the river it meets is still there, a river needs that river finished first, but a river only ever waits on rivers of higher rank, which only wait on rivers of even higher rank, so this always ends and every river comes out the same whatever chunk asks first. The finished rivers of a cell are then put together into its `RiverCell` (`Constants.SERVER_RIVER_CACHE_CELLS`) for the chunks.
- **Finding joins:** every walked path keeps its segments by 32 block squares, and a river only tests the rivers that outrank it and whose box meets its own, so only the rivers that come close are finished early.

**Speed and order:** the `WorldGenerator` makes the missing cells of every terrain round together, before the PerlinWormCaves. A river never changes columns farther from its source than its length plus its widest channel or twice `lakes.maxSize`, and the pad (`maxReach`, at most 4 cells), so a chunk only looks at the cells in that range. Everything depends on the world seed, the cells, the biomes and the terrain sampler, never on generated chunks, so neighbouring chunks agree wherever their windows overlap, whatever order they are generated in.

**Safety:** outcrops, oases and the Cave Entrances keep away from rivers, lakes and their valleys (`WorldGenerator.IsNearRiver`). Players never spawn in or within 3 blocks of river or lake water, frozen or not (`WorldGenerator.IsNearWater`, `SpawnFinder`), and a saved spawn that new water reaches is searched again. Caves keep away from water inside a chunk (`keepAwayFrom`), and the Cave Decoration covers the air of tunnels like any cave, while the water and its bed stay as they are. Structures can spawn on the open water of rivers and lakes with `onWater` (see **Structures on water** under *Generating Structures*).

### Rock Outcrops
The `GenerateOutcropsJob` raises rock formations above the ground of some Surface biomes. Every outcrop is an entry of `OUTCROPS.json` with a voxel and one of the rock styles (`OutcropShape`), and any rock style works with any voxel:
- `BEDDED` (Limestone): a group of towers made of horizontal beds. The towers are joined at the bottom and split by vertical joints towards the top. The first row of a share of the beds (`insetChance`) can be another voxel (`insetBlock`), which stripes the towers along the lines between beds. The top bed of every tower can also get a band of another voxel around its contour, down its walls and along the border of its top (`rimBlock`, `rimWidth`).
- `BLOCKY` (Gabbro): a crag of big angular blocks with a steep and a gentle side, with half buried boulders and flat slabs around it.
- `BOULDER` (Stone): a single rounded boulder, partly buried (`sink`), with a tilted and bumpy top. Its radius is skewed towards small ones (`sizeBias`), so most boulders are small and a few are big (up to about 16 blocks wide and 9 tall). It is one rigid rock resting on the ground at the middle of the site: its rim can be a voxel above the ground (`undercut`), but bigger gaps, like on the low side of a slope, are filled down to the ground, so it never hangs. Boulder sites need all their ground points above the sea, so boulders are never cut by the water.

**Where:** every outcrop splits the Surface into its own grid of cells, of its `cellSize` in blocks, with one of that outcrop each at most (`OutcropSite`). Its position, size and angle are hashes of the world seed, the cell and the outcrop, and the whole outcrop stays inside the cell, so a chunk only looks at the site of its own cell in each grid. Each outcrop rolls on its own, and the chance of the biome **at the center of the outcrop** decides whether it spawns, so outcrops are never cut at biome borders. A site that would overlap the site of an outcrop earlier in the list is dropped, so outcrops never overlap. A site only depends on earlier outcrops, so it doesn't depend on the order in which chunks are generated. The `WorldGenerator` resolves the sites on the main thread, and a chunk schedules one job per site that reaches it.

**Shape:** the footprint is an ellipse bent by the **Rock** Map and split into Voronoi cells, one per tower or block. Towers rise from a ground height interpolated from 4x4 terrain samples around the site, so their tops are flat even over bumpy ground. Every column is calculated on its own, from its ground and the site. The only overhangs are the ones of the beds, and they are only kept where a neighbor column supports them, so no voxel floats.

**Ground:** the voxels right under the rock become the same rock (`root`), and some tops get the top voxel the column had (`cover`), like grass or snow. The height map is updated, so structures spawn on top of the outcrops. Caves run afterwards and may cut through them. Submerged columns are skipped.

**Oases:** the `OASIS` style digs into the ground instead (Desert and Savannah). Its footprint is the water of a pond, and every column gets a band by its distance to the water (`OutcropShape.OasisDistance`):
- **Water:** filled with the outcrop's voxel below the water level of the site, deepest in the middle. Its floor is the Surface's `fluidFloor`, shared with the seas (`FluidFloor`), with its own clay threshold and without the height limits of the clay.
- **Shore:** one voxel above the water. Fluids spread to all 8 columns around them, so every column touching the water is shore too, and the pond can't flow out when a block update reaches it.
- **Ring:** grass whose ground rises from the shore back to the terrain, and frays into the ground around it with noise.

The water level is one voxel below the lowest ground point of the site, so the pond is always dug into the ground. Sites whose ground points differ too much (`maxGroundSpread`), or that would reach the sea, get no oasis. Caves don't drain it, since they keep away from fluids. Palms only grow on the oasis, because their `acceptableBaseBlocks` is plain Grass, which Desert and Savannah don't have anywhere else (`BASE_Oasis_Trees`).

### Rock Deposits
Finally, the `GenerateRocksJob` turns part of the stone left in the Surface and Underground into **Gabbro** and **Limestone**. It runs last, so grass, sand, snow, basalt and caves stay as they are, and the bare stone of mountains shows the deposits. On the Surface it skips the voxels above the ground of the terrain before outcrops (the ground map), so outcrops of Stone, like the boulders, stay pure Stone.

**Shape:** each rock samples the **Rock** Map as a 3D noise with its own horizontal and vertical frequencies, and voxels above a threshold become that rock. Gabbro makes big, tall bodies, like magma that cooled underground. Limestone makes wide, flat beds, moved up and down by a slow 2D noise (`fold`), like folded strata. Where both overlap, the first rock of the list (Gabbro) wins. The noise is sampled every 4 voxels and interpolated, since deposits are much bigger than that.

**Amount:** every biome profile has the share of its stone that becomes each rock (`rocks`), up to 15% for all of them together. `RockNoiseDistribution` turns a share into a noise threshold through the measured distribution of the noise, so the amounts are the real shares over a big area.
- On the **Surface**, the amount is multiplied by a 0 to 1 spline of **Base** (`baseWeight`): high inland keeps all of its Gabbro, and beaches and low plains keep all of their Limestone. Beaches aren't a biome, so only Base can tell them apart.
- In the **Underground**, the amount of the biome is used as it is, mixed but favoring Gabbro.
- Below `deepHeight`, the Surface blends into the amounts of the Underground biome under it, and both layers sample the same world coordinates, so deposits continue from one layer into the other.
- Amounts are interpolated between chunk centers, so deposits taper at biome borders instead of being cut.

## Data-Driven Generation

Every number, block and biome of the world generation lives in commented JSON files, under `Resources/World Generation/`:

|Folder|Loader|Contents|
|--|--|--|
|`Generation/`|`WorldGenerationLoader` (Server)|One generation profile per layer: `SURFACE`, `UNDERGROUND`, `HELL` and `CORE`. Terrain noises, warps and splines, sea level, fill and fluid blocks, bedrock, the NoiseCaves (`noiseCaves`), the fluid floor and the climate noises. `ROCKS` has the shape of the rock deposits of the Surface and Underground, `OUTCROPS` has the rock outcrops of the Surface, `PERLIN_WORM_CAVES` has the PerlinWormCave types, and `RIVERS` has the river types with their default shape, bed and lakes|
|`Biomes/`|`BiomeLoader` (Client and Server)|One profile per biome, registered in `BIOME_LIST.txt`: name, layer, climate boxes, decoration rules, cave decoration rules (`caveDecoration`), rock amounts, outcrop chances, PerlinWormCave chances (`perlinWormCaves`), river and lake chances, shapes, beds and lakes (`rivers`), structure groups, ambience, rain, compression palette, foliage rules and the grass gradient (`grassBaseColor` and `grassTipColor`, `"#RRGGBB"`, the root and tip colors of Foliage like grass blades, see the Foliage section of [Chunk_Renderer.md](Chunk_Renderer.md))|
|`Ambience/`|`AmbientLoader` (Client)|One ambient profile per ambience, registered in `AMBIENT_LIST.txt`: sky, fog, clouds, color grading, lighting, sun, moon and rain look. Several biomes can share one|
|`Structures/`|`StructureLoader` (Server)|`Standalone/`: one JSON per structure (voxels, pivot, write condition), registered in `STRUCTURE_LIST.txt`. `Group/STRUCTUREGROUPS.json`: the structure groups that biomes spawn, with the amount, chance and height of each structure|

The loaders are `BaseLoader`s run by `GameLoader` after the `StructureLoader`, in the order Ambient → World Generation → Biome. The JSONs use `//` and `/* */` comments, which are removed before parsing, and every parameter has a comment describing what it does. Voxels, structure groups and ambiences are referenced by name and checked at load time: any unknown name or broken spline is logged with its file and stops the game.

A biome's code is its position in `BIOME_LIST`, and chunks save and send that code, so new biomes must go at the end of the list. The first biome is the default one.

Burst jobs can't read managed objects, so the loaders convert the profiles into blittable structs (`SurfaceTerrainData`, `NoiseCaveData`, ...) and `NativeArray`s: all spline knots go into one `splines` buffer (`TerrainSpline` evaluates them), the referenced blocks into a `blockBuffer`, and the decoration rules into `BiomeLoader.rules`, indexed per biome code (the layers and weighted blocks of `LAYERS_RANDOM` rules go into `randomLayers` and `randomEntries`).

Spline modes:
- `MONOTONE`: smooth curve through the knots that never overshoots them. Used by the Surface.
- `LEGACY_POWER`: the old curve of Hell and Core, eased with a power of 2 going down and 0.8 going up.

## Generating Structures

I know, I know... we don't have fancy cities or dungeons. So what are these Structures? They are our trees, dirt patches on the Underground, boulders on the surface and Metal Ore veins... in the current Phase 1 of development, of course.

![](../RepoImages/LightUpdate1.png)

Generating these is quite a pain, not gonna lie. So let's go.
First of all, every structure is procedurally rotated by 0?, 90?, 180? or 270?. Of course, you don't want your whole forest to always be facing north, right? Structures with a pivot (`offsetX`, `offsetZ`, like the trunk of a tree) turn around it, and structures without one keep their lowest X and Z corner in place. Also, your structure needs a write condition. Let's go through the write conditions first.

A write condition is the answer to the question *I'm trying to generate a structure that will affect this block. What should I do about it?*. And the possible answers are:

 1. **Overwrite All**: There used to be a another block here? Too bad for it.
 2. **Free Space**:  Is there a block in my way? ABORT THE WHOLE OPERATION!
 3. **Specific Overwrite**: So I see that you hate Grass Blocks... You can take their place.

Some structures also have the possibility of disconsidering the Air Blocks in them. Metal Ore veins are an example of that. Trees should consider their Air block information, since you want free space below tree branches for players to walk.

Structures that belong inside the ground, like the Dirt and Gravel patches, have `"belowGround": true`. In the Surface they are clipped column by column at the ground of the terrain, so at most their top voxel is the surface voxel of a column. That ground is the height map before outcrops and caves (the `ProtoChunk`'s ground map), so they never show up above the ground, inside outcrops or in boulders, even where the terrain under their footprint isn't flat. Other layers have no open ground to protect, so the flag does nothing there. The irregular patches are made by `DevScripts/Code Gen/patch_structure_generator.py`.

**Structures on water:** a spawn entry of a structure group with `"onWater": true` spawns resting on the open water of a river or lake, in the row right over its top voxel, instead of on the height map (which is the riverbed there). Rivers and lakes are carved in the Terrain step (see **Rivers**), and `CarveRiversJob.CarveOpen` writes the row over the water of every open river or lake column into the slot's river map, which the `ProtoChunk` keeps as its `waterMap`. An attempt that lands on a column with no river or lake water is skipped, so the entry's `chance` only plays out over the water, and the sea never gets them. `depth`, `hardSetDepth`, `hasRange` and `minHeight` are ignored by these entries. The Taiga's fallen pine trunks (`BASE_Fallen_Pine_Tree_River`) use it: they float in rivers and lakes, or cross them with their ends on banks that are level with the water. Free Space structures can't be placed into higher banks, waterfall curtains or the flow over river steps, since those voxels aren't air.

**Supported structures:** structures with `"needsSupport": true` need a voxel (ground, water or another structure) right under the lowest voxel of each of their columns, so they never hang in the air, like a trunk sticking out over a waterfall or over a bank that drops lower. Like the Free Space test, it only checks the part of the structure inside the chunk that places it. Structures that rest on water use it instead of `needsBase`, since their base voxel is water.

**Anchored structures:** structures with `"needsAnchor": true` must be held by a solid voxel (rock or another structure, never air or fluids), so they never float in caves. The bones and fossils of Hell use it: their buried spawn entries pick any height of the floor, and the Hell caves are dug inside it. At least one voxel of the structure must be:
- **Buried:** it replaces a solid voxel.
- **Resting:** the voxel right under it is solid, like a bone lying on a cave floor.
- **Hanging:** the voxel right over it is solid, like a bone stuck under a cave ceiling.

A structure is one rigid body, so a single hold is enough: the rest of it may overhang a cave or stick out of the floor, like the great upright bones of the Bone Valley. Placements with no hold are rejected. Lava isn't solid, so a bone is never held by it. Like the Free Space test, the check only sees the chunk that places the structure, so the origins of anchored structures are picked to keep them inside that chunk on the axes they fit in (`Structure.GetOriginRange`), and the hold can be anywhere in them. Structures bigger than a chunk, like most fossils, must be held by their part inside that chunk.

### Pulling Structures

In wide structures, it's common to see them taking more than one chunk. So how does the other half of a tree end up in a chunk that wasn't generated yet? The chunk **pulls** it: every chunk decides its own structures, and every chunk writes the parts of its neighbors' structures that reach into it. A chunk never writes into another chunk, so chunks are never changed after they're generated, and player changes are never overwritten by a structure.

Generating a chunk (`WorldGenerator.Request`) has two steps:

1. **Terrain**: terrain, decoration, caves and rock deposits are generated by the Burst jobs into a `ProtoChunk`, which has no structures yet. Surface `ProtoChunk`s also keep a ground map: the height map of the terrain before outcrops and caves, used by `belowGround` structures.
2. **Finish**: the chunk gets its terrain and the structures of every chunk around it whose structures may reach it, then its foliage, then runs its generation events.

The `StructurePlanner` decides the structures of a chunk from its `ProtoChunk` alone (`Plan`), and stores them as `StructurePlacement`s: the structure, its rotation and its origin in world coordinates. Each spawn entry of the chunk's biome runs its attempts with its own `Unity.Mathematics.Random`, seeded by `StructureHash.ChunkSeed` from the world seed, the chunk position and the entry. A placement is accepted if it fits the terrain of its own chunk: its base block and, for **Free Space** structures, the free space inside its chunk. Accepted placements are written into a copy of that terrain, so later structures of the chunk see them.

Since placements only depend on the seed and the terrain of their own chunk, the same seed always gives the same world, no matter the order in which chunks are generated.

**Reach:** the chunks whose structures may reach a chunk come from the biggest structure that can spawn in each layer, in any rotation (`Structure.GetNegativeReach` and `GetPositiveReach`). Trees reach one chunk in every direction, so a Surface chunk pulls from the 3x3 chunks around it. Structures are cut at the top of the layer they were placed in, unless their JSON has `"crossLayer": true`. Chunks pull from the layer below only if a structure of that layer has `crossLayer`, and those structures can't be taller than a chunk.

**Order:** every chunk applies the placements in the same order: by the position of the chunk that placed them (layer, X, then Z), then in the order they were placed. Structures that overlap across a chunk border always agree on which one wins.

**Caches:** generating a chunk needs the placements of its neighbors, and the placements need their terrain. Placements are kept for `SERVER_PLACEMENT_CACHE_CHUNKS` chunks. `ProtoChunk`s generated only for their placements are kept for `SERVER_PROTO_CACHE_CHUNKS` chunks, since the chunks right outside the explored area are usually requested next, and finishing them reuses that terrain. Evicted data is generated again when needed, which always gives the same result.

**Over several ticks:** the Server never waits for terrain. `ChunkLoader_Server` requests chunks (up to `SERVER_GENERATION_REQUESTS` at a time), and every tick `WorldGenerator.UpdateTerrain` collects the terrain that is done and starts the next one: up to `SERVER_TERRAINS_PER_WORKER` for each job worker, over at most `SERVER_TERRAIN_SLOTS` slots. `TryFinishNext` finishes chunks in the order they were requested, once the terrain and the placements they need exist. A chunk nobody waits for anymore is cancelled, and its terrain is kept in the cache. A chunk needed at once (`ChunkLoader_Server.LoadSingleChunk`) waits only for its own terrain (`CompleteRequest`).

Terrain jobs only write to their `GenerationSlot`. Rivers and worms are copied into it when the jobs start, so the caches can change while they run. The cells of rivers and worms that a new area needs are still made inside the tick that starts its terrain, so entering one can still take a longer tick.

**Bigger structures:** the same placements can be fed by a future tier for cities and dungeons, whose locations come from a coarse grid and from terrain predictions (like `WorldGenerator.PredictSurfaceHeightMap`) instead of the terrain of the chunk. Chunks would pull their pieces the same way.

### Foliage

Foliage, like grass blades, goes on top of the ground, so it can't be a decoration rule: trees, bushes and gravel patches come later and would cover it or leave it floating. Once all the structures of a chunk are applied, `FoliageGenerator` places it from the `"foliage"` rules of the biome profiles (`FoliageRule`):

1. On the Surface, each column only looks at its top ground voxel, which is its height map after outcrops and caves (so cave floors never get foliage). The other layers have no open ground, so every floor of the column is tried. Only biomes with foliage rules go through their voxels.
2. That voxel must be one the rule grows `"on"`, and the voxel above it must still be air. Gravel patches, tree trunks, bushes and seas fail this test.
3. The column uses its own biome (`BiomeBlend`), so foliage changes through biome borders like the decoration does. The rules of the biome are tried in order, and the first one that places its block wins.
4. A rule places its block where a roll, hashed from the world seed and the world position, is below its `"density"` (0 to 1). There are no patches or clumps: the foliage covers that share of the ground evenly over the whole biome.
   - Every voxel rolls on its own. The roll goes through a full avalanche mix (`FoliageRule.Roll`), because `math.hash` alone is a weighted sum of its inputs and its rolls would line up in regular stripes.
5. A rule with `"under"` also needs one of those voxels above the ground, up to 64 blocks. Trees are already in place, so sticks are only found under the leaves of their own tree. It's checked after the roll, so few columns are searched. These rules go before the grass, or they'd only get the ground the grass left.
6. A rule with `"near"` (Surface only) also needs one of those voxels showing on the surface, up to `"nearDistance"` blocks away. Pebbles use it to surround boulders, crags and bare mountains of their own rock. The rock can't be more than 1 block below the ground of the pebble, since pebbles fall from it. Their rules also list the rock itself in `"on"`, so they lie on top of it too.
   - The rock can be in the next chunk, whose voxels aren't there when a chunk is finished. So when the `StructurePlanner` decides the structures of a chunk, it also keeps its **near map** (`FoliageGenerator.BuildNearMap`): the voxel and height of the columns whose terrain ends in a voxel that any `"near"` lists, or null without any. Finishing a chunk reads the near maps of the 3x3 chunks around it, so pebbles go around a boulder across chunk borders.
   - Near maps come from the terrain, so rocks placed by structures don't count. The grass or snow on top of an outcrop does.
   - Basalt never shows on the Surface. Its pebbles are placed `"on"` the basalt of Hell and of the Basalt Caves instead.

Everything only depends on the seed, the world position and the chunk's own voxels, so the same seed always gives the same foliage, whatever order chunks are generated in.

### Generation Events

Some voxels need to look at their surroundings before their generation is finished. Once all the structures of a chunk are applied, every voxel that has an `onGenerate` behaviour in its JSON runs it once, over the chunk's raw data. Since it runs after the structures, no later structure can change the neighbors it looked at.

Generation events only read voxels inside their own chunk, and any randomness comes from a hash of the world position and the world seed, so the same seed always generates the same world, no matter the order in which chunks are generated.

Aura Crystals are an example: their structures only place the crystal, and its `onGenerate` turns it so its base is attached to one of the full blocks around it. If there's none, the crystal is turned back into stone.

# Congratulations

Now you know a little bit more about Procedural Generation and what was used in order to generate the beautiful worlds that you see! 
