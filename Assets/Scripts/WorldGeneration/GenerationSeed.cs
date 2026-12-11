using UnityEngine;

/*
Seed dependent noise of the world: the permutation table of every noise map and the climate offsets, plus the steps of the noises that
aren't part of world generation profiles (structure placement, biome border blending, weather and wind).
Terrain, cave and decoration settings live in the generation and biome profiles (see WorldGenerationLoader and BiomeLoader)
*/
public static class GenerationSeed
{
    public static int seed;

    public static int multiplier = 19;

    // Permutation tables
    public static byte[] baseNoise = new byte[257];
    public static byte[] erosionNoise = new byte[257];
    public static byte[] peakNoise = new byte[257];
    public static byte[] temperatureNoise = new byte[257];
    public static byte[] humidityNoise = new byte[257];
    public static byte[] patchNoise = new byte[257];
    public static byte[] caveNoise = new byte[257];
    public static byte[] cavemaskNoise = new byte[257];
    // Warps biome borders (see BiomeBlend)
    public static byte[] blendNoise = new byte[257];
    // Domain warping of the Surface, Hell and Core terrain (see TerrainShape)
    public static byte[] warpNoise = new byte[257];
    // Rock deposits of the Surface and Underground (see GenerateRocksJob)
    public static byte[] rockNoise = new byte[257];
    public static byte[] weatherNoise = new byte[257];
    // River Noise: width, depth and meanders of the rivers (see SimulateRiverPathsJob and ShapeRiversJob)
    public static byte[] riverNoise = new byte[257];

    // Climate offsets, so temperature and humidity don't line up with the other noise maps
    public static readonly float[] temperatureOffsetX = new float[1];
    public static readonly float[] temperatureOffsetY = new float[1];
    public static readonly float[] humidityOffsetX = new float[1];
    public static readonly float[] humidityOffsetY = new float[1];

    // Patch Noise
    public static readonly float patchNoiseStep1 = 0.1121f;
    public static readonly float patchNoiseStep2 = 0.0799f;
    public static readonly float patchNoiseStep3 = 1.279f;
    public static readonly float patchNoiseStep4 = 0.1427f;
    public static readonly float patchNoiseStep5 = 0.0431f;
    public static readonly float patchMultStep = 1.73f;
    public static readonly float patchRandomStep = 1.3839f;
    public static readonly float patchRandomStep2 = 0.4217f;

    // Blend Noise: warps biome borders (see BiomeBlend)
    public static readonly float blendWarpStep1 = 0.03f;
    public static readonly float blendWarpStep2 = 0.061f;

    // Weather Noise
    public static readonly float weatherNoiseStep = 0.0021f;
    public static readonly float weatherDayStep = 0.17f;
    public static readonly float fogNoiseStep = 0.0002f;
    public static readonly float weatherSeedStep = 0.0019f;
    // Wind seed rows: pick each wind noise's row from the World Seed (see GlobalWindHandler)
    public static readonly float windDirectionSeedStep = 0.3137f;
    public static readonly float windDriftSeedStep = 0.179f;
    public static readonly float windStrengthSeedStep = 0.279f;
    public static readonly float windNoiseStep3 = 0.00017f;
    public static readonly float windCloudStep = 0.071f;
    public static readonly float windCloudOrientStep = 0.021f;
    public static void Initialize(int sed){
        seed = sed;

        World.SetRNG(seed);

        // Base Noise
        for(int i=0; i < 256; i++){
            baseNoise[i] = (byte)World.NextRandom(0, 256);
        }
        baseNoise[256] = baseNoise[0];

        // Erosion Noise
        World.SetRNG((seed << 2) + 3);
        for(int i=0; i < 256; i++){
            erosionNoise[i] = (byte)World.NextRandom(0, 256);
        }
        erosionNoise[256] = erosionNoise[0];

        // Peak Noise
        World.SetRNG((int)((seed >> 2) | 0xc0000000));
        for(int i=0; i < 256; i++){
            peakNoise[i] = (byte)World.NextRandom(0, 256);
        }
        peakNoise[256] = peakNoise[0];

        // Temperature Noise
        World.SetRNG((int)((seed >> 1) | 0x80000000));
        for(int i=0; i < 256; i++){
            temperatureNoise[i] = (byte)World.NextRandom(0, 256);
        }
        temperatureNoise[256] = temperatureNoise[0];
        temperatureOffsetX[0] = World.NextFloat() * multiplier;
        temperatureOffsetY[0] = World.NextFloat() * multiplier;

        // Humidity Noise
        World.SetRNG(seed);
        for(int i=0; i < 256; i++){
            humidityNoise[i] = (byte)World.NextRandom(0, 256);
        }
        humidityNoise[256] = humidityNoise[0];
        humidityOffsetX[0] = World.NextFloat() * multiplier;
        humidityOffsetY[0] = World.NextFloat() * multiplier;

        // Patch Noise
        World.SetRNG(seed);
        for(int i=0; i < 256; i++){
            patchNoise[i] = (byte)World.NextRandom(0, 256);
        }
        patchNoise[256] = patchNoise[0];

        // Cave Noise
        World.SetRNG(~seed);
        for(int i=0; i < 256; i++){
            caveNoise[i] = (byte)World.NextRandom(0, 256);
        }
        caveNoise[256] = caveNoise[0];

        // Cave Noise
        World.SetRNG(seed*5+48);
        for(int i=0; i < 256; i++){
            cavemaskNoise[i] = (byte)World.NextRandom(0, 256);
        }
        cavemaskNoise[256] = cavemaskNoise[0];

        // Weather Noise
        World.SetRNG(~seed ^ 0x7AAAAAAA);
        for(int i=0; i < 256; i++){
            weatherNoise[i] = (byte)World.NextRandom(0, 256);
        }
        weatherNoise[256] = weatherNoise[0];        

        // Blend Noise
        World.SetRNG(seed ^ 0x2545F491);
        for(int i=0; i < 256; i++){
            blendNoise[i] = (byte)World.NextRandom(0, 256);
        }
        blendNoise[256] = blendNoise[0];

        // Rock Noise
        World.SetRNG(seed ^ 0x3C6EF372);
        for(int i=0; i < 256; i++){
            rockNoise[i] = (byte)World.NextRandom(0, 256);
        }
        rockNoise[256] = rockNoise[0];

        // Warp Noise
        World.SetRNG(seed ^ 0x5BD1E995);
        for(int i=0; i < 256; i++){
            warpNoise[i] = (byte)World.NextRandom(0, 256);
        }
        warpNoise[256] = warpNoise[0];

        // River Noise. Last, with its own seed, so none of the tables above change
        World.SetRNG(seed ^ 0x1B873593);
        for(int i=0; i < 256; i++){
            riverNoise[i] = (byte)World.NextRandom(0, 256);
        }
        riverNoise[256] = riverNoise[0];
    }
}
