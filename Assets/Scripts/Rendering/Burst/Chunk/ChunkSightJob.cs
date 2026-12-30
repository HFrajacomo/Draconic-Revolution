using Unity.Mathematics;
using Unity.Jobs;
using Unity.Burst;
using Unity.Collections;

/*
Finds which sides of each cell of a chunk are connected by open space (see SightCells), which tells what can be seen through the cell.
Open voxels are the ones that don't hide the faces behind them, from the same tables BuildChunkJob uses to find the visible faces
*/
[BurstCompile]
public struct ChunkSightJob : IJob{
	private const int ROWS = SightCells.SIZE*SightCells.SIZE;
	// Every run of open voxels leaves the stack once and adds up to 4 more. A row has up to 8 runs
	private const int STACK_SIZE = ROWS*8*4 + 8;

	[ReadOnly]
	public NativeArray<ushort> blocks; // Padded snapshot
	[ReadOnly]
	public NativeArray<bool> blockTransparent;
	[ReadOnly]
	public NativeArray<bool> objectTransparent;
	[ReadOnly]
	public NativeArray<bool> blockInvisible;
	[ReadOnly]
	public NativeArray<bool> objectInvisible;

	public NativeArray<ushort> cells;


	public void Execute(){
		// Open voxels of the cell that weren't flooded yet. One row per x and y, one bit per z
		NativeArray<ushort> rows = new NativeArray<ushort>(ROWS, Allocator.Temp);
		// x = row, y = voxels of the row reached from its neighbor
		NativeArray<int2> stack = new NativeArray<int2>(STACK_SIZE, Allocator.Temp);

		for(int i=0; i < SightCells.COUNT; i++)
			cells[i] = ReadCell(i, rows, stack);

		stack.Dispose();
		rows.Dispose();
	}

	private ushort ReadCell(int cell, NativeArray<ushort> rows, NativeArray<int2> stack){
		int all = 0xFFFF;
		int any = 0;
		int row;

		for(int x=0; x < SightCells.SIZE; x++){
			for(int y=0; y < SightCells.SIZE; y++){
				row = 0;

				for(int z=0; z < SightCells.SIZE; z++){
					if(IsOpen(blocks[PaddedChunk.Index(x, cell*SightCells.SIZE + y, z)]))
						row |= 1 << z;
				}

				rows[x*SightCells.SIZE + y] = (ushort)row;
				all &= row;
				any |= row;
			}
		}

		if(any == 0)
			return SightCells.CLOSED;
		if(all == 0xFFFF)
			return SightCells.OPEN;

		int connections = 0;

		// Each open space is flooded once, connecting the sides it touches
		for(int i=0; i < ROWS; i++){
			while(rows[i] != 0){
				connections |= ConnectSides(Flood(i, rows, stack));

				if(connections == SightCells.OPEN)
					return SightCells.OPEN;
			}
		}

		return (ushort)connections;
	}

	// Removes the open space of the first open voxel of a row. Returns the sides of the cell it touches, one bit per side
	private int Flood(int firstRow, NativeArray<ushort> rows, NativeArray<int2> stack){
		int sides = 0;
		int count = 1;
		int row, open, run, grown, x, y;
		int2 next;

		stack[0] = new int2(firstRow, rows[firstRow] & -rows[firstRow]);

		while(count > 0){
			count--;
			next = stack[count];
			row = next.x;
			open = rows[row];
			run = next.y & open;

			if(run == 0)
				continue;

			// Spreads along the row
			grown = (run | (run << 1) | (run >> 1)) & open;

			while(grown != run){
				run = grown;
				grown = (run | (run << 1) | (run >> 1)) & open;
			}

			rows[row] = (ushort)(open & ~run);
			x = row / SightCells.SIZE;
			y = row % SightCells.SIZE;

			if((run & 1) != 0)
				sides |= 1 << 4;
			if((run & 0x8000) != 0)
				sides |= 1 << 5;

			if(x == 0)
				sides |= 1 << 0;
			else
				Push(row - SightCells.SIZE, run, rows, stack, ref count);

			if(x == SightCells.SIZE-1)
				sides |= 1 << 1;
			else
				Push(row + SightCells.SIZE, run, rows, stack, ref count);

			if(y == 0)
				sides |= 1 << 2;
			else
				Push(row - 1, run, rows, stack, ref count);

			if(y == SightCells.SIZE-1)
				sides |= 1 << 3;
			else
				Push(row + 1, run, rows, stack, ref count);
		}

		return sides;
	}

	private void Push(int row, int run, NativeArray<ushort> rows, NativeArray<int2> stack, ref int count){
		if((rows[row] & run) == 0)
			return;

		stack[count] = new int2(row, run);
		count++;
	}

	private int ConnectSides(int sides){
		int connections = 0;

		for(int a=0; a < SightCells.SIDES; a++){
			if((sides & (1 << a)) == 0)
				continue;

			for(int b=a+1; b < SightCells.SIDES; b++){
				if((sides & (1 << b)) != 0)
					connections |= SightCells.Pair(a, b);
			}
		}

		return connections;
	}

	private bool IsOpen(ushort block){
		if(block <= ushort.MaxValue/2)
			return blockTransparent[block] || blockInvisible[block];

		return objectTransparent[ushort.MaxValue-block] || objectInvisible[ushort.MaxValue-block];
	}
}
