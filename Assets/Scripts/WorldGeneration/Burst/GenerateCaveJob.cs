using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Unity.Mathematics;
using Unity.Burst;
using Unity.Jobs;
using Unity.Collections;


[BurstCompile(FloatPrecision.Standard, FloatMode.Fast)]
public struct GenerateCaveJob : IJobParallelFor{
    [ReadOnly]
    public ChunkPos pos;

    [NativeDisableParallelForRestriction]
    public NativeArray<ushort> blockData;
    [NativeDisableParallelForRestriction]
    public NativeArray<ushort> stateData;
    [NativeDisableParallelForRestriction]
    public NativeArray<float> heightMap;

    [ReadOnly]
    public NativeArray<byte> caveNoise;
    [ReadOnly]
    public NativeArray<byte> cavemaskNoise;

    // Generation profile (see WorldGenerationLoader)
    public CaveData caves;
    public LayerBlockData blocks;
    [ReadOnly]
    public NativeArray<ushort> blockBuffer;

    public void Execute(int index){
        GenerateNoiseTunnel(index);
    }

    // Digs the voxels whose cave noise falls between the cave limits, where the cave mask allows
    public void GenerateNoiseTunnel(int x){
        float val;
        int wx = pos.x*Chunk.chunkWidth+x;
        int wz;

        for(int z=0; z < Chunk.chunkWidth; z++){ 
            wz = pos.z*Chunk.chunkWidth+z;

            for(int y=(int)heightMap[x*(Chunk.chunkWidth+1)+z]+caves.topOffset; y > caves.bottomLimit; y--){
                if(IsKeptAway(blockData[x*Chunk.chunkWidth*Chunk.chunkDepth+y*Chunk.chunkWidth+z])){
                    continue;
                }

                if(y < Chunk.chunkDepth-1){
                    if(IsKeptAway(blockData[x*Chunk.chunkWidth*Chunk.chunkDepth+(y+1)*Chunk.chunkWidth+z])){
                        continue;
                    }
                }

                if(NoiseMaker.NoiseMask(wx*caves.maskStep, y*caves.maskYStep, wz*caves.maskStep, cavemaskNoise) < caves.maskThreshold)
                    continue;

                val = TransformOctaves(NoiseMaker.Noise3D(wx*caves.cave.step1, y*caves.cave.yStep1, wz*caves.cave.step2, caveNoise), NoiseMaker.Noise3D(wx*caves.cave.step2, y*caves.cave.yStep2, wz*caves.cave.step1, caveNoise), caves.cave.spread);
            

                if(caves.lowerLimit <= val && val <= caves.upperLimit){
                    blockData[x*Chunk.chunkWidth*Chunk.chunkDepth+y*Chunk.chunkWidth+z] = 0;
                    stateData[x*Chunk.chunkWidth*Chunk.chunkDepth+y*Chunk.chunkWidth+z] = 0;
                }
            }
            
            if(caves.updateHeightMap)
                SetHeightMapData(x, z);
        }
    }

    // Caves never dig into or right below these voxels, so seas and lava lakes don't drain into them
    private bool IsKeptAway(ushort block){
        for(int i=0; i < caves.keepAwayCount; i++){
            if(blockBuffer[caves.keepAwayOffset + i] == block)
                return true;
        }
        return false;
    }

    private void SetHeightMapData(int x, int z){
        for(int y = Chunk.chunkDepth-1; y > 0; y--){
            if(blockData[x*Chunk.chunkWidth*Chunk.chunkDepth+y*Chunk.chunkWidth+z] != 0 && blockData[x*Chunk.chunkWidth*Chunk.chunkDepth+y*Chunk.chunkWidth+z] != this.blocks.fluid){
                heightMap[x*(Chunk.chunkWidth+1)+z] = y+1;
                return;
            }
        }            
    }

    // Calculates the cumulative distribution function of a Normal Distribution
    private float TransformOctaves(float a, float b, float spread){
        float c = (a+b)/2f;

        return (2f/(1f + Mathf.Exp(-c*spread)))-1;
    }
}