using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;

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
	}

	private static unsafe void Clear<T>(NativeArray<T> array) where T : struct{
		UnsafeUtility.MemClear(array.GetUnsafePtr(), (long)array.Length * UnsafeUtility.SizeOf<T>());
	}
}
