using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Unity.Mathematics;
using Unity.Burst;
using Unity.Jobs;
using Unity.Collections;

[BurstCompile(FloatPrecision.Standard, FloatMode.Fast)]
public struct GenerateSurfaceChunkJob: IJob{
    public int chunkX;
    public int chunkZ;
    public NativeArray<ushort> blockData;
    public NativeArray<float> heightMap;
    // Height map of the terrain alone, kept before outcrops and caves change the height map (see Structure.belowGround)
    public NativeArray<float> groundMap;

    // Generation profile (see WorldGenerationLoader)
    public SurfaceTerrainData terrain;
    public LayerBlockData blocks;
    [ReadOnly]
    public NativeArray<float> splines;

    // Biomes around the chunk and the plateau of every biome (see SurfacePlateau)
    public BiomeNeighborhood biomes;
    [ReadOnly]
    public NativeArray<PlateauData> plateaus;

    // Noises
    [ReadOnly]
    public NativeArray<byte> baseNoise;
    [ReadOnly]
    public NativeArray<byte> erosionNoise;
    [ReadOnly]
    public NativeArray<byte> peakNoise;
    [ReadOnly]
    public NativeArray<byte> warpNoise;

    public void Execute(){
        BuildHeightMap(this.chunkX, this.chunkZ, this.heightMap, in this.terrain, this.splines, this.baseNoise, this.erosionNoise, this.peakNoise, this.warpNoise, in this.biomes, this.plateaus);
        ApplyMap(this.terrain.seaLevel);
    }

    // Height map of a Surface chunk. Also used outside of the job to predict the terrain of chunks that weren't generated (WorldGenerator.PredictSurfaceHeightMap)
    public static void BuildHeightMap(int chunkX, int chunkZ, NativeArray<float> heightMap, in SurfaceTerrainData terrain, NativeArray<float> splines, NativeArray<byte> baseNoise, NativeArray<byte> erosionNoise, NativeArray<byte> peakNoise, NativeArray<byte> warpNoise, in BiomeNeighborhood biomes, NativeArray<PlateauData> plateaus){
        GeneratePivots(chunkX, chunkZ, heightMap, in terrain, splines, baseNoise, erosionNoise, peakNoise, warpNoise, in biomes, plateaus);
        BilinearIntepolateMap(heightMap);
    }

    // The plateaus of the biomes flatten the pivots, so the interpolation between them gives flat tops
    private static void GeneratePivots(int chunkX, int chunkZ, NativeArray<float> heightMap, in SurfaceTerrainData terrain, NativeArray<float> splines, NativeArray<byte> baseNoise, NativeArray<byte> erosionNoise, NativeArray<byte> peakNoise, NativeArray<byte> warpNoise, in BiomeNeighborhood biomes, NativeArray<PlateauData> plateaus){
        TerrainSample sample;
        float height;

        for(int x=0; x <= Chunk.chunkWidth; x+=4){
            for(int z=0; z <= Chunk.chunkWidth; z+=4){
                sample = TerrainShape.SampleSurface(chunkX*Chunk.chunkWidth+x, chunkZ*Chunk.chunkWidth+z, in terrain, splines, baseNoise, erosionNoise, peakNoise, warpNoise);

                height = SurfacePlateau.Apply(sample.height, chunkX*Chunk.chunkWidth+x, chunkZ*Chunk.chunkWidth+z, chunkX, chunkZ, in biomes, plateaus);
                heightMap[x*(Chunk.chunkWidth+1)+z] = (ushort)(Mathf.CeilToInt(height));
            }
        }
    }
    

    private static void BilinearIntepolateMap(NativeArray<float> heightMap){
        int xIndex, zIndex;
        float xInterp, zInterp;

        for(int x=0; x < Chunk.chunkWidth; x++){
            xIndex = x/4;
            xInterp = (x%4)*0.25f;

            for(int z=0; z < Chunk.chunkWidth; z++){
                zIndex = z/4;
                zInterp = (z%4)*0.25f;

                heightMap[x*(Chunk.chunkWidth+1)+z] = (ushort)(Mathf.RoundToInt(heightMap[xIndex*4*(Chunk.chunkWidth+1)+zIndex*4]*(1-xInterp)*(1-zInterp) + heightMap[(xIndex+1)*4*(Chunk.chunkWidth+1)+zIndex*4]*(xInterp)*(1-zInterp) + heightMap[xIndex*4*(Chunk.chunkWidth+1)+(zIndex+1)*4]*(1-xInterp)*(zInterp) + heightMap[(xIndex+1)*4*(Chunk.chunkWidth+1)+(zIndex+1)*4]*(xInterp)*(zInterp)));
            }
        }
    }

    public void ApplyMap(int waterLevel){
        for(int x=0; x < Chunk.chunkWidth; x++){
            for(int z=0; z < Chunk.chunkWidth; z++){
                groundMap[x*(Chunk.chunkWidth+1)+z] = heightMap[x*(Chunk.chunkWidth+1)+z];

                for(int y=0; y < Chunk.chunkDepth; y++){
                    if(y >= heightMap[x*(Chunk.chunkWidth+1)+z]){
                        if(y <= waterLevel){
                            blockData[x*Chunk.chunkWidth*Chunk.chunkDepth+y*Chunk.chunkWidth+z] = this.blocks.fluid;
                        }
                        else
                            blockData[x*Chunk.chunkWidth*Chunk.chunkDepth+y*Chunk.chunkWidth+z] = 0;
                    } 
                    else
                        blockData[x*Chunk.chunkWidth*Chunk.chunkDepth+y*Chunk.chunkWidth+z] = this.blocks.fill;
                }
            }
        } 
    }
}