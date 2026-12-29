using System.Collections.Generic;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

/*
Finds where new players spawn: the column closest to the search origin, within SPAWN_SEARCH_RADIUS blocks, whose top is solid ground.
The search origin is the world origin, or a chunk of the biome picked when the world was created (the startingBiome rule, see WorldRules). Then only
chunks of that biome are searched, and the others only if it has no solid ground there. The terrain is the same whatever biome is picked.

Columns are scanned from the top down: air and voxels that don't add to the collider (grass, flowers, leaves) are skipped,
the column is rejected if a liquid comes first and accepted on the first voxel that adds to the collider. Columns within WATER_MARGIN blocks of
river or lake water are rejected too, so players never start on a bank or on frozen water (see WorldGenerator.IsNearWater).

The column found is the world spawn. It's kept in world.wdat and checked again whenever a new player is created, searching again if it
stopped being solid ground. If no column is found, players spawn over the topmost voxel of the search origin.

Chunks that weren't generated yet only get generated if their predicted terrain has dry land (or a biome that can freeze the sea),
so the search doesn't generate whole oceans
*/
public class SpawnFinder{
	private static readonly int WATER_MARGIN = 3;		// Blocks from river and lake water where players never spawn

	private ChunkLoader_Server cl;

	private static readonly int ANY_BIOME = -1;

	// Search origin and biome of the startingBiome rule. Only found when a spawn is searched (see FindOrigin)
	private string originRule; // Value of the rule they were found for. null before the first search
	private ChunkPos origin = new ChunkPos(0, 0, ChunkDepthID.SURFACE);
	private int startingBiome = ANY_BIOME;

	// Surface chunks that have a column inside the search radius, closest first, as if the search origin was (0, 0)
	private List<SearchChunk> searchOrder = new List<SearchChunk>();

	// Chunks loaded by the search, released when it ends
	private List<ChunkPos> loadedBySearch = new List<ChunkPos>();

	private struct SearchChunk{
		public int x;
		public int z;
		public int minDistance; // Squared distance from the search origin to the closest column of the chunk
	}


	public SpawnFinder(ChunkLoader_Server cl){
		this.cl = cl;

		BuildSearchOrder();
	}

	// Position of a player that joins the world for the first time
	public float3 GetNewPlayerSpawn(){
		int2 spawn;
		int topY;

		if(!this.cl.regionHandler.TryGetWorldSpawn(out spawn) || !IsSolidColumn(spawn, out topY)){
			FindOrigin();

			if((this.startingBiome != ANY_BIOME && Search(this.startingBiome, out spawn, out topY)) || Search(ANY_BIOME, out spawn, out topY)){
				this.cl.regionHandler.SetWorldSpawn(spawn);
			}
			else{
				spawn = new int2(this.origin.x*Chunk.chunkWidth, this.origin.z*Chunk.chunkWidth);
				topY = TopVoxel(LoadChunk(this.origin), 0, 0);
			}
		}

		ReleaseLoadedChunks(GetChunkPos(spawn));

		return new float3(spawn.x, topY + 2 + Chunk.chunkDepth*(int)ChunkDepthID.SURFACE, spawn.y);
	}

	// Finds where the search starts, for the world's startingBiome rule
	private void FindOrigin(){
		string rule = this.cl.worldRules.startingBiome;
		int2 chunk;

		if(this.originRule == rule)
			return;

		this.originRule = rule;
		this.origin = new ChunkPos(0, 0, ChunkDepthID.SURFACE);
		this.startingBiome = ANY_BIOME;

		if(rule == WorldRules.NO_BIOME)
			return;

		if(!this.cl.worldGen.TryFindBiome(BiomeLoader.GetCode(rule), out chunk)){
			Debug.LogWarning($"[SpawnFinder] There is no {rule} within {Constants.STARTING_BIOME_SEARCH_RADIUS} chunks of the world origin. Players will start around the origin");
			return;
		}

		this.origin = new ChunkPos(chunk.x, chunk.y, ChunkDepthID.SURFACE);
		this.startingBiome = BiomeLoader.GetCode(rule);
	}

	// Closest column to the search origin with solid ground on top, within the search radius. biome: only in its chunks, or ANY_BIOME
	private bool Search(int biome, out int2 spawn, out int topY){
		int radiusSqr = Constants.SPAWN_SEARCH_RADIUS*Constants.SPAWN_SEARCH_RADIUS;
		int best = int.MaxValue;
		int worldX, worldZ, distance, y;
		int originX = this.origin.x*Chunk.chunkWidth;
		int originZ = this.origin.z*Chunk.chunkWidth;
		SearchChunk candidate;
		ChunkPos pos;
		Chunk chunk;

		spawn = new int2(0, 0);
		topY = 0;

		for(int i=0; i < this.searchOrder.Count; i++){
			candidate = this.searchOrder[i];

			// No column of this chunk or the next ones can be closer
			if(candidate.minDistance >= best)
				break;

			pos = new ChunkPos(this.origin.x + candidate.x, this.origin.z + candidate.z, ChunkDepthID.SURFACE);

			if(biome != ANY_BIOME && !this.cl.worldGen.IsSurfaceBiome(pos.x, pos.z, (byte)biome))
				continue;
			if(!IsStored(pos) && !MayHaveGround(candidate, pos, radiusSqr, best))
				continue;

			chunk = LoadChunk(pos);

			if(chunk == null)
				continue;

			for(int x=0; x < Chunk.chunkWidth; x++){
				for(int z=0; z < Chunk.chunkWidth; z++){
					worldX = pos.x*Chunk.chunkWidth + x;
					worldZ = pos.z*Chunk.chunkWidth + z;
					distance = (worldX-originX)*(worldX-originX) + (worldZ-originZ)*(worldZ-originZ);

					if(distance > radiusSqr || distance >= best)
						continue;
					if(!FindSolidTop(chunk, x, z, out y))
						continue;
					// Rivers and lakes are carved after the prediction, and frozen water is solid
					if(this.cl.worldGen.IsNearWater(new int2(worldX, worldZ), WATER_MARGIN))
						continue;

					best = distance;
					spawn = new int2(worldX, worldZ);
					topY = y;
				}
			}
		}

		return best != int.MaxValue;
	}

	// Whether a chunk that wasn't generated may have a column closer than the best one with solid ground on top, from its predicted terrain
	private bool MayHaveGround(SearchChunk candidate, ChunkPos pos, int radiusSqr, int best){
		int seaLevel = WorldGenerationLoader.surface.seaLevel;
		int offsetX, offsetZ, distance;
		NativeArray<float> heightMap;

		if(this.cl.worldGen.CanCoverSea(pos.x, pos.z))
			return true;

		heightMap = this.cl.worldGen.PredictSurfaceHeightMap(pos.x, pos.z);

		for(int x=0; x < Chunk.chunkWidth; x++){
			for(int z=0; z < Chunk.chunkWidth; z++){
				offsetX = candidate.x*Chunk.chunkWidth + x;
				offsetZ = candidate.z*Chunk.chunkWidth + z;
				distance = offsetX*offsetX + offsetZ*offsetZ;

				if(distance > radiusSqr || distance >= best)
					continue;

				// Ground is dry when its height is above the sea level. One voxel of tolerance is given, since the generation job
				// is compiled by Burst with fast float math and may round the height differently
				if(heightMap[x*(Chunk.chunkWidth+1)+z] >= seaLevel)
					return true;
			}
		}

		return false;
	}

	private bool IsSolidColumn(int2 column, out int topY){
		ChunkPos pos = GetChunkPos(column);
		Chunk chunk = LoadChunk(pos);

		topY = 0;

		if(chunk == null)
			return false;

		// A spawn saved before rivers reached it searches again
		return FindSolidTop(chunk, column.x - pos.x*Chunk.chunkWidth, column.y - pos.z*Chunk.chunkWidth, out topY) && !this.cl.worldGen.IsNearWater(column, WATER_MARGIN);
	}

	// Whether the top of a column is solid ground, skipping voxels that don't add to the collider. Liquids reject the column
	private bool FindSolidTop(Chunk chunk, int x, int z, out int topY){
		ushort code;

		for(int y=Chunk.chunkDepth-1; y >= 0; y--){
			code = chunk.data.GetCell(x, y, z);

			if(code == 0)
				continue;
			if(VoxelLoader.CheckLiquid(code))
				break;
			if(VoxelLoader.CheckAddsToCollider(code)){
				topY = y;
				return true;
			}
		}

		topY = 0;
		return false;
	}

	// Height of the topmost voxel of a column that isn't air
	private int TopVoxel(Chunk chunk, int x, int z){
		if(chunk == null)
			return 0;

		for(int y=Chunk.chunkDepth-1; y >= 0; y--){
			if(chunk.data.GetCell(x, y, z) != 0)
				return y;
		}

		return 0;
	}

	// Whether a chunk has data that may differ from its generation: loaded or saved to disk
	private bool IsStored(ChunkPos pos){
		if(this.cl.Contains(pos))
			return true;

		this.cl.regionHandler.GetCorrectRegion(pos);

		return this.cl.regionHandler.IsIndexed(pos);
	}

	// Loads or generates a chunk right away
	private Chunk LoadChunk(ChunkPos pos){
		Chunk chunk;

		if(!this.cl.Contains(pos)){
			this.cl.EnsureLoaded(pos);
			this.loadedBySearch.Add(pos);
		}

		if(!this.cl.TryGetChunk(pos, out chunk))
			return null;

		return chunk;
	}

	// Frees the chunks loaded by the search that no client wants, except the one players spawn in
	private void ReleaseLoadedChunks(ChunkPos keep){
		for(int i=0; i < this.loadedBySearch.Count; i++){
			if(this.loadedBySearch[i] != keep)
				this.cl.server.chunkStreamer.ReleaseIfOrphan(this.loadedBySearch[i]);
		}

		this.loadedBySearch.Clear();
	}

	private void BuildSearchOrder(){
		int radius = Constants.SPAWN_SEARCH_RADIUS;
		int min = FloorDiv(-radius, Chunk.chunkWidth);
		int max = FloorDiv(radius, Chunk.chunkWidth);
		int closestX, closestZ;
		SearchChunk candidate;

		for(int x=min; x <= max; x++){
			for(int z=min; z <= max; z++){
				closestX = ClosestToZero(x*Chunk.chunkWidth, x*Chunk.chunkWidth + Chunk.chunkWidth-1);
				closestZ = ClosestToZero(z*Chunk.chunkWidth, z*Chunk.chunkWidth + Chunk.chunkWidth-1);

				candidate = new SearchChunk();
				candidate.x = x;
				candidate.z = z;
				candidate.minDistance = closestX*closestX + closestZ*closestZ;

				if(candidate.minDistance <= radius*radius)
					this.searchOrder.Add(candidate);
			}
		}

		this.searchOrder.Sort((a, b) => a.minDistance.CompareTo(b.minDistance));
	}

	private ChunkPos GetChunkPos(int2 column){
		return new ChunkPos(FloorDiv(column.x, Chunk.chunkWidth), FloorDiv(column.y, Chunk.chunkWidth), ChunkDepthID.SURFACE);
	}

	// Absolute value of the closest value to zero in [min, max]
	private static int ClosestToZero(int min, int max){
		if(min > 0)
			return min;
		if(max < 0)
			return -max;
		return 0;
	}

	private static int FloorDiv(int a, int b){
		return (a >= 0 ? a : a - b + 1) / b;
	}
}
