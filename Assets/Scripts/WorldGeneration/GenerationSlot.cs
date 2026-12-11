using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;

/*
Persistent native buffers of one terrain generation (terrain, decoration and caves, without structures).
The WorldGenerator schedules the terrain jobs of a chunk into a slot and later completes it into a ProtoChunk
*/
public class GenerationSlot{
	private static readonly int VOXEL_COUNT = Chunk.chunkWidth*Chunk.chunkDepth*Chunk.chunkWidth;
	private static readonly int MAP_SIZE = (Chunk.chunkWidth+1)*(Chunk.chunkWidth+1);

	public NativeArray<ushort> voxels;
	public NativeArray<float> heightMap;
	public NativeArray<float> auxMap; // Ceiling Map in Hell, Bottom Map in Core and Ground Map in Surface (see ProtoChunk.groundMap)
	public NativeArray<float> rimHeightMap; // Heights around a Hell chunk, for fluid rims (see HellRim)
	public NativeList<PerlinWormSegment> perlinWormSegments; // PerlinWormCave segments that reach the chunk (see WorldGenerator.GatherPerlinWormSegments)
	public NativeList<RiverNode> riverNodes; // River nodes that reach the chunk, and the first node and node count of every stretch of them (see WorldGenerator.GatherRiverNodes)
	public NativeList<int2> riverRuns;
	public NativeList<int3> riverJoins; // Per stretch: its river among the gathered ones, the river it flows into and the lake it flows into (-1 for none)
	public NativeList<RiverLake> riverLakes; // Lakes that reach the chunk, with the heights and mask of the pivots of their boxes (see WorldGenerator.GatherRiverNodes)
	public NativeList<ushort> lakePivots;
	public NativeList<byte> lakeMask;
	public NativeArray<int2> riverMap; // Open river water over every column (see CarveRiversJob)
	public NativeList<int2> fluidStates; // Voxel index and liquid state of the flowing river voxels (see CarveRiversJob)

	public JobHandle handle;
	public ChunkPos pos;
	public byte biome;
	public BiomeNeighborhood neighborhood; // Biomes around the chunk, used to blend biome borders (Surface and Hell)
	public bool isActive = false;


	public GenerationSlot(){
		this.voxels = new NativeArray<ushort>(VOXEL_COUNT, Allocator.Persistent);
		this.heightMap = new NativeArray<float>(MAP_SIZE, Allocator.Persistent);
		this.auxMap = new NativeArray<float>(MAP_SIZE, Allocator.Persistent);
		this.rimHeightMap = new NativeArray<float>(HellRim.MapSize(), Allocator.Persistent);
		this.perlinWormSegments = new NativeList<PerlinWormSegment>(256, Allocator.Persistent);
		this.riverNodes = new NativeList<RiverNode>(256, Allocator.Persistent);
		this.riverRuns = new NativeList<int2>(8, Allocator.Persistent);
		this.riverJoins = new NativeList<int3>(8, Allocator.Persistent);
		this.riverLakes = new NativeList<RiverLake>(4, Allocator.Persistent);
		this.lakePivots = new NativeList<ushort>(1024, Allocator.Persistent);
		this.lakeMask = new NativeList<byte>(1024, Allocator.Persistent);
		this.riverMap = new NativeArray<int2>(Chunk.chunkWidth*Chunk.chunkWidth, Allocator.Persistent);
		this.fluidStates = new NativeList<int2>(64, Allocator.Persistent);
	}

	// Prepares the slot to generate the terrain of a chunk
	public void Begin(ChunkPos pos){
		this.pos = pos;
		this.isActive = true;

		Clear(this.voxels);
		Clear(this.heightMap);
		Clear(this.auxMap);
		Clear(this.rimHeightMap);
		this.perlinWormSegments.Clear();
		this.riverNodes.Clear();
		this.riverRuns.Clear();
		this.riverJoins.Clear();
		this.riverLakes.Clear();
		this.lakePivots.Clear();
		this.lakeMask.Clear();
		Clear(this.riverMap);
		this.fluidStates.Clear();
	}

	// Waits for the terrain jobs and copies the result into a ProtoChunk
	public void CompleteInto(ProtoChunk proto){
		this.handle.Complete();

		this.voxels.CopyTo(proto.voxels);
		this.heightMap.CopyTo(proto.heightMap);
		this.auxMap.CopyTo(proto.groundMap);
		proto.pos = this.pos;
		proto.biome = this.biome;
		proto.neighborhood = this.neighborhood;
		proto.fluidStates.Clear();

		for(int i=0; i < this.riverMap.Length; i++)
			proto.waterMap[i] = this.riverMap[i].x;

		for(int i=0; i < this.fluidStates.Length; i++)
			proto.fluidStates.Add(this.fluidStates[i]);
	}

	public void Release(){
		this.handle = default(JobHandle);
		this.isActive = false;
	}

	public void Dispose(){
		this.handle.Complete();

		this.voxels.Dispose();
		this.heightMap.Dispose();
		this.auxMap.Dispose();
		this.rimHeightMap.Dispose();
		this.perlinWormSegments.Dispose();
		this.riverNodes.Dispose();
		this.riverRuns.Dispose();
		this.riverJoins.Dispose();
		this.riverLakes.Dispose();
		this.lakePivots.Dispose();
		this.lakeMask.Dispose();
		this.riverMap.Dispose();
		this.fluidStates.Dispose();
	}

	private static unsafe void Clear<T>(NativeArray<T> array) where T : struct{
		UnsafeUtility.MemClear(array.GetUnsafePtr(), (long)array.Length * UnsafeUtility.SizeOf<T>());
	}
}
