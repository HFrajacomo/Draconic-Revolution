using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Unity.Jobs;
using Unity.Collections;
using Unity.Mathematics;
using Unity.Burst;
using Random = System.Random;
using System.IO;
using System.Text;


public class WorldGenerator
{
	// World Gen Settings
	public int worldSeed;
	public ChunkLoader_Server cl;

    // RNG elements
    private Random rng;
    private int iteration = 0;

	// Cached Data
    private float[] cacheHeightMap = new float[(Chunk.chunkWidth+1)*(Chunk.chunkWidth+1)];
    private float[] cacheBiomeValues = new float[ClimateBox.DIMENSIONS];

    // Generation Slots. Each one generates a chunk, so chunks can be generated in parallel
    private GenerationSlot[] slots;

    // Biome of every chunk position that was already evaluated, keyed by (x, z, layer)
    private Dictionary<int3, byte> biomeCache = new Dictionary<int3, byte>();
    private static readonly int BIOME_CACHE_LIMIT = 16384;

    // Native Noise Maps
    private NativeArray<byte> baseMap;
    private NativeArray<byte> erosionMap;
    private NativeArray<byte> peakMap;
    private NativeArray<byte> temperatureMap;
    private NativeArray<byte> humidityMap;
    private NativeArray<byte> patchMap;
    private NativeArray<byte> caveMap;
    private NativeArray<byte> maskMap;
    private NativeArray<byte> blendMap;
    private NativeArray<byte> warpMap;

    // Biome borders of the chunk whose structures are being generated
    private BiomeNeighborhood structureNeighborhood;
    private bool blendStructures = false;

    // Predicted Surface height map, reused by every prediction (see PredictSurfaceHeightMap)
    private NativeArray<float> predictedHeightMap;


    public WorldGenerator(int worldSeed, ChunkLoader_Server reference){
    	this.worldSeed = worldSeed;
    	this.cl = reference;

        CreateNoiseMaps();
        SetupGeneration();
    }

    public WorldGenerator(int seed){
        this.worldSeed = seed;

        CreateNoiseMaps();
        SetupGeneration();
    }

    private void CreateNoiseMaps(){
        baseMap = new NativeArray<byte>(GenerationSeed.baseNoise, Allocator.Persistent);
        erosionMap = new NativeArray<byte>(GenerationSeed.erosionNoise, Allocator.Persistent);
        peakMap = new NativeArray<byte>(GenerationSeed.peakNoise, Allocator.Persistent);
        temperatureMap = new NativeArray<byte>(GenerationSeed.temperatureNoise, Allocator.Persistent);
        humidityMap = new NativeArray<byte>(GenerationSeed.humidityNoise, Allocator.Persistent);
        patchMap = new NativeArray<byte>(GenerationSeed.patchNoise, Allocator.Persistent);
        caveMap = new NativeArray<byte>(GenerationSeed.caveNoise, Allocator.Persistent);
        maskMap = new NativeArray<byte>(GenerationSeed.cavemaskNoise, Allocator.Persistent);
        blendMap = new NativeArray<byte>(GenerationSeed.blendNoise, Allocator.Persistent);
        warpMap = new NativeArray<byte>(GenerationSeed.warpNoise, Allocator.Persistent);
    }

    private void SetupGeneration(){
        this.slots = new GenerationSlot[Constants.SERVER_GENERATION_BATCH];

        for(int i=0; i < this.slots.Length; i++)
            this.slots[i] = new GenerationSlot();
    }

    public int GetSlotCount(){return this.slots.Length;}
    public GenerationSlot GetSlot(int index){return this.slots[index];}

    public void DestroyNativeMemory(){
        if(this.slots != null){
            for(int i=0; i < this.slots.Length; i++)
                this.slots[i].Dispose();

            this.slots = null;
        }

        this.baseMap.Dispose();
        this.erosionMap.Dispose();
        this.peakMap.Dispose();
        this.temperatureMap.Dispose();
        this.humidityMap.Dispose();
        this.patchMap.Dispose();
        this.caveMap.Dispose();
        this.maskMap.Dispose();
        this.blendMap.Dispose();
        this.warpMap.Dispose();

        if(this.predictedHeightMap.IsCreated)
            this.predictedHeightMap.Dispose();
    }

    /*
    Height map a Surface chunk gets when generated, without generating it: the ground of a column is its height-1 and the fluid fills
    every voxel from its height up to the sea level. Caves, decoration and structures aren't predicted.
    The returned array is indexed by x*(Chunk.chunkWidth+1)+z and is reused by every call, so it must be consumed before calling this again
    */
    public NativeArray<float> PredictSurfaceHeightMap(int chunkX, int chunkZ){
        if(!this.predictedHeightMap.IsCreated)
            this.predictedHeightMap = new NativeArray<float>((Chunk.chunkWidth+1)*(Chunk.chunkWidth+1), Allocator.Persistent);

        GenerateSurfaceChunkJob.BuildHeightMap(chunkX, chunkZ, this.predictedHeightMap, in WorldGenerationLoader.surface, WorldGenerationLoader.splines, this.baseMap, this.erosionMap, this.peakMap, this.warpMap);

        return this.predictedHeightMap;
    }

    // Whether the decoration of a Surface chunk may cover its submerged columns with a collidable block, like frozen seas (SEA_SURFACE rules)
    public bool CanCoverSea(int chunkX, int chunkZ){
        ChunkPos pos = new ChunkPos(chunkX, chunkZ, ChunkDepthID.SURFACE);

        // Blended borders may give columns the biome of any neighbor
        if(!WorldGenerationLoader.BlendsBiomeBorders(ChunkDepthID.SURFACE))
            return BiomeCoversSea(GetBiome(chunkX, chunkZ, ChunkDepthID.SURFACE));

        BiomeNeighborhood neighborhood = GetNeighborhood(pos, ChunkDepthID.SURFACE);

        for(int dx=-1; dx <= 1; dx++){
            for(int dz=-1; dz <= 1; dz++){
                if(BiomeCoversSea(neighborhood.Get(dx, dz)))
                    return true;
            }
        }

        return false;
    }

    private bool BiomeCoversSea(byte biome){
        int2 range = BiomeLoader.biomeRules[biome];
        DecorationRule rule;

        for(int i=range.x; i < range.x+range.y; i++){
            rule = BiomeLoader.rules[i];

            if(rule.type == DecorationRuleType.SEA_SURFACE && VoxelLoader.CheckAddsToCollider(rule.block))
                return true;
        }

        return false;
    }


    // Applies Structures to a chunk
    /*
    Depth Values represent how deep below heightmap things will go.
    Range represents if structure always spawn at given Depth, or if it spans below as well
    HardSetDepth will be a fixed depth value for the structure to generate in case it is non-negative
    */
    public void GenerateStructures(ChunkPos pos, byte biomeCode, int index, ushort[] blockdata, ushort[] statedata, ushort[] hpdata){
        Biome biome = BiomeLoader.GetBiome(biomeCode);
        string structureName = biome.structNames[index];
        Structure structure = null;
        int amount = biome.amountStructs[index];
        int depth = biome.depthValues[index];
        int hardSetDepth = biome.hardSetDepth[index];
        bool range = biome.hasRange[index];
        float percentage = biome.percentageStructs[index];
        int minRelativeHeight = biome.minHeight[index];

        int x,y,z;
        int rotation = 0;
        float chance;

        this.rng = new Random((int)(int.MaxValue * NoiseMaker.NormalizedPatchNoise1D((pos.z^(pos.x-1))*pos.y*Chunk.chunkWidth*GenerationSeed.patchNoiseStep3 + (this.iteration * GenerationSeed.patchMultStep))));
        this.iteration++;

        // If structure is static at given heightmap depth
        if(!range){
            for(int i=1; i <= amount; i++){
                chance = (float)this.rng.NextDouble();

                if(chance > percentage)
                    continue;

                rotation = this.rng.Next(0, 4);

                x = this.rng.Next(0, Chunk.chunkWidth);
                z = this.rng.Next(0, Chunk.chunkWidth);

                // Surface structures only spawn in columns of the chunk's biome, since blended borders may give columns a neighbor's blocks
                if(hardSetDepth < 0 && !IsColumnOfBiome(pos, x, z, biomeCode))
                    continue;

                if(hardSetDepth < 0)
                    y = (int)cacheHeightMap[x*(Chunk.chunkWidth+1)+z] - depth;
                else
                    y = hardSetDepth;


                // Ignores structure on hard limit
                if(y <= minRelativeHeight || y <= 0)
                    continue;

                if(structure == null)
                    structure = StructureLoader.GetStructure(structureName);

                if(structure.AcceptBaseBlock(blockdata[x*Chunk.chunkWidth*Chunk.chunkDepth+(y-1)*Chunk.chunkWidth+z])){
                    structure.Apply(this.cl, pos, blockdata, hpdata, statedata, x, y, z, rotation:rotation); 
                }
            }
        }
        // If can be placed in a range
        else{
            for(int i=1; i <= amount; i++){
                chance = (float)this.rng.NextDouble();

                if(chance > percentage)
                    continue;

                rotation = this.rng.Next(0, 4);

                x = this.rng.Next(0, Chunk.chunkWidth);
                z = this.rng.Next(0, Chunk.chunkWidth);

                if(minRelativeHeight != 0 && hardSetDepth < 0){
                    float yMult = (float)this.rng.NextDouble(); 
                    y = (int)(Mathf.Lerp(minRelativeHeight + cacheHeightMap[x*(Chunk.chunkWidth+1)+z], cacheHeightMap[x*(Chunk.chunkWidth+1)+z], yMult));
                }
                else if(minRelativeHeight != 0 && hardSetDepth >= 0){
                    y = this.rng.Next(hardSetDepth + minRelativeHeight, hardSetDepth);
                }
                else if(hardSetDepth < 0){
                    float yMult = (float)this.rng.NextDouble(); 
                    y = (int)(yMult*(cacheHeightMap[x*(Chunk.chunkWidth+1)+z] - depth));
                }
                else{
                    y = this.rng.Next(1, hardSetDepth);
                }

                // Ignores structure on hard limit
                if(y <= minRelativeHeight || y <= 0)
                    continue;

                if(structure == null)
                    structure = StructureLoader.GetStructure(structureName);

                if(structure.AcceptBaseBlock(blockdata[x*Chunk.chunkWidth*Chunk.chunkDepth+(y-1)*Chunk.chunkWidth+z])){
                    structure.Apply(this.cl, pos, blockdata, hpdata, statedata, x, y, z, rotation:rotation);
                }
            }
        }
    }

    // Whether a column of the chunk being finished has the given biome. Only layers that blend their biome borders can differ
    private bool IsColumnOfBiome(ChunkPos pos, int x, int z, byte biome){
        if(!this.blendStructures)
            return true;

        return BiomeBlend.GetColumnBiome(pos.x*Chunk.chunkWidth+x, pos.z*Chunk.chunkWidth+z, pos, in this.structureNeighborhood, this.blendMap) == biome;
    }

    /*
    Schedules the generation jobs of a chunk into a slot. Pre-generated chunks must have their data loaded.
    Biomes are assigned before scheduling, since they don't depend on the generated voxels
    */
    public void ScheduleGeneration(GenerationSlot slot, Chunk chunk, bool isPregen=false){
        slot.Begin(chunk, isPregen);

        switch((ChunkDepthID)chunk.pos.y){
            case ChunkDepthID.SURFACE:
                ScheduleSurfaceChunk(slot, chunk.pos, isPregen);
                break;
            case ChunkDepthID.UNDERGROUND:
                ScheduleUndergroundChunk(slot, chunk.pos, isPregen);
                break;
            case ChunkDepthID.HELL:
                ScheduleHellChunk(slot, chunk.pos, isPregen);
                break;
            case ChunkDepthID.CORE:
                ScheduleCoreChunk(slot, chunk.pos, isPregen);
                break;
            default:
                slot.handle = default(JobHandle);
                break;
        }
    }

    /*
    Waits for the generation of a slot, writes it into its chunk and applies the chunk structures.
    Structures may touch neighboring chunks, so slots must be finished one at a time, in the order chunks were requested
    */
    public void FinishGeneration(GenerationSlot slot){
        Chunk chunk = slot.chunk;
        ushort[] blocks = chunk.data.GetData();
        ushort[] states = chunk.metadata.GetStateData();
        ushort[] hps = chunk.metadata.GetHPData();

        slot.CompleteInto(blocks, states, hps, this.cacheHeightMap);

        chunk.biome = slot.biome;

        this.iteration = 0;
        this.structureNeighborhood = slot.neighborhood;
        this.blendStructures = WorldGenerationLoader.BlendsBiomeBorders((ChunkDepthID)chunk.pos.y);
        GenerateBiomeStructures(chunk.pos, slot.biome, blocks, states, hps);
        RunGenerationEvents(chunk.pos, blocks, states, hps);

        // The chunk keeps its arrays, only its height maps are calculated
        chunk.BuildOnVoxelData(VoxelData.FromOwnedArray(blocks, chunk.pos));

        slot.Release();
    }

    // Runs the onGenerate event of every voxel that has one. Must run after all structures, since they may change a voxel's neighbors
    private void RunGenerationEvents(ChunkPos pos, ushort[] blocks, ushort[] states, ushort[] hps){
        ushort code;
        int x, y, z;

        for(int i=0; i < blocks.Length; i++){
            code = blocks[i];

            if(!VoxelLoader.HasGenerateEvent(code))
                continue;

            x = i / (Chunk.chunkWidth*Chunk.chunkDepth);
            y = (i / Chunk.chunkWidth) % Chunk.chunkDepth;
            z = i % Chunk.chunkWidth;

            if(code <= ushort.MaxValue/2)
                VoxelLoader.GetBlock(code).OnGenerate(pos, x, y, z, blocks, states, hps, this.worldSeed);
            else
                VoxelLoader.GetObject(code).OnGenerate(pos, x, y, z, blocks, states, hps, this.worldSeed);
        }
    }

    private void GenerateBiomeStructures(ChunkPos pos, byte biomeCode, ushort[] blockdata, ushort[] state, ushort[] hps){
        int amount = BiomeLoader.GetBiome(biomeCode).structNames.Count;

        for(int i=0; i < amount; i++){
            GenerateStructures(pos, biomeCode, i, blockdata, state, hps);
        }
    }

    // Returns the biome of a chunk position, evaluating it only once
    private byte GetBiome(int chunkX, int chunkZ, ChunkDepthID layer){
        int3 key = new int3(chunkX, chunkZ, (int)layer);
        byte biome;

        if(this.biomeCache.TryGetValue(key, out biome))
            return biome;

        if(this.biomeCache.Count >= BIOME_CACHE_LIMIT)
            this.biomeCache.Clear();

        biome = BiomeLoader.SelectBiome(layer, this.BiomeValues(chunkX*Chunk.chunkWidth, chunkZ*Chunk.chunkWidth, layer));
        this.biomeCache.Add(key, biome);

        return biome;
    }

    // Biomes of the 3x3 chunks around a chunk position
    private BiomeNeighborhood GetNeighborhood(ChunkPos pos, ChunkDepthID layer){
        BiomeNeighborhood n = new BiomeNeighborhood();

        n.xmzm = GetBiome(pos.x-1, pos.z-1, layer);
        n.xmz = GetBiome(pos.x-1, pos.z, layer);
        n.xmzp = GetBiome(pos.x-1, pos.z+1, layer);
        n.xzm = GetBiome(pos.x, pos.z-1, layer);
        n.xz = GetBiome(pos.x, pos.z, layer);
        n.xzp = GetBiome(pos.x, pos.z+1, layer);
        n.xpzm = GetBiome(pos.x+1, pos.z-1, layer);
        n.xpz = GetBiome(pos.x+1, pos.z, layer);
        n.xpzp = GetBiome(pos.x+1, pos.z+1, layer);

        return n;
    }

    // Generates a Surface Chunk
    private void ScheduleSurfaceChunk(GenerationSlot slot, ChunkPos pos, bool isPregen){
        PrepareBiomes(slot, pos, ChunkDepthID.SURFACE);

        GenerateSurfaceChunkJob gcj = new GenerateSurfaceChunkJob{
            chunkX = pos.x,
            chunkZ = pos.z,
            blockData = slot.voxels,
            stateData = slot.state,
            hpData = slot.hp,
            heightMap = slot.heightMap,
            terrain = WorldGenerationLoader.surface,
            blocks = WorldGenerationLoader.GetBlocks(ChunkDepthID.SURFACE),
            splines = WorldGenerationLoader.splines,
            baseNoise = baseMap,
            erosionNoise = erosionMap,
            peakNoise = peakMap,
            warpNoise = warpMap,
            pregen = isPregen
        };
        JobHandle job = gcj.Schedule();

        job = NewDecorationJob(slot, pos, ChunkDepthID.SURFACE).Schedule(Chunk.chunkWidth, 4, job);
        slot.handle = NewCaveJob(slot, pos, ChunkDepthID.SURFACE, WorldGenerationLoader.surfaceCaves).Schedule(Chunk.chunkWidth, 2, job);
    }

    // Generates chunks for the Underground Layer
    private void ScheduleUndergroundChunk(GenerationSlot slot, ChunkPos pos, bool isPregen){
        PrepareBiomes(slot, pos, ChunkDepthID.UNDERGROUND);

        GenerateUndergroundChunkJob gucj = new GenerateUndergroundChunkJob{
            pos = pos,
            blockData = slot.voxels,
            stateData = slot.state,
            hpData = slot.hp,
            heightMap = slot.heightMap,
            caveNoise = caveMap,
            cavemaskNoise = maskMap,
            peakNoise = peakMap,
            tunnels = WorldGenerationLoader.tunnels,
            blocks = WorldGenerationLoader.GetBlocks(ChunkDepthID.UNDERGROUND),
            pregen = isPregen
        };
        JobHandle job = gucj.Schedule(Chunk.chunkWidth, 2);

        slot.handle = NewDecorationJob(slot, pos, ChunkDepthID.UNDERGROUND).Schedule(Chunk.chunkWidth, 4, job);
    }

    // Generates chunks for the Hell Layer
    private void ScheduleHellChunk(GenerationSlot slot, ChunkPos pos, bool isPregen){
        PrepareBiomes(slot, pos, ChunkDepthID.HELL);

        GenerateHellChunkJob ghcj = new GenerateHellChunkJob{
            pos = pos,
            blockData = slot.voxels,
            stateData = slot.state,
            hpData = slot.hp,
            heightMap = slot.heightMap,
            ceilingMap = slot.auxMap,
            baseNoise = baseMap,
            erosionNoise = erosionMap,
            peakNoise = peakMap,
            caveNoise = caveMap,
            cavemaskNoise = maskMap,
            temperatureNoise = temperatureMap,
            warpNoise = warpMap,
            terrain = WorldGenerationLoader.hell,
            blocks = WorldGenerationLoader.GetBlocks(ChunkDepthID.HELL),
            splines = WorldGenerationLoader.splines,
            pregen = isPregen
        };
        JobHandle job = ghcj.Schedule();

        job = NewDecorationJob(slot, pos, ChunkDepthID.HELL).Schedule(Chunk.chunkWidth, 4, job);
        slot.handle = NewCaveJob(slot, pos, ChunkDepthID.HELL, WorldGenerationLoader.hellCaves).Schedule(Chunk.chunkWidth, 2, job);
    }

    // Generates chunks for the Core Layer
    private void ScheduleCoreChunk(GenerationSlot slot, ChunkPos pos, bool isPregen){
        PrepareBiomes(slot, pos, ChunkDepthID.CORE);

        GenerateCoreChunkJob gccj = new GenerateCoreChunkJob{
            pos = pos,
            blockData = slot.voxels,
            stateData = slot.state,
            hpData = slot.hp,
            heightMap = slot.heightMap,
            bottomMap = slot.auxMap,
            baseNoise = baseMap,
            erosionNoise = erosionMap,
            peakNoise = peakMap,
            warpNoise = warpMap,
            terrain = WorldGenerationLoader.core,
            blocks = WorldGenerationLoader.GetBlocks(ChunkDepthID.CORE),
            splines = WorldGenerationLoader.splines,
            pregen = isPregen
        };
        JobHandle job = gccj.Schedule();

        slot.handle = NewDecorationJob(slot, pos, ChunkDepthID.CORE).Schedule(Chunk.chunkWidth, 4, job);
    }

    private void PrepareBiomes(GenerationSlot slot, ChunkPos pos, ChunkDepthID layer){
        slot.biome = GetBiome(pos.x, pos.z, layer);
        slot.neighborhood = GetNeighborhood(pos, layer);
    }

    // Decorates a chunk with its biomes' decoration rules (see DecorateChunkJob)
    private DecorateChunkJob NewDecorationJob(GenerationSlot slot, ChunkPos pos, ChunkDepthID layer){
        return new DecorateChunkJob{
            blockData = slot.voxels,
            heightMap = slot.heightMap,
            ceilingMap = slot.auxMap,
            patchNoise = patchMap,
            blendNoise = blendMap,
            rules = BiomeLoader.rules,
            biomeRules = BiomeLoader.biomeRules,
            ruleBlocks = BiomeLoader.ruleBlocks,
            randomLayers = BiomeLoader.randomLayers,
            randomEntries = BiomeLoader.randomEntries,
            patchDistribution = BiomeLoader.patchDistribution,
            pos = pos,
            biomes = slot.neighborhood,
            blendBiomes = WorldGenerationLoader.BlendsBiomeBorders(layer),
            hasCeiling = layer == ChunkDepthID.HELL,
            seaLevel = layer == ChunkDepthID.SURFACE ? WorldGenerationLoader.surface.seaLevel : 0,
            fluid = WorldGenerationLoader.GetBlocks(layer).fluid,
            fluidFloor = layer == ChunkDepthID.SURFACE ? WorldGenerationLoader.surfaceFluidFloor : default(FluidFloorData)
        };
    }

    private GenerateCaveJob NewCaveJob(GenerationSlot slot, ChunkPos pos, ChunkDepthID layer, CaveData caves){
        return new GenerateCaveJob{
            pos = pos,
            blockData = slot.voxels,
            stateData = slot.state,
            heightMap = slot.heightMap,
            caveNoise = caveMap,
            cavemaskNoise = maskMap,
            caves = caves,
            blocks = WorldGenerationLoader.GetBlocks(layer),
            blockBuffer = WorldGenerationLoader.blockBuffer
        };
    }

    /*
    Biome Generation
    */

    /*
    Values of the biome selection space at the center of a chunk (see BiomeLoader.SelectBiome): Base, Erosion, Peaks and Valleys, Temperature and Humidity.
    Layers with a terrain sampler read the same values their terrain is built from, so biomes always match the terrain.
    The returned array is reused by every call, so it must be consumed before calling this again
    */
    public float[] BiomeValues(float x, float z, ChunkDepthID layer){
        GenerationProfile profile = WorldGenerationLoader.GetProfile(layer);
        float[] values = this.cacheBiomeValues;

        x += Chunk.chunkWidth/2;
        z += Chunk.chunkWidth/2;

        if(layer == ChunkDepthID.UNDERGROUND){
            BiomeValuesProfile v = WorldGenerationLoader.undergroundBiomeValues;

            values[0] = TwoOctaves(x, z, this.baseMap, v.baseNoise, 0f, 0f, v.spread);
            values[1] = TwoOctaves(x, z, this.erosionMap, v.erosion, 0f, 0f, v.spread);
            values[2] = TwoOctaves(x, z, this.peakMap, v.peaksValleys, 0f, 0f, v.spread);
        }
        else{
            TerrainSample sample = SampleTerrain(x, z, layer);

            values[0] = sample.baseValue;
            values[1] = sample.erosion;
            values[2] = sample.peaksValleys;

            // Climate is sampled after the base warp, so climate regions bend along with the land
            if(profile.climate.followTerrainWarp){
                x = sample.warped.x;
                z = sample.warped.y;
            }
        }

        values[3] = TwoOctaves(x, z, this.temperatureMap, profile.climate.temperature, GenerationSeed.temperatureOffsetX[0], GenerationSeed.temperatureOffsetY[0], profile.climate.spread);
        values[4] = TwoOctaves(x, z, this.humidityMap, profile.climate.humidity, GenerationSeed.humidityOffsetX[0], GenerationSeed.humidityOffsetY[0], profile.climate.spread);

        return values;
    }

    // Terrain values of a layer at a block column, the same ones its generation job uses
    private TerrainSample SampleTerrain(float x, float z, ChunkDepthID layer){
        switch(layer){
            case ChunkDepthID.HELL:
                return TerrainShape.SampleHell(x, z, in WorldGenerationLoader.hell, WorldGenerationLoader.splines, this.baseMap, this.erosionMap, this.peakMap, this.temperatureMap, this.warpMap);
            case ChunkDepthID.CORE:
                return TerrainShape.SampleCore(x, z, in WorldGenerationLoader.core, WorldGenerationLoader.splines, this.baseMap, this.erosionMap, this.peakMap, this.warpMap);
            default:
                return TerrainShape.SampleSurface(x, z, in WorldGenerationLoader.surface, WorldGenerationLoader.splines, this.baseMap, this.erosionMap, this.peakMap, this.warpMap);
        }
    }

    // Two equally weighted octaves of Perlin noise, spread back to a roughly uniform [-1, 1]
    private float TwoOctaves(float x, float z, NativeArray<byte> perm, TwoOctaveProfile noise, float offsetX, float offsetZ, float spread){
        float a = NoiseMaker.Noise2D(x*noise.step1 + offsetX, z*noise.step1 + offsetZ, perm);
        float b = NoiseMaker.Noise2D(x*noise.step2 + offsetX, z*noise.step2 + offsetZ, perm);

        return TerrainNoise.Spread((a+b)/2f, spread);
    }
}
