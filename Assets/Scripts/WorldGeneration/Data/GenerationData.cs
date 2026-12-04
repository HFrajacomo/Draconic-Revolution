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

// Noise tunnels that carve the Underground
public struct TunnelData{
	public Noise3DData cave;
	public float maskStep;
	public float maskYStep;
	public float maskThreshold;
	public Noise3DData peak;
	public float peakLogBase;
	public float bandCenter;
	public float bandWidth;
}

// Caves dug after decoration on Surface and Hell
public struct CaveData{
	public bool enabled;
	public Noise3DData cave;
	public float maskStep;
	public float maskYStep;
	public float maskThreshold;
	public float lowerLimit;
	public float upperLimit;
	public int bottomLimit;
	public int topOffset;
	public bool updateHeightMap;
	public int keepAwayOffset;		// Blocks caves never dig into or below, in the generation block buffer
	public int keepAwayCount;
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
