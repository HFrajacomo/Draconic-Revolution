using System.Collections.Generic;
using Unity.Collections;
using Unity.Mathematics;

/*
Decides the structures of every chunk and keeps the data needed to do it.

Structures are pulled: a chunk decides its own structures (placements) from its terrain alone, and every chunk writes
the parts of the placements of its neighbors that reach into it. A chunk is never changed after it was generated, and the
result doesn't depend on the order in which chunks are generated.

	Proto chunks: terrain of a chunk before structures. Kept for chunks that weren't requested yet, since the chunks next to the
	requested ones usually get requested next
	Placements: structures decided by each chunk, kept so neighbors can be generated without regenerating its terrain
	Near maps: rock of the terrain that foliage looks for, like pebbles (see FoliageGenerator.BuildNearMap). Kept with the placements, for the same reason
	Reach: chunks around a chunk whose structures may reach it, from the biggest structure that can spawn in each layer
*/
public class StructurePlanner{
	private static readonly StructurePlacement[] NO_PLACEMENTS = new StructurePlacement[0];

	private struct LayerReach{
		public int min;			// Offset of the farthest chunk towards negative X/Z whose structures reach a chunk
		public int max;			// Offset of the farthest chunk towards positive X/Z whose structures reach a chunk
		public bool crossesUp;	// Whether structures of this layer may reach into the layer above
	}

	// What is kept of the terrain of a chunk for its neighbors
	private struct ChunkPlan{
		public StructurePlacement[] placements;
		public int[] nearMap;
	}

	private int worldSeed;
	private NativeArray<byte> blendNoise;
	private LayerReach[] reach = new LayerReach[Chunk.chunkMaxY+1];

	private LruCache<ChunkPos, ProtoChunk> protos;
	private LruCache<ChunkPos, ChunkPlan> plans;
	private Stack<ProtoChunk> protoPool = new Stack<ProtoChunk>();

	// Cache
	private ushort[] scratch = new ushort[Chunk.chunkWidth*Chunk.chunkDepth*Chunk.chunkWidth];
	private List<StructurePlacement> buffer = new List<StructurePlacement>();


	public StructurePlanner(int worldSeed, NativeArray<byte> blendNoise){
		this.worldSeed = worldSeed;
		this.blendNoise = blendNoise;
		this.protos = new LruCache<ChunkPos, ProtoChunk>(Constants.SERVER_PROTO_CACHE_CHUNKS, ReturnProto);
		this.plans = new LruCache<ChunkPos, ChunkPlan>(Constants.SERVER_PLACEMENT_CACHE_CHUNKS);

		CalculateReach();
	}

	// Chunks whose placements may reach a chunk, in the order their placements must be applied
	public void GetWindow(ChunkPos pos, List<ChunkPos> output){
		output.Clear();

		if(pos.y > 0 && this.reach[pos.y-1].crossesUp)
			AddWindow(pos.x, pos.z, pos.y-1, output);

		AddWindow(pos.x, pos.z, pos.y, output);
	}

	public bool HasPlacements(ChunkPos pos){return this.plans.Contains(pos);}

	public bool TryGetPlacements(ChunkPos pos, out StructurePlacement[] output){
		ChunkPlan plan;
		bool found = this.plans.TryGet(pos, out plan);

		output = plan.placements;
		return found;
	}

	// Near map of a chunk whose placements are kept (see FoliageGenerator.BuildNearMap). Null when it has no rock that foliage looks for
	public int[] GetNearMap(ChunkPos pos){
		ChunkPlan plan;

		this.plans.TryGet(pos, out plan);
		return plan.nearMap;
	}

	public ProtoChunk RentProto(){
		if(this.protoPool.Count > 0)
			return this.protoPool.Pop();

		return new ProtoChunk();
	}

	public void ReturnProto(ProtoChunk proto){
		this.protoPool.Push(proto);
	}

	// Keeps a proto chunk that wasn't requested yet
	public void StoreProto(ProtoChunk proto){this.protos.Put(proto.pos, proto);}
	public bool TryGetProto(ChunkPos pos, out ProtoChunk proto){return this.protos.TryGet(pos, out proto);}

	// Removes a kept proto chunk, so it can be finished. It must be returned with ReturnProto afterwards
	public bool TryTakeProto(ChunkPos pos, out ProtoChunk proto){return this.protos.TryTake(pos, out proto);}

	/*
	Decides the structures of a chunk from its terrain. Each spawn entry of the chunk's biome has its own RNG, seeded from the world seed,
	the chunk position and the entry. Accepted structures are written into a copy of the terrain, so later ones see them
	*/
	public void Plan(ProtoChunk proto){
		ChunkPos pos = proto.pos;
		Biome biome = BiomeLoader.GetBiome(proto.biome);
		bool blend = WorldGenerationLoader.BlendsBiomeBorders((ChunkDepthID)pos.y);
		StructureSpawnEntry entry;
		StructurePlacement placement;
		Structure structure;
		Random rng;
		float height;
		int x, y, z, rotation;
		int2 originMin, originMax;

		this.buffer.Clear();

		if(biome.structures.Count > 0)
			System.Array.Copy(proto.voxels, this.scratch, this.scratch.Length);

		for(int i=0; i < biome.structures.Count; i++){
			entry = biome.structures[i];
			structure = StructureLoader.GetStructure(entry.structure);
			rng = new Random(StructureHash.ChunkSeed(this.worldSeed, pos, entry.salt));

			for(int attempt=0; attempt < entry.quantity; attempt++){
				if(rng.NextFloat() > entry.chance)
					continue;

				rotation = rng.NextInt(0, 4);

				// Anchored structures stay inside this chunk where they fit, so CanPlace checks all of them (see Structure.needsAnchor)
				if(structure.needsAnchor){
					structure.GetOriginRange(rotation, out originMin, out originMax);
					x = rng.NextInt(originMin.x, originMax.x);
					z = rng.NextInt(originMin.y, originMax.y);
				}
				else{
					x = rng.NextInt(0, Chunk.chunkWidth);
					z = rng.NextInt(0, Chunk.chunkWidth);
				}
				height = proto.heightMap[x*(Chunk.chunkWidth+1)+z];

				if(entry.onWater){
					// Rests on the open water of a river or lake: the row right over its top voxel. Columns without one skip the attempt
					if(blend && BiomeBlend.GetColumnBiome(pos.x*Chunk.chunkWidth+x, pos.z*Chunk.chunkWidth+z, pos, in proto.neighborhood, this.blendNoise) != proto.biome)
						continue;

					y = proto.waterMap[x*Chunk.chunkWidth+z];

					if(y == 0)
						continue;
				}
				else if(!entry.hasRange){
					if(entry.hardSetDepth < 0){
						// Surface structures only spawn in columns of the chunk's biome, since blended borders may give columns a neighbor's blocks
						if(blend && BiomeBlend.GetColumnBiome(pos.x*Chunk.chunkWidth+x, pos.z*Chunk.chunkWidth+z, pos, in proto.neighborhood, this.blendNoise) != proto.biome)
							continue;

						y = (int)height - entry.depth;
					}
					else
						y = entry.hardSetDepth;
				}
				else if(entry.minHeight != 0 && entry.hardSetDepth < 0)
					y = (int)math.lerp(entry.minHeight + height, height, rng.NextFloat());
				else if(entry.minHeight != 0)
					y = NextInt(ref rng, entry.hardSetDepth + entry.minHeight, entry.hardSetDepth);
				else if(entry.hardSetDepth < 0)
					y = (int)(rng.NextFloat()*(height - entry.depth));
				else
					y = NextInt(ref rng, 1, entry.hardSetDepth);

				if(y <= entry.minHeight || y <= 0 || y >= Chunk.chunkDepth)
					continue;

				placement = new StructurePlacement(new int3(pos.x*Chunk.chunkWidth+x, pos.y*Chunk.chunkDepth+y, pos.z*Chunk.chunkWidth+z), entry.structure, (byte)rotation);

				if(!structure.CanPlace(this.scratch, pos, in placement))
					continue;

				structure.ApplyClipped(pos, this.scratch, null, null, proto.GetGroundMap(), in placement, this.worldSeed);
				this.buffer.Add(placement);
			}
		}

		this.plans.Put(pos, new ChunkPlan{
			placements = this.buffer.Count == 0 ? NO_PLACEMENTS : this.buffer.ToArray(),
			nearMap = FoliageGenerator.BuildNearMap(proto)
		});
	}

	private void AddWindow(int x, int z, int layer, List<ChunkPos> output){
		LayerReach r = this.reach[layer];

		for(int dx=r.min; dx <= r.max; dx++){
			for(int dz=r.min; dz <= r.max; dz++)
				output.Add(new ChunkPos(x+dx, z+dz, layer));
		}
	}

	// A structure placed in column [0, chunkWidth) of a chunk reaches the chunks its negative and positive reach get to
	private void CalculateReach(){
		int[] negative = new int[this.reach.Length];
		int[] positive = new int[this.reach.Length];
		Biome biome;
		Structure structure;
		int layer;

		for(int i=0; i < BiomeLoader.Count(); i++){
			biome = BiomeLoader.GetBiome((byte)i);
			layer = (int)biome.layer;

			foreach(StructureSpawnEntry entry in biome.structures){
				structure = StructureLoader.GetStructure(entry.structure);

				negative[layer] = math.max(negative[layer], structure.GetNegativeReach());
				positive[layer] = math.max(positive[layer], structure.GetPositiveReach());
				this.reach[layer].crossesUp |= structure.crossLayer && layer < Chunk.chunkMaxY;
			}
		}

		for(int i=0; i < this.reach.Length; i++){
			this.reach[i].min = -((Chunk.chunkWidth-1 + positive[i]) / Chunk.chunkWidth);
			this.reach[i].max = (negative[i] + Chunk.chunkWidth-1) / Chunk.chunkWidth;
		}

		// Foliage near rocks reads the near maps of every chunk around its own
		if(BiomeLoader.HasNearVoxels()){
			layer = (int)ChunkDepthID.SURFACE;
			this.reach[layer].min = math.min(this.reach[layer].min, -1);
			this.reach[layer].max = math.max(this.reach[layer].max, 1);
		}
	}

	private static int NextInt(ref Random rng, int min, int max){
		if(max <= min)
			return min;

		return rng.NextInt(min, max);
	}
}
