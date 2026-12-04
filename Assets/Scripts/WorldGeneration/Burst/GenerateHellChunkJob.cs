using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Unity.Mathematics;
using Unity.Burst;
using Unity.Jobs;
using Unity.Collections;

[BurstCompile(FloatPrecision.Standard, FloatMode.Fast)]
public struct GenerateHellChunkJob: IJob{
    public ChunkPos pos;
    public NativeArray<ushort> blockData;
    public NativeArray<float> heightMap;
    public NativeArray<float> ceilingMap;

    // Noises
    [ReadOnly]
    public NativeArray<byte> baseNoise;
    [ReadOnly]
    public NativeArray<byte> erosionNoise;
    [ReadOnly]
    public NativeArray<byte> peakNoise;
    [ReadOnly]
    public NativeArray<byte> caveNoise;
    [ReadOnly]
    public NativeArray<byte> cavemaskNoise;
    [ReadOnly]
    public NativeArray<byte> temperatureNoise;
    [ReadOnly]
    public NativeArray<byte> warpNoise;

    // Generation profile (see WorldGenerationLoader)
    public HellTerrainData terrain;
    public LayerBlockData blocks;
    [ReadOnly]
    public NativeArray<float> splines;

    // Whether the decoration needs the heights around the chunk to find the fluid near it (see HellRim). Pivots outside the chunk are only sampled then
    public bool buildRim;
    public NativeArray<float> rimHeightMap;

    public void Execute(){
        GenerateHeightPivots();

        if(this.buildRim)
            BuildRimHeightMap();

        BilinearIntepolateMaps(heightMap, ceilingMap);
        ApplyMap();
        AddBedrockLayer();
    }

    public void GenerateHeightPivots(){
        TerrainSample sample;

        for(int x=0; x <= Chunk.chunkWidth; x+=4){
            for(int z=0; z <= Chunk.chunkWidth; z+=4){
                sample = TerrainShape.SampleHell(pos.x*Chunk.chunkWidth+x, pos.z*Chunk.chunkWidth+z, in this.terrain, splines, baseNoise, erosionNoise, peakNoise, temperatureNoise, warpNoise);

                heightMap[x*(Chunk.chunkWidth+1)+z] = (ushort)sample.height;
                ceilingMap[x*(Chunk.chunkWidth+1)+z] = (ushort)sample.secondary;
            }
        }
    }

    public void BilinearIntepolateMaps(NativeArray<float> map1, NativeArray<float> map2){
        int side = Chunk.chunkWidth+1;

        for(int x=0; x < Chunk.chunkWidth; x++){
            for(int z=0; z < Chunk.chunkWidth; z++){
                map1[x*side+z] = Interpolate(map1, side, x, z);
                map2[x*side+z] = Interpolate(map2, side, x, z);
            }
        }
    }

    /*
    Heights of a band of HellRim.PAD columns around the chunk, from the same world-aligned pivots the neighbouring chunks use, so they match
    the height maps of those chunks. The pivots inside the chunk are copied from the height map, so only the ring of outer pivots is sampled
    */
    public void BuildRimHeightMap(){
        int side = HellRim.Side();
        int x, z;
        TerrainSample sample;

        for(int px=0; px < side; px+=4){
            x = px - HellRim.PAD;

            for(int pz=0; pz < side; pz+=4){
                z = pz - HellRim.PAD;

                if(x >= 0 && x <= Chunk.chunkWidth && z >= 0 && z <= Chunk.chunkWidth){
                    rimHeightMap[px*side+pz] = heightMap[x*(Chunk.chunkWidth+1)+z];
                }
                else{
                    sample = TerrainShape.SampleHell(pos.x*Chunk.chunkWidth+x, pos.z*Chunk.chunkWidth+z, in this.terrain, splines, baseNoise, erosionNoise, peakNoise, temperatureNoise, warpNoise);
                    rimHeightMap[px*side+pz] = (ushort)sample.height;
                }
            }
        }

        for(int px=0; px < side-1; px++){
            for(int pz=0; pz < side-1; pz++)
                rimHeightMap[px*side+pz] = Interpolate(rimHeightMap, side, px, pz);
        }
    }

    /*
    Bilinear interpolation of a column between the pivots around it, in a map whose pivots are 4 columns apart.
    Pivots are whole heights and the weights are multiples of 1/16, so the sum is exact in any order, and every map that covers a column gets the same height
    */
    private static float Interpolate(NativeArray<float> map, int side, int x, int z){
        int px = (x/4)*4;
        int pz = (z/4)*4;
        float xInterp = (x%4)*0.25f;
        float zInterp = (z%4)*0.25f;

        return (ushort)(Mathf.RoundToInt(map[px*side+pz]*(1-xInterp)*(1-zInterp) + map[(px+4)*side+pz]*(xInterp)*(1-zInterp) + map[px*side+pz+4]*(1-xInterp)*(zInterp) + map[(px+4)*side+pz+4]*(xInterp)*(zInterp)));
    }

    public void ApplyMap(){
        for(int x=0; x < Chunk.chunkWidth; x++){
            for(int z=0; z < Chunk.chunkWidth; z++){
                for(int y=0; y < Chunk.chunkDepth; y++){ 
                    if(y >= heightMap[x*(Chunk.chunkWidth+1)+z] && y < ceilingMap[x*(Chunk.chunkWidth+1)+z])
                        blockData[x*Chunk.chunkWidth*Chunk.chunkDepth+y*Chunk.chunkWidth+z] = 0;
                    else
                        blockData[x*Chunk.chunkWidth*Chunk.chunkDepth+y*Chunk.chunkWidth+z] = this.blocks.fill;
                }
            }
        } 
    }

    public void AddBedrockLayer(){
        int index;

        if(!this.blocks.hasBedrock)
            return;

        for(int x=0; x < Chunk.chunkWidth; x++){
            for(int z=0; z < Chunk.chunkWidth; z++){
                index = x*Chunk.chunkWidth*Chunk.chunkDepth+this.blocks.bedrockHeight*Chunk.chunkWidth+z;

                blockData[index] = this.blocks.bedrock;
            }
        }
    }
}