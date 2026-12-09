using Unity.Mathematics;

/*
Blittable generation data built from the generation profiles (see WorldGenerationLoader).
JSON values are only known at runtime, so Burst jobs receive them as job data instead of reading statics
*/

// A noise field: frequency (1/wavelength in blocks), octaves and the gain that spreads its bell shaped values back to [-1, 1]
public struct NoiseData{
	public float step;
	public int octaves;
	public float spread;
}

// A domain warp: moves positions by up to about amplitude blocks
public struct WarpData{
	public float step;
	public float amplitude;
	public int octaves;
}

// A remapped Perlin noise with different frequencies on X and Z: [-1, 1] becomes [min, 1]
public struct SpikinessData{
	public float stepX;
	public float stepZ;
	public float min;
}

// Blocks that build a layer
public struct LayerBlockData{
	public ushort fill;				// Solid block of the terrain
	public ushort fluid;			// Fluid of the layer. Height maps ignore it
	public bool hasBedrock;
	public ushort bedrock;
	public int bedrockHeight;		// Height of the single bedrock voxel layer
}

public struct SurfaceTerrainData{
	public int seaLevel;
	public WarpData baseWarp;
	public WarpData localWarp;
	public NoiseData baseNoise;
	public NoiseData erosion;
	public NoiseData weirdness;
	public NoiseData ridge;
	public NoiseData wideRidge;
	public float ridgeFloor;
	public NoiseData detail;
	public float detailAmplitudeMin;
	public float detailAmplitudeMax;
	public float inlandStart;
	public float inlandEnd;
	public float mountainInlandStart;
	public float mountainInlandEnd;
	public float mountainBandStart;
	public float mountainBandEnd;
	public float softCap;
	public float maxHeight;
	public SplineRef baseHeight;
	public NestedSplineRef peaksValleys;
	public SplineRef mountainAmplitude;
	public SplineRef peaksValleysSharpness;
	public SplineRef mountainSharpness;
}

public struct HellTerrainData{
	public WarpData warp;
	public WarpData localWarp;
	public NoiseData baseNoise;
	public NoiseData erosion;
	public NoiseData ridge;
	public float ridgeFloor;
	public float valleySink;
	public NoiseData ceilingRidge;
	public NoiseData ceilingShape;
	public NoiseData detail;
	public float detailAmplitude;
	public SpikinessData groundSpikiness;
	public SpikinessData ceilingSpikiness;
	public float bedrockFloorHeight;
	public float reliefFade;
	public float ceilingMargin;
	public float ceilingBoost;
	public float ceilingDivisor;
	public float ceilingLift;
	public SplineRef floor;
	public SplineRef erosionMultiplier;
	public SplineRef relief;
	public SplineRef ceilingHang;
}

public struct CoreTerrainData{
	public WarpData warp;
	public WarpData localWarp;
	public NoiseData baseNoise;
	public NoiseData erosion;
	public NoiseData ridge;
	public float ridgeFloor;
	public NoiseData bottomShape;
	public NoiseData detail;
	public float detailAmplitude;
	public float minBottom;
	public SplineRef top;
	public SplineRef erosionMultiplier;
	public SplineRef bottom;
	public SplineRef hang;
}

// 3D noise of two octaves: X and Z frequencies per octave, and Y frequencies per octave
public struct Noise3DData{
	public float step1;
	public float yStep1;
	public float step2;
	public float yStep2;
	public float spread;
}

// NoiseCaves of a layer: cheese chambers and spaghetti tubes, faded by the cave regions, depth and height (see GenerateNoiseCavesJob)
public struct NoiseCaveData{
	public bool fromGround;				// The top of a column is its height map (Surface, Hell) or the top of the layer (Underground)
	public int topOffset;				// Caves start this many blocks from the top (negative is below it)
	public int bottomLimit;				// Caves never dig at or below this height
	public bool updateHeightMap;
	public int keepAwayOffset;			// Blocks caves never dig into or next to, in the generation block buffer
	public int keepAwayCount;

	public bool hasDepthFade;
	public SplineRef depthFade;			// Blocks below the top of the column -> weight of every carver
	public bool hasHeightFade;
	public SplineRef heightFade;		// Height -> weight of every carver

	public float regionStep;			// Cave regions: where the cave mask fades the carvers in and out
	public float regionYStep;
	public float regionThreshold;
	public float regionFade;

	public bool hasCheese;
	public float cheeseStep;
	public float cheeseYStep;
	public int cheeseOctaves;
	public float cheeseSpread;
	public float cheeseRegionInfluence;
	public SplineRef cheeseThreshold;	// Height -> cheese value above which chambers are dug

	public int spaghettiOffset;			// Spaghetti carvers of the layer, in WorldGenerationLoader.noiseCaveSpaghetti
	public int spaghettiCount;
}

// A spaghetti carver of the NoiseCaves: tubes where two noises are both close to 0 (see GenerateNoiseCavesJob)
public struct NoiseCaveSpaghettiData{
	public float step;
	public float yStep;
	public float widthMin;
	public float widthMax;
	public float widthStep;
	public float widthYStep;
	public float regionInfluence;
}

// Where the worms of a PerlinWormCave type start
public enum PerlinWormStart : byte{
	GROUND,							// On the predicted Surface ground, diving into it (Surface only)
	VOLUME							// At a random height inside the start layer
}

/*
A type of PerlinWormCaves (see PERLIN_WORM_CAVES.json and SimulatePerlinWormsJob). Ranges are (min, max) and angles are in radians.
Heights of VOLUME types are counted from the bottom of the start layer (negative ones are in the layer below), and the bounds of GROUND types from the start height
*/
public struct PerlinWormCaveData{
	public ChunkDepthID layer;		// Layer the worms start in
	public bool canDescend;			// Whether the worms may go into the layer below
	public PerlinWormStart start;
	public int cellSize;			// Side of the square cells of this type's grid, in blocks
	public int2 count;				// Worms per cell, before the biome chance
	public float2 startHeight;		// VOLUME only
	public float2 bounds;			// Heights the worms are steered back between
	public float2 length;			// Length of the path, in blocks
	public float2 radius;
	public float radiusStep;		// Frequency of the radius changes along the path
	public float yScale;			// Height of the tunnel as a share of its width
	public float floor;				// Share of the lower half of the tunnel that is dug. Lower makes flatter floors
	public float diveAngle;			// GROUND only
	public float diveLength;		// GROUND only
	public float turn;				// Largest turn per block
	public float turnStep;			// Frequency of the turns along the path
	public float pitchTurn;			// Largest change of slope per block
	public float pitchDamping;		// Share of the slope lost per block, which levels the worms out
	public float maxPitch;
	public float taper;				// Blocks over which the ends narrow
	public float roughness;			// How far the noise moves the walls, as a share of the radius
	public int2 branches;			// Branches per path
	public int branchDepth;			// How many times branches may branch again
	public float branchLengthScale;	// Length of a branch, as a share of the rest of its parent
	public float branchRadiusScale;
	public float roomEndChance;		// Chance of a room at the end of each path
	public float roomJunctionChance;// Chance of a room where a branch starts
	public float2 roomRadius;
	public float roomYScale;
	public float roomFloor;
	public int keepAwayOffset;		// Voxels the worms never dig into or next to, in the generation block buffer
	public int keepAwayCount;
	public int maxReach;			// Farthest a voxel of a worm can be from its start, horizontally (see PerlinWormCaveProfile)
}

// A rock that replaces stone in deposits (see GenerateRocksJob)
public struct RockData{
	public ushort block;
	public Noise3DData noise;		// Size of the deposits. Its spread isn't used
	public WarpData fold;			// Moves the deposits up and down, like folded strata
	public SplineRef baseWeight;	// Surface Base -> how much of the biome's amount is used, from 0 to 1
}

public enum OutcropStyle : byte{
	BEDDED,							// Towers of horizontal beds, split by vertical joints
	BLOCKY,							// Crag of big angular blocks, with boulders and slabs around it
	OASIS,							// Pond dug into the ground, with a shore and a ring of grass around it
	BOULDER							// A single rounded boulder, partly buried
}

// Shape of the BEDDED outcrops (see OutcropShape)
public struct BeddedData{
	public float towerSize;
	public float edge;
	public float heightVariation;
	public float jointWidth;
	public float jointStart;
	public float bedThickness;
	public float bedInset;
	public float bedTilt;
	public float rounding;
	public float roughness;
	public bool hasInsetBlock;      // Whether the first row of some beds is made of insetBlock instead of the outcrop's block
	public ushort insetBlock;
	public float insetChance;       // Share of the beds whose first row is insetBlock
	public ushort rimBlock;         // Voxel of the band around the top bed of every tower. The outcrop's block when the JSON doesn't give one
	public float rimWidth;          // Width of that band, in blocks. 0 turns it off
}

// Shape of the BLOCKY outcrops (see OutcropShape)
public struct BlockyData{
	public float blockSize;
	public float heightVariation;
	public float blockTilt;
	public float crackDepth;
	public float steepEdge;
	public float gentleEdge;
	public float slabs;
	public float boulderReach;
	public float boulderSpacing;
	public float2 boulderRadius;
	public float boulderChance;
	public float bigBoulderChance;
	public float2 bigBoulderRadius;
}

// Shape of the OASIS outcrops (see OutcropShape and GenerateOutcropsJob). Widths are in blocks
public struct OasisData{
	public ushort shoreBlock;
	public float shoreWidth;
	public int shoreDepth;
	public ushort ringBlock;
	public ushort soilBlock;
	public int soilDepth;
	public float ringWidth;
	public float ringCover;
	public float maxGroundSpread;
	public float clayPatchThreshold;
}

// Shape of the BOULDER outcrops (see OutcropShape.GetBoulderColumn). The site's radius is the boulder's and its height is a share of that radius
public struct BoulderData{
	public float sizeBias;          // Exponent of the random radius. Above 1, small boulders are more common
	public float2 sink;             // Share of the whole boulder that is buried, (min, max)
	public float roundness;         // Exponent of the profile: 2 is an ellipsoid, higher is blockier
	public float tilt;              // Slope of the top, as a share of the boulder's height per radius
	public float roughness;         // How far the noise bumps the top, in blocks, on boulders of radius 3 or more
	public int undercut;            // Biggest gap under the rim, in voxels. Bigger gaps are filled down to the ground
}

// A rock outcrop above the ground (see GenerateOutcropsJob). Ranges are (min, max), and only the data of its style is used
public struct OutcropData{
	public ushort block;
	public OutcropStyle style;
	public int cellSize;            // Side of the square cells of this outcrop's grid, with one outcrop each at most
	public int maxReach;            // Reach of the biggest outcrop (see OutcropShape.Reach)
	public float2 radius;
	public float2 height;
	public float2 elongation;
	public float bend;
	public int root;
	public float cover;
	public BeddedData bedded;
	public BlockyData blocky;
	public OasisData oasis;
	public BoulderData boulder;
}

// Floor of submerged columns: sand with clay patches under the seas and lakes of the Surface
public struct FluidFloorData{
	public bool enabled;
	public ushort floorBlock;
	public int depth;
	public bool hasClay;
	public ushort clayBlock;
	public int clayMinHeight;
	public int clayMaxHeight;
	public float clayPatchStep;
	public float clayPatchThreshold;
	public float clayVoxelStep;
	public float clayVoxelThreshold;
}

// How a river starts (see RiverSite and the Rivers section of World_Generation.md)
public enum RiverSourceMode : byte{
	NORMAL,							// On the ground, one voxel under it
	SPRING,							// In a flooded chamber deep inside a mountain, flowing out through a closed tunnel
	GORGE,							// On top of a mountain, cutting an open canyon down through it
	LAKE							// A standalone lake in a basin near the source, which may overflow into a river from its spill point
}

/*
A type of rivers (see RIVERS.json and SimulateRiverPathsJob). Ranges are (min, max), distances are in blocks and angles in radians.
Heights are water surface heights of the layer: the row of the top water voxel
*/
public struct RiverTypeData{
	public ChunkDepthID layer;
	public ushort fluid;
	public int endLevel;			// Surface height of the sea the rivers flow into
	public int cellSize;
	public int2 count;
	public float2 sourceHeight;		// Blocks above endLevel the top voxel of a NORMAL source's ground must be
	public float2 length;
	public float step;				// Blocks between two nodes of a path
	public float lookahead;
	public int candidates;
	public float maxTurn;
	public float momentum;
	public float meanderTurn;
	public float meanderStep;
	public float maxClimb;
	public float maxDrop;			// Most blocks the surface drops per block of path. At most 0.25, so steps are at least 4 blocks apart
	public int mouthExtension;
	public float sourceWidth;		// Share of the width rivers have at their source. It grows to the full width over sourceTaper blocks
	public float sourceTaper;
	public bool mustReachSea;		// Rivers that reach neither the sea nor another river end in their last lake, or are dropped (see WorldGenerator.PlanRiver)
	public float joinDistance;		// Blocks from the water of a river that outranks it to the middle of a river, where that river joins it (see WorldGenerator.JoinsChannel)
	public float bankStep;			// Frequency of the noise that picks the height of the banks at the water, between the shape's bankHeight
	public float shoreStep;			// Frequency of the noise that moves each shore in and out by the shape's shoreWander
	public float sourceSink;		// Most blocks the water of a NORMAL source can be deeper than 2 under its ground. The head of the path past it is left out (see ShapeRiversJob)
	public int maxNodes;			// Most nodes a path can have
	public float mountainMinGround;
	public float2 mountainDepth;
	public float2 tunnelHeadroom;
	public float tunnelRoof;
	public float tunnelMouthLength;	// Blocks before the mouth of a tunnel over which its vault flares into a cave mouth (see CarveRiversJob.CarveTunnel)
	public float tunnelMouthRoof;		// Fewest voxels of rock kept over the mouth of a tunnel
	public float tunnelMouthJitter;	// Blocks the edge and the ceiling of a tunnel's mouth move in and out by noise
	public float2 chamberRadius;
	public float gorgeWallSlope;
	public int lakeMaxPerRiver;		// Lakes a river can fill on its way. 0 turns lakes off (see SimulateRiverPathsJob)
	public float lakeTrigger;		// Blocks the ground ahead must rise over the lowest ground passed before a stalled river tries to fill the basin
	public int lakeMaxPivots;		// Widest lake, in terrain pivots (4 blocks each), without its ring
	public int lakeBudget;			// Pivots of the box of the widest lake with its ring: entries every lake gets in the pivot buffers
	public float lakeMaxOutletDrop;	// Most blocks the river leaving a lake can start below it. The lake is lowered to keep it (see ShapeRiversJob)
	public float lakeSearch;		// Standalone lakes: blocks around the source where the lowest pivot is looked for
	public float lakeMinArea;		// Smallest basin, in blocks of water, that can become a lake at all
	public float lakeMinDepth;		// Shallowest basin, in blocks of water over its lowest pivot, that can become a lake at all
	public int maxSurface;			// Highest water surface, below every plateau, whose easing rivers never look at (see WorldGenerator.CreateRiverSite)
	public float maxHalfWidth;		// Widest half width and valley width of the type's default shape and of every biome's override
	public float maxValleyWidth;
	public int pad;					// Blocks around a chunk whose river water changes it (see CarveRiversJob)
	public int maxReach;			// Farthest a changed column can be from the source of its river, horizontally
	public float joinReach;			// Farthest a node can be from the middle line of a river and still join it: joinDistance past its widest water (see RiverTypeProfile.FinishReach)
}

// Shape of the rivers of a type in a biome: the type's "shape" with the biome's overrides (see BiomeLoader.BuildRivers)
public struct RiverShapeData{
	public float2 width;
	public float widthStep;
	public SplineRef widthByErosion;	// In BiomeLoader.riverSplines
	public float widthGrowth;
	public float2 depth;
	public float depthNoise;
	public float bankSlope;
	public float bankCurve;
	public float2 bankHeight;		// [min, max] blocks the banks stand over the water at the shore
	public float levelShore;		// Share of the shore (0 to 1, roughly) that stands at bankHeight's min. The rest rises in patches between min+1 and max
	public float bedFlatness;		// 0 digs the bed as a round bowl, 1 keeps it flat across the channel down to its edges
	public float fillSlope;			// Blocks the filled ground drops per block away from the bank, where the terrain behind it is lower. 0 fills nothing
	public float shoreWander;		// Most blocks each shore moves out from the half width by noise. It moves in by as much, but never past half the half width
	public float fallHeight;		// Smallest drop that becomes a waterfall. Under ShapeRiversJob.MIN_FALL_HEIGHT there are no waterfalls
	public float fallSlope;			// Blocks the terrain must drop per block under a segment for it to become a waterfall
	public float valleyWidth;
}

// Lakes of a type in a biome: the type's "lakes" with the biome's "lake" overrides (see BiomeLoader.BuildRivers). Decided at the lowest pivot of each lake
public struct RiverLakeData{
	public float chance;			// Chance that a stalled river fills the basin instead of cutting through
	public float2 area;				// [min, max] blocks of water
	public float2 depth;			// [min, max] blocks of water over the lowest pivot
	public float maxErosion;		// Most erosion at the lowest pivot, so lakes stay on flat land
	public float2 bankHeight;		// Shores, like the river banks (see RiverShapeData)
	public float levelShore;
	public float fillSlope;
	public float bankSlope;
	public float bankCurve;
	public float valleyWidth;
}

// Riverbed of the rivers of a type in a biome: the type's "bed" with the biome's overrides (see RiverBed)
// Ice over the calm water of a type in a biome: the type's "ice" with the biome's overrides (see RiverIceProfile). Read per column biome, like the bed
public struct RiverIceData{
	public bool enabled;
	public ushort block;
	public float2 riverPatch;		// [min, max] of the patch noise where river water freezes
	public float2 lakePatch;		// [min, max] of the patch noise where lake water freezes
	public float patchStep;
}

public struct RiverBedData{
	public ushort floorBlock;
	public int depth;
	public bool hasClay;
	public ushort clayBlock;
	public float clayPatchThreshold;
	public float clayVoxelThreshold;
}
