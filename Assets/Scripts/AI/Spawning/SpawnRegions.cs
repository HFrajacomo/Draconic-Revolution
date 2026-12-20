using System;
using System.Collections.Generic;

/*
Gives every region of every layer one spawn table per category, the same way biomes are picked from climate boxes
	Each category has two noises (danger, wildness), sampled at the region's centre. Tables whose boxes are close in noise space
	end up in neighbouring regions, which is how proximity between tables is designed
	The noise is a seeded value noise of its own (2 octaves, smoothstep), so it needs no native memory and is the same on every run
	of the same world. Results are cached for the session: nothing is saved
*/
public class SpawnRegions{
	private SpawningConfig config;
	private int seed;
	private int regionBlocks;

	// Candidate tables by layer and category
	private List<SpawnTable>[,] tables;
	private Dictionary<long, SpawnTable> cache = new Dictionary<long, SpawnTable>();

	private static readonly int LAYER_COUNT = Chunk.chunkMaxY + 1;
	private static readonly int AXIS_DANGER = 0;
	private static readonly int AXIS_WILDNESS = 1;
	private static readonly float SECOND_OCTAVE_WEIGHT = 0.35f;
	private static readonly float SECOND_OCTAVE_FREQUENCY = 2.7f;


	public SpawnRegions(SpawningConfig config, SpawnTable[] allTables, int seed){
		this.config = config;
		this.seed = seed;
		this.regionBlocks = config.GetRegionBlocks();
		this.tables = new List<SpawnTable>[LAYER_COUNT, SpawningConfig.CATEGORY_COUNT];

		for(int l=0; l < LAYER_COUNT; l++){
			for(int c=0; c < SpawningConfig.CATEGORY_COUNT; c++)
				this.tables[l, c] = new List<SpawnTable>();
		}

		foreach(SpawnTable table in allTables)
			this.tables[(int)table.layerType, (int)table.categoryType].Add(table);
	}

	public int GetRegionBlocks(){return this.regionBlocks;}

	// Table of a category in the region that holds a world block column. Null if the layer has no table of the category
	public SpawnTable GetTableAt(ChunkDepthID layer, SpawnCategory category, int x, int z){
		return GetTable(layer, category, TerrainReader.FloorDiv(x, this.regionBlocks), TerrainReader.FloorDiv(z, this.regionBlocks));
	}

	public SpawnTable GetTable(ChunkDepthID layer, SpawnCategory category, int regionX, int regionZ){
		long key = Key(layer, category, regionX, regionZ);
		SpawnTable table;

		if(this.cache.TryGetValue(key, out table))
			return table;

		table = Select(layer, category, regionX, regionZ);
		this.cache.Add(key, table);
		return table;
	}

	/*
	Table an attempt at a world block column uses: the region's own, or near a border the one of the region across it
		The chance of using the neighbour is 0.5 at the border and fades to 0 at blendBlocks from it, so both sides mix evenly at the border
		Only the nearest border (or the two of a corner, picked by distance) is considered
	*/
	public SpawnTable GetBlendedTable(ChunkDepthID layer, SpawnCategory category, int x, int z, Random random){
		int regionX = TerrainReader.FloorDiv(x, this.regionBlocks);
		int regionZ = TerrainReader.FloorDiv(z, this.regionBlocks);
		int neighbourX, neighbourZ;
		float distance;

		if(this.config.blendBlocks > 0 && FindNearestBorder(x, z, regionX, regionZ, out neighbourX, out neighbourZ, out distance)){
			if(random.NextDouble() < 0.5 * (1.0 - distance / this.config.blendBlocks))
				return GetTable(layer, category, neighbourX, neighbourZ);
		}

		return GetTable(layer, category, regionX, regionZ);
	}

	/*
	The region across the nearest border of a column, if that border is closer than blendBlocks
		distance is in blocks, from the middle of the column to the border line
	*/
	public bool FindNearestBorder(int x, int z, int regionX, int regionZ, out int neighbourX, out int neighbourZ, out float distance){
		float localX = x - regionX * this.regionBlocks + 0.5f;
		float localZ = z - regionZ * this.regionBlocks + 0.5f;
		float toWest = localX;
		float toEast = this.regionBlocks - localX;
		float toSouth = localZ;
		float toNorth = this.regionBlocks - localZ;
		float bestX = Math.Min(toWest, toEast);
		float bestZ = Math.Min(toSouth, toNorth);

		neighbourX = regionX;
		neighbourZ = regionZ;

		if(bestX <= bestZ){
			distance = bestX;
			neighbourX += toWest <= toEast ? -1 : 1;
		}
		else{
			distance = bestZ;
			neighbourZ += toSouth <= toNorth ? -1 : 1;
		}

		return distance < this.config.blendBlocks;
	}

	// The noise values of a region (for the SpawnInfo command)
	public void GetNoise(SpawnCategory category, int regionX, int regionZ, out float danger, out float wildness){
		float scale = this.config.Get(category).noiseScale;
		float px = (regionX + 0.5f) / scale;
		float pz = (regionZ + 0.5f) / scale;

		danger = Sample(px, pz, (int)category, AXIS_DANGER);
		wildness = Sample(px, pz, (int)category, AXIS_WILDNESS);
	}

	// Box selection like BiomeLoader.SelectBiome: the highest priority box holding the values, else the nearest box
	private SpawnTable Select(ChunkDepthID layer, SpawnCategory category, int regionX, int regionZ){
		List<SpawnTable> candidates = this.tables[(int)layer, (int)category];
		SpawnTable best = null;
		SpawnTable nearest = null;
		int bestPriority = int.MinValue;
		float nearestDistance = float.MaxValue;
		float danger, wildness, distance;

		if(candidates.Count == 0 || this.config.Get(category) == null)
			return null;

		GetNoise(category, regionX, regionZ, out danger, out wildness);

		foreach(SpawnTable table in candidates){
			foreach(SpawnNoiseBox box in table.noise){
				if(box.Contains(danger, wildness)){
					if(box.priority > bestPriority){
						bestPriority = box.priority;
						best = table;
					}
				}
				else if(best == null){
					distance = box.DistanceSquared(danger, wildness);

					if(distance < nearestDistance){
						nearestDistance = distance;
						nearest = table;
					}
				}
			}
		}

		return best != null ? best : nearest;
	}

	// Two octaves of value noise, normalized to 0..1
	private float Sample(float x, float z, int category, int axis){
		int channel = category * 2 + axis;
		float value = ValueNoise(x, z, channel * 2);
		value += SECOND_OCTAVE_WEIGHT * ValueNoise(x * SECOND_OCTAVE_FREQUENCY, z * SECOND_OCTAVE_FREQUENCY, channel * 2 + 1);

		return value / (1f + SECOND_OCTAVE_WEIGHT);
	}

	// Value noise: random values (0..1) on integer points, smoothly interpolated between them
	private float ValueNoise(float x, float z, int channel){
		int x0 = (int)Math.Floor(x);
		int z0 = (int)Math.Floor(z);
		float tx = Smooth(x - x0);
		float tz = Smooth(z - z0);
		float a = Lattice(x0, z0, channel);
		float b = Lattice(x0 + 1, z0, channel);
		float c = Lattice(x0, z0 + 1, channel);
		float d = Lattice(x0 + 1, z0 + 1, channel);
		float bottom = a + (b - a) * tx;
		float top = c + (d - c) * tx;

		return bottom + (top - bottom) * tz;
	}

	private float Lattice(int x, int z, int channel){
		uint h = (uint)this.seed * 0x9E3779B1u;
		h ^= (uint)x * 0x85EBCA77u;
		h = (h << 13) | (h >> 19);
		h ^= (uint)z * 0xC2B2AE3Du;
		h = (h << 17) | (h >> 15);
		h ^= (uint)channel * 0x27D4EB2Fu;
		h ^= h >> 16;
		h *= 0x7FEB352Du;
		h ^= h >> 15;
		h *= 0x846CA68Bu;
		h ^= h >> 16;

		return (h & 0xFFFFFF) / (float)0xFFFFFF;
	}

	private static float Smooth(float t){
		return t * t * (3f - 2f * t);
	}

	private static long Key(ChunkDepthID layer, SpawnCategory category, int regionX, int regionZ){
		return ((long)(uint)regionX << 32) | ((long)(ushort)regionZ << 16) | ((long)(byte)layer << 8) | (long)(byte)category;
	}
}
