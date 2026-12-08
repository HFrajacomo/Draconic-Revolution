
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
We have a total of 11 Noise Maps:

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

Erosion goes from flat (-1) to rugged (1). Sea level is 60 (`seaLevel` in the Surface profile). Heights above 210 are smoothly compressed towards 240, so mountain tops never become flat plateaus and trees still fit in the chunk.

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

Then, the floor under the fluid is covered with the profile's `fluidFloor` (sand and clay patches on the Surface).

Structures that sit on the surface (like trees) only spawn in columns that have their chunk's biome, so a forest's trees don't grow on sand that a desert pushed into it.

After that, rock outcrops rise over the Surface, and then caves are dug out.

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
|`Generation/`|`WorldGenerationLoader` (Server)|One generation profile per layer: `SURFACE`, `UNDERGROUND`, `HELL` and `CORE`. Terrain noises, warps and splines, sea level, fill and fluid blocks, bedrock, the NoiseCaves (`noiseCaves`), the fluid floor and the climate noises. `ROCKS` has the shape of the rock deposits of the Surface and Underground, `OUTCROPS` has the rock outcrops of the Surface, and `PERLIN_WORM_CAVES` has the PerlinWormCave types|
|`Biomes/`|`BiomeLoader` (Client and Server)|One profile per biome, registered in `BIOME_LIST.txt`: name, layer, climate boxes, decoration rules, cave decoration rules (`caveDecoration`), rock amounts, outcrop chances, PerlinWormCave chances (`perlinWormCaves`), structure groups, ambience, rain, compression palette, foliage rules and the grass gradient (`grassBaseColor` and `grassTipColor`, `"#RRGGBB"`, the root and tip colors of Foliage like grass blades, see the Foliage section of [Chunk_Renderer.md](Chunk_Renderer.md))|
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

### Pulling Structures

In wide structures, it's common to see them taking more than one chunk. So how does the other half of a tree end up in a chunk that wasn't generated yet? The chunk **pulls** it: every chunk decides its own structures, and every chunk writes the parts of its neighbors' structures that reach into it. A chunk never writes into another chunk, so chunks are never changed after they're generated, and player changes are never overwritten by a structure.

Generating a chunk (`WorldGenerator.GenerateChunks`) has two steps:

1. **Terrain**: terrain, decoration, caves and rock deposits are generated by the Burst jobs into a `ProtoChunk`, which has no structures yet. Surface `ProtoChunk`s also keep a ground map: the height map of the terrain before outcrops and caves, used by `belowGround` structures.
2. **Finish**: the chunk gets its terrain and the structures of every chunk around it whose structures may reach it, then its foliage, then runs its generation events.

The `StructurePlanner` decides the structures of a chunk from its `ProtoChunk` alone (`Plan`), and stores them as `StructurePlacement`s: the structure, its rotation and its origin in world coordinates. Each spawn entry of the chunk's biome runs its attempts with its own `Unity.Mathematics.Random`, seeded by `StructureHash.ChunkSeed` from the world seed, the chunk position and the entry. A placement is accepted if it fits the terrain of its own chunk: its base block and, for **Free Space** structures, the free space inside its chunk. Accepted placements are written into a copy of that terrain, so later structures of the chunk see them.

Since placements only depend on the seed and the terrain of their own chunk, the same seed always gives the same world, no matter the order in which chunks are generated.

**Reach:** the chunks whose structures may reach a chunk come from the biggest structure that can spawn in each layer, in any rotation (`Structure.GetNegativeReach` and `GetPositiveReach`). Trees reach one chunk in every direction, so a Surface chunk pulls from the 3x3 chunks around it. Structures are cut at the top of the layer they were placed in, unless their JSON has `"crossLayer": true`. Chunks pull from the layer below only if a structure of that layer has `crossLayer`, and those structures can't be taller than a chunk.

**Order:** every chunk applies the placements in the same order: by the position of the chunk that placed them (layer, X, then Z), then in the order they were placed. Structures that overlap across a chunk border always agree on which one wins.

**Caches:** generating a chunk needs the placements of its neighbors, and the placements need their terrain. Placements are kept for `SERVER_PLACEMENT_CACHE_CHUNKS` chunks. `ProtoChunk`s generated only for their placements are kept for `SERVER_PROTO_CACHE_CHUNKS` chunks, since the chunks right outside the explored area are usually requested next, and finishing them reuses that terrain. Terrain is generated in parallel over `SERVER_TERRAIN_SLOTS` slots. Evicted data is generated again when needed, which always gives the same result.

**Bigger structures:** the same placements can be fed by a future tier for cities and dungeons, whose locations come from a coarse grid and from terrain predictions (like `WorldGenerator.PredictSurfaceHeightMap`) instead of the terrain of the chunk. Chunks would pull their pieces the same way.

### Foliage

Foliage, like grass blades, goes on top of the ground, so it can't be a decoration rule: trees, bushes and gravel patches come later and would cover it or leave it floating. Once all the structures of a Surface chunk are applied, `FoliageGenerator` places it from the `"foliage"` rules of the biome profiles (`FoliageRule`):

1. Each column only looks at its top ground voxel, which is its height map after outcrops and caves (so cave floors never get foliage).
2. That voxel must be one the rule grows `"on"`, and the voxel above it must still be air. Gravel patches, tree trunks, bushes and seas fail this test.
3. The column uses its own biome (`BiomeBlend`), so foliage changes through biome borders like the decoration does. The rules of the biome are tried in order, and the first one that places its block wins.
4. A rule places its block where a roll, hashed from the world seed and the world position, is below its `"density"` (0 to 1). There are no patches or clumps: the foliage covers that share of the ground evenly over the whole biome.
   - Every voxel rolls on its own. The roll goes through a full avalanche mix (`FoliageRule.Roll`), because `math.hash` alone is a weighted sum of its inputs and its rolls would line up in regular stripes.

Everything only depends on the seed, the world position and the chunk's own voxels, so the same seed always gives the same foliage, whatever order chunks are generated in.

### Generation Events

Some voxels need to look at their surroundings before their generation is finished. Once all the structures of a chunk are applied, every voxel that has an `onGenerate` behaviour in its JSON runs it once, over the chunk's raw data. Since it runs after the structures, no later structure can change the neighbors it looked at.

Generation events only read voxels inside their own chunk, and any randomness comes from a hash of the world position and the world seed, so the same seed always generates the same world, no matter the order in which chunks are generated.

Aura Crystals are an example: their structures only place the crystal, and its `onGenerate` turns it so its base is attached to one of the full blocks around it. If there's none, the crystal is turned back into stone.

# Congratulations

Now you know a little bit more about Procedural Generation and what was used in order to generate the beautiful worlds that you see! 
