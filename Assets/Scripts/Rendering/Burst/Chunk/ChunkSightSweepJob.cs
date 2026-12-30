using Unity.Mathematics;
using Unity.Jobs;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;

/*
Finds the chunks that could be seen from the camera, walking from cell to cell through connected sides (see SightCells and ChunkVisibility).
A straight line of sight never turns back on any axis, so each of the 8 octants around the camera is walked on its own, in 3 fixed directions.
Going through its cells in that order means every cell is read once, after all the cells that can lead to it
*/
[BurstCompile]
public struct ChunkSightSweepJob : IJobParallelFor{
	public const int OCTANTS = 8;

	// Cells of the window on each axis. Chunks are ordered by layer, x and z, each with its cells from bottom to top
	[ReadOnly]
	public int3 size;
	// Cells the camera is in or very close to, both included
	[ReadOnly]
	public int3 startMin;
	[ReadOnly]
	public int3 startMax;
	[ReadOnly]
	public NativeArray<ushort> cells;

	// 1 for each chunk that could be seen. Octants share chunks, but they only ever write the same 1
	[NativeDisableParallelForRestriction]
	[NativeDisableContainerSafetyRestriction]
	public NativeArray<byte> seen;


	public void Execute(int octant){
		int3 step = new int3((octant & 1) == 0 ? 1 : -1, (octant & 2) == 0 ? 1 : -1, (octant & 4) == 0 ? 1 : -1);
		int3 first = new int3(step.x > 0 ? startMin.x : startMax.x, step.y > 0 ? startMin.y : startMax.y, step.z > 0 ? startMin.z : startMax.z);

		// Sides a cell is entered and left through in this octant
		int inX = step.x > 0 ? 0 : 1;
		int inY = step.y > 0 ? 2 : 3;
		int inZ = step.z > 0 ? 4 : 5;
		int outX = 1 - inX;
		int outY = 5 - inY;
		int outZ = 9 - inZ;

		int xToX = SightCells.Pair(inX, outX);
		int xToY = SightCells.Pair(inX, outY);
		int xToZ = SightCells.Pair(inX, outZ);
		int yToX = SightCells.Pair(inY, outX);
		int yToY = SightCells.Pair(inY, outY);
		int yToZ = SightCells.Pair(inY, outZ);
		int zToX = SightCells.Pair(inZ, outX);
		int zToY = SightCells.Pair(inZ, outY);
		int zToZ = SightCells.Pair(inZ, outZ);

		// Whether sight reaches the next cell on each axis, from the last cells walked
		NativeArray<bool> fromX = new NativeArray<bool>(size.z*size.y, Allocator.Temp);
		NativeArray<bool> fromZ = new NativeArray<bool>(size.y, Allocator.Temp);
		bool fromY;

		for(int x=first.x; x >= 0 && x < size.x; x+=step.x){
			for(int y=0; y < size.y; y++)
				fromZ[y] = false;

			for(int z=first.z; z >= 0 && z < size.z; z+=step.z){
				fromY = false;

				for(int y=first.y; y >= 0 && y < size.y; y+=step.y){
					int slice = z*size.y + y;
					bool enteredX = fromX[slice];
					bool enteredY = fromY;
					bool enteredZ = fromZ[y];

					// The camera sees out of its cells through every side
					if(IsStart(x, y, z)){
						seen[ChunkIndex(x, y, z)] = 1;
						fromX[slice] = true;
						fromY = true;
						fromZ[y] = true;
						continue;
					}

					if(!enteredX && !enteredY && !enteredZ){
						fromX[slice] = false;
						fromY = false;
						fromZ[y] = false;
						continue;
					}

					int chunk = ChunkIndex(x, y, z);
					int cell = cells[chunk*SightCells.COUNT + y%SightCells.COUNT];

					seen[chunk] = 1;

					fromX[slice] = (enteredX && (cell & xToX) != 0) || (enteredY && (cell & yToX) != 0) || (enteredZ && (cell & zToX) != 0);
					fromY = (enteredX && (cell & xToY) != 0) || (enteredY && (cell & yToY) != 0) || (enteredZ && (cell & zToY) != 0);
					fromZ[y] = (enteredX && (cell & xToZ) != 0) || (enteredY && (cell & yToZ) != 0) || (enteredZ && (cell & zToZ) != 0);
				}
			}
		}

		fromX.Dispose();
		fromZ.Dispose();
	}

	private bool IsStart(int x, int y, int z){
		return x >= startMin.x && x <= startMax.x && y >= startMin.y && y <= startMax.y && z >= startMin.z && z <= startMax.z;
	}

	private int ChunkIndex(int x, int y, int z){
		return ((y/SightCells.COUNT)*size.x + x)*size.z + z;
	}
}
