using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Unity.Mathematics;
using Unity.Burst;
using Unity.Jobs;
using Unity.Collections;

[BurstCompile(FloatPrecision.Standard, FloatMode.Fast)]
public struct GenerateUndergroundChunkJob: IJobParallelFor{
    public ChunkPos pos;

    [NativeDisableParallelForRestriction]
    public NativeArray<ushort> blockData;
    [NativeDisableParallelForRestriction]
    public NativeArray<ushort> stateData;
    [NativeDisableParallelForRestriction]
    public NativeArray<ushort> hpData;
    [NativeDisableParallelForRestriction]
    public NativeArray<float> heightMap;

    public bool pregen;

    // Noises
    [ReadOnly]
    public NativeArray<byte> caveNoise;
    [ReadOnly]
    public NativeArray<byte> cavemaskNoise;
    [ReadOnly]
    public NativeArray<byte> peakNoise;

    // Generation profile (see WorldGenerationLoader)
    public TunnelData tunnels;
    public LayerBlockData blocks;

    public void Execute(int index){
        GenerateUnderground(index);
    }

    // Carves noise tunnels: voxels whose cave noise falls in a band around bandCenter are dug. The band widens where the peak noise is high
    public void GenerateUnderground(int x){
        float base_;
        float mask, peak;
        float minMask, maxMask;
        int wx = pos.x*Chunk.chunkWidth+x;
        int wz;

        for(int z=0; z < Chunk.chunkWidth; z++){ 
            wz = pos.z*Chunk.chunkWidth+z;

            for(int y=Chunk.chunkDepth-1; y >= 0; y--){
                base_ = TransformOctaves(NoiseMaker.Noise3D(wx*tunnels.cave.step1, y*tunnels.cave.yStep1, wz*tunnels.cave.step1, caveNoise), NoiseMaker.Noise3D(wx*tunnels.cave.step2, y*tunnels.cave.yStep2, wz*tunnels.cave.step2, caveNoise), tunnels.cave.spread);
                mask = Normalize(NoiseMaker.NoiseMask(wx*tunnels.maskStep, y*tunnels.maskYStep, wz*tunnels.maskStep, cavemaskNoise));
                peak = NormalizePeak(TransformOctaves(NoiseMaker.Noise3D(wx*tunnels.peak.step1, y*tunnels.peak.yStep1, wz*tunnels.peak.step1, peakNoise), NoiseMaker.Noise3D(wx*tunnels.peak.step2, y*tunnels.peak.yStep2, wz*tunnels.peak.step2, peakNoise), tunnels.peak.spread), tunnels.peakLogBase);
            
                minMask = tunnels.bandCenter - peak*tunnels.bandWidth;
                maxMask = tunnels.bandCenter + peak*tunnels.bandWidth;

                if(base_ <= maxMask && base_ >= minMask && mask >= tunnels.maskThreshold)
                    blockData[x*Chunk.chunkWidth*Chunk.chunkDepth+y*Chunk.chunkWidth+z] = 0;
                else
                    blockData[x*Chunk.chunkWidth*Chunk.chunkDepth+y*Chunk.chunkWidth+z] = this.blocks.fill;
            }
            SetHeightMapData(x, z);
        }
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

    private float Normalize(float x){
        return (x+1)/2f;
    }

    private float NormalizePeak(float x, float logBase){
        return Mathf.Clamp(Mathf.Log(((x+1)/2f) + 1, logBase), 0f, 1f);
    }
}