using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Unity.Collections;

public static class NoiseMaker
{

    public static float Noise1D(float x, NativeArray<byte> noiseMap)
    {
        int X = Mathf.FloorToInt(x) & 0xff;
        x -= Mathf.Floor(x);
        float u = Fade(x);

        return Lerp(u, Grad(noiseMap[X], x), Grad(noiseMap[X+1], x-1)) * 2;
    }

    public static float PatchNoise1D(float x, NativeArray<byte> noiseMap){
        int X = Mathf.FloorToInt(x) & 0xff;
        x -= Mathf.Floor(x);
        float u = Fade(x);

        return Lerp(u, Grad(noiseMap[X], x), Grad(noiseMap[X+1], x-1));
    }

    public static float PatchNoise1D(float x){
        int X = Mathf.FloorToInt(x) & 0xff;
        x -= Mathf.Floor(x);
        float u = Fade(x);

        return Lerp(u, Grad(GenerationSeed.patchNoise[X], x), Grad(GenerationSeed.patchNoise[X+1], x-1));
    }

    public static float NormalizedWeatherNoise1D(float x){
        int X = Mathf.FloorToInt(x) & 0xff;
        x -= Mathf.Floor(x);
        float u = Fade(x);

        return Normalize(Lerp(u, Grad(GenerationSeed.weatherNoise[X], x), Grad(GenerationSeed.weatherNoise[X+1], x-1)));
    }

    public static float WeatherNoise(float x, float y){
        int X = Mathf.FloorToInt(x) & 0xff;
        int Y = Mathf.FloorToInt(y) & 0xff;
        x -= Mathf.Floor(x);
        y -= Mathf.Floor(y);

        float u = Fade(x);
        float v = Fade(y);

        int A = (GenerationSeed.weatherNoise[X  ] + Y) & 0xff;
        int B = (GenerationSeed.weatherNoise[X+1] + Y) & 0xff;
        return Lerp(v, Lerp(u, Grad(GenerationSeed.weatherNoise[A  ], x, y  ), Grad(GenerationSeed.weatherNoise[B  ], x-1, y  )),
                       Lerp(u, Grad(GenerationSeed.weatherNoise[A+1], x, y-1), Grad(GenerationSeed.weatherNoise[B+1], x-1, y-1)));
    }

    // Deterministic uniform roll in [0, 1) for a weather time window, derived from the synced World Seed
    public static float WeatherRoll(int window){
        unchecked{
            uint h = ((uint)World.worldSeed * 0x9E3779B1u) ^ (uint)window;
            h ^= h >> 16;
            h *= 0x7FEB352Du;
            h ^= h >> 15;
            h *= 0x846CA68Bu;
            h ^= h >> 16;
            return (h >> 8) * (1f/16777216f);
        }
    }

    // Deterministic uniform roll in [0, 1) for a wind gust slot (see GlobalWindHandler). Its own salt keeps it apart from the rain windows of WeatherRoll
    public static float WindRoll(int slot, int channel){
        unchecked{
            uint h = ((uint)World.worldSeed * 0x9E3779B1u) ^ 0x57A1D5EDu;
            h ^= (uint)slot * 0x85EBCA77u;
            h ^= (uint)channel * 0xC2B2AE3Du;
            h ^= h >> 16;
            h *= 0x7FEB352Du;
            h ^= h >> 15;
            h *= 0x846CA68Bu;
            h ^= h >> 16;
            return (h >> 8) * (1f/16777216f);
        }
    }

    public static float PatchNoise2D(float x, float y, NativeArray<byte> noiseMap){
        int X = Mathf.FloorToInt(x) & 0xff;
        int Y = Mathf.FloorToInt(y) & 0xff;
        x -= Mathf.Floor(x);
        y -= Mathf.Floor(y);

        float u = Fade(x);
        float v = Fade(y);

        int A = (noiseMap[X  ] + Y) & 0xff;
        int B = (noiseMap[X+1] + Y) & 0xff;
        return Lerp(v, Lerp(u, Grad(noiseMap[A  ], x, y  ), Grad(noiseMap[B  ], x-1, y  )),
                       Lerp(u, Grad(noiseMap[A+1], x, y-1), Grad(noiseMap[B+1], x-1, y-1)));
    }

    public static float NormalizedPatchNoise1D(float x)
    {
        int X = Mathf.FloorToInt(x) & 0xff;
        x -= Mathf.Floor(x);
        float u = Fade(x);

        return Normalize(Lerp(u, Grad(GenerationSeed.patchNoise[X], x), Grad(GenerationSeed.patchNoise[X+1], x-1)));
    }

    public static float NormalizedPatchNoise2D(float x, float y){
        int X = Mathf.FloorToInt(x) & 0xff;
        int Y = Mathf.FloorToInt(y) & 0xff;
        x -= Mathf.Floor(x);
        y -= Mathf.Floor(y);

        float u = Fade(x);
        float v = Fade(y);

        int A = (GenerationSeed.patchNoise[X  ] + Y) & 0xff;
        int B = (GenerationSeed.patchNoise[X+1] + Y) & 0xff;
        return Normalize(Lerp(v, Lerp(u, Grad(GenerationSeed.patchNoise[A  ], x, y  ), Grad(GenerationSeed.patchNoise[B  ], x-1, y  )),
                       Lerp(u, Grad(GenerationSeed.patchNoise[A+1], x, y-1), Grad(GenerationSeed.patchNoise[B+1], x-1, y-1))));
    }

    public static float Noise2D(float x, float y, NativeArray<byte> noiseMap)
    {
        int X = Mathf.FloorToInt(x) & 0xff;
        int Y = Mathf.FloorToInt(y) & 0xff;
        x -= Mathf.Floor(x);
        y -= Mathf.Floor(y);

        float u = Fade(x);
        float v = Fade(y);

        int A = (noiseMap[X  ] + Y) & 0xff;
        int B = (noiseMap[X+1] + Y) & 0xff;
        return Lerp(v, Lerp(u, Grad(noiseMap[A  ], x, y  ), Grad(noiseMap[B  ], x-1, y  )),
                       Lerp(u, Grad(noiseMap[A+1], x, y-1), Grad(noiseMap[B+1], x-1, y-1)));
        
    }

    public static float Noise3D(float x, float y, float z, NativeArray<byte> noiseMap)
    {
        int X = Mathf.FloorToInt(x) & 0xff;
        int Y = Mathf.FloorToInt(y) & 0xff;
        int Z = Mathf.FloorToInt(z) & 0xff;
        x -= Mathf.Floor(x);
        y -= Mathf.Floor(y);
        z -= Mathf.Floor(z);
        float u = Fade(x);
        float v = Fade(y);
        float w = Fade(z);
      
        int A  = (noiseMap[X  ] + Y) & 0xff;
        int B  = (noiseMap[X+1] + Y) & 0xff;
        int AA = (noiseMap[A  ] + Z) & 0xff;
        int BA = (noiseMap[B  ] + Z) & 0xff;
        int AB = (noiseMap[A+1] + Z) & 0xff;
        int BB = (noiseMap[B+1] + Z) & 0xff;
        return Lerp(w, Lerp(v, Lerp(u, Grad(noiseMap[AA  ], x, y  , z  ), Grad(noiseMap[BA  ], x-1, y  , z  )),
                               Lerp(u, Grad(noiseMap[AB  ], x, y-1, z  ), Grad(noiseMap[BB  ], x-1, y-1, z  ))),
                       Lerp(v, Lerp(u, Grad(noiseMap[AA+1], x, y  , z-1), Grad(noiseMap[BA+1], x-1, y  , z-1)),
                               Lerp(u, Grad(noiseMap[AB+1], x, y-1, z-1), Grad(noiseMap[BB+1], x-1, y-1, z-1))));
    }

    public static float Noise3DNormalized(float x, float y, float z, NativeArray<byte> noiseMap)
    {
        int X = Mathf.FloorToInt(x) & 0xff;
        int Y = Mathf.FloorToInt(y) & 0xff;
        int Z = Mathf.FloorToInt(z) & 0xff;
        x -= Mathf.Floor(x);
        y -= Mathf.Floor(y);
        z -= Mathf.Floor(z);
        float u = Fade(x);
        float v = Fade(y);
        float w = Fade(z);
      
        int A  = (noiseMap[X  ] + Y) & 0xff;
        int B  = (noiseMap[X+1] + Y) & 0xff;
        int AA = (noiseMap[A  ] + Z) & 0xff;
        int BA = (noiseMap[B  ] + Z) & 0xff;
        int AB = (noiseMap[A+1] + Z) & 0xff;
        int BB = (noiseMap[B+1] + Z) & 0xff;
        return Normalize(Lerp(w, Lerp(v, Lerp(u, Grad(noiseMap[AA  ], x, y  , z  ), Grad(noiseMap[BA  ], x-1, y  , z  )),
                               Lerp(u, Grad(noiseMap[AB  ], x, y-1, z  ), Grad(noiseMap[BB  ], x-1, y-1, z  ))),
                       Lerp(v, Lerp(u, Grad(noiseMap[AA+1], x, y  , z-1), Grad(noiseMap[BA+1], x-1, y  , z-1)),
                               Lerp(u, Grad(noiseMap[AB+1], x, y-1, z-1), Grad(noiseMap[BB+1], x-1, y-1, z-1)))));
    }

    public static float NoiseMask(float x, float y, float z, NativeArray<byte> noiseMap)
    {
        int X = Mathf.FloorToInt(x) & 0xff;
        int Y = Mathf.FloorToInt(y) & 0xff;
        int Z = Mathf.FloorToInt(z) & 0xff;
        x -= Mathf.Floor(x);
        y -= Mathf.Floor(y);
        z -= Mathf.Floor(z);
        float u = Fade(x);
        float v = Fade(y);
        float w = Fade(z);
      
        int A  = (noiseMap[X  ] + Y) & 0xff;
        int B  = (noiseMap[X+1] + Y) & 0xff;
        int AA = (noiseMap[A  ] + Z) & 0xff;
        int BA = (noiseMap[B  ] + Z) & 0xff;
        int AB = (noiseMap[A+1] + Z) & 0xff;
        int BB = (noiseMap[B+1] + Z) & 0xff;
        return Lerp(w, Lerp(v, Lerp(u, Grad(noiseMap[AA  ], x, y  , z  ), Grad(noiseMap[BA  ], x-1, y  , z  )),
                               Lerp(u, Grad(noiseMap[AB  ], x, y-1, z  ), Grad(noiseMap[BB  ], x-1, y-1, z  ))),
                       Lerp(v, Lerp(u, Grad(noiseMap[AA+1], x, y  , z-1), Grad(noiseMap[BA+1], x-1, y  , z-1)),
                               Lerp(u, Grad(noiseMap[AB+1], x, y-1, z-1), Grad(noiseMap[BB+1], x-1, y-1, z-1))));
    }

    private static float Fade(float t)
    {
        return t * t * t * (t * (t * 6 - 15) + 10);
    }

    private static float Lerp(float t, float a, float b)
    {
        return a + t * (b - a);
    }

    private static float Grad(int hash, float x)
    {
        return (hash & 1) == 0 ? x : -x;
    }

    private static float Grad(int hash, float x, float y)
    {
        return ((hash & 1) == 0 ? x : -x) + ((hash & 2) == 0 ? y : -y);
    }

    private static float Grad(int hash, float x, float y, float z)
    {
        int h = hash & 15;
        float u = h < 8 ? x : y;
        float v = h < 4 ? y : (h == 12 || h == 14 ? x : z);
        return ((h & 1) == 0 ? u : -u) + ((h & 2) == 0 ? v : -v);
    }

    private static float Normalize(float x){
        return (1 + x)/2;
    }
}
