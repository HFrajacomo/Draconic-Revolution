using UnityEngine;
using Unity.Mathematics;
using Unity.Jobs;
using Unity.Burst;
using Unity.Collections;

/*
Finds the visible faces of a chunk, in parallel slices of the padded snapshot (see PaddedChunk), one per x coordinate.
Each slice writes MeshRecords to its own buffer of the records stream, with the light of every face already calculated.
MergeChunkMeshJob then turns the records into mesh data, reading the slices in order
*/
[BurstCompile]
public struct BuildChunkJob : IJobParallelFor{
	[ReadOnly]
	public ChunkPos pos;
	[ReadOnly]
	public bool hasTop; // If the snapshot border above the chunk was filled by the upper chunk
	[ReadOnly]
	public bool hasBottom; // If the snapshot border below the chunk was filled by the lower chunk
	[ReadOnly]
	public bool canRain;

	// Padded Snapshot
	[ReadOnly]
	public NativeArray<ushort> blocks;
	[ReadOnly]
	public NativeArray<byte> light;
	[ReadOnly]
	public NativeArray<byte> heights;
	[ReadOnly]
	public NativeArray<ushort> paddedState; // VoxelMetadata state, border voxels included

	// Chunk-only Data
	[ReadOnly]
	public NativeArray<ushort> hp;
	[ReadOnly]
	public NativeArray<byte> renderMap;

	// Output
	public NativeStream.Writer records;

	// Block Encyclopedia Data
	[ReadOnly]
	public NativeArray<bool> blockTransparent;
	[ReadOnly]
	public NativeArray<bool> objectTransparent;
	[ReadOnly]
	public NativeArray<bool> blockSeamless;
	[ReadOnly]
	public NativeArray<bool> objectSeamless;
	[ReadOnly]
	public NativeArray<bool> blockInvisible;
	[ReadOnly]
	public NativeArray<bool> objectInvisible;
	[ReadOnly]
	public NativeArray<ShaderIndex> blockMaterial;
	[ReadOnly]
	public NativeArray<ShaderIndex> objectMaterial;
	[ReadOnly]
	public NativeArray<bool> blockWashable;
	[ReadOnly]
	public NativeArray<bool> objectWashable;
	[ReadOnly]
	public NativeArray<bool> blockDrawLiquid;
	[ReadOnly]
	public NativeArray<bool> blockLiquid;
	[ReadOnly]
	public NativeArray<ushort> blockHP;
	[ReadOnly]
	public NativeArray<ushort> objectHP;


	public void Execute(int index){
		int x = index-1;
		ushort thisBlock;
		ushort neighborBlock;
		ushort neighborState;
		ushort neighborHP;
		ushort thisState;
		bool isBlock;
		bool isTransparent;
		int ii;
		int y;
		bool isInBorder;
		bool isSurfaceChunk;
		int3 c;
		int decalCode;
		int yMin = 0;
		byte floor;

		isSurfaceChunk = pos.y == Chunk.chunkMaxY;

		records.BeginForEachIndex(index);

			for(int z=-1; z<=Chunk.chunkWidth; z++){
				isInBorder = false;
				yMin = 0;

				if(x == -1 || z == -1 || x == Chunk.chunkWidth || z == Chunk.chunkWidth){
					if(CheckCorner(x, z))
						continue;

					if(x == -1)
						y = renderMap[z];
					else if(x == Chunk.chunkWidth)
						y = renderMap[(Chunk.chunkWidth-1)*Chunk.chunkWidth+z];
					else if(z == -1)
						y = renderMap[x*Chunk.chunkWidth];
					else
						y = renderMap[x*Chunk.chunkWidth+(Chunk.chunkWidth-1)];
				}
				else{
					y = renderMap[x*Chunk.chunkWidth+z];

					if(y == Chunk.chunkDepth-1 && isSurfaceChunk)
						y++;
					if(hasTop && y == Chunk.chunkDepth-1){
						y = Chunk.chunkDepth;
					}
					if(hasBottom){
						yMin = -1;
					}
				}

				for(; y >= yMin; y--){
					isInBorder = CheckBorder(x, y, z);

					if(y == Chunk.chunkDepth && isSurfaceChunk && !hasTop){
						thisBlock = 0;
						thisState = 0;
						isBlock = true;
					}
					else{
						thisBlock = GetBlockData(x, y, z);
						thisState = GetBlockState(x, y, z);
						isBlock = thisBlock <= ushort.MaxValue/2;
					}

		    		// Handles DrawLiquid cases
		    		if(isBlock){
			    		if(blockDrawLiquid[thisBlock] && !isInBorder){
			    			bool isABlock;
			    			int3 auxC;
			    			int i = 4;

				    		if(y >= Chunk.chunkDepth)
				    			continue;

				    		if(y < 0)
				    			continue;

		    				auxC = GetCoords(x, y, z, i);
				    		neighborBlock = GetBlockData(auxC.x, auxC.y, auxC.z);
				    		neighborState = GetBlockState(auxC.x, auxC.y, auxC.z);
				    		isABlock = neighborBlock <= ushort.MaxValue/2;

				    		// A full liquid under the same liquid has no visible top
				    		if(neighborBlock != thisBlock || !IsFullLiquidState(thisState)){
					    		if(isABlock){
						    		if(blockSeamless[thisBlock]){
						    			if(!CheckSeams(thisBlock, neighborBlock, thisState, neighborState)){
						    				WriteFace(x, y, z, i, thisBlock, y == Chunk.chunkDepth & isSurfaceChunk, false, inset:blockLiquid[thisBlock] && neighborBlock != 0 && blockTransparent[neighborBlock] && !blockLiquid[neighborBlock]);
						    			}
						    		}
						    	}
						    	else{
						    		if(objectSeamless[thisBlock]){
						    			if(!CheckSeams(thisBlock, neighborBlock, thisState, neighborState)){
						    				WriteFace(x, y, z, i, thisBlock, y == Chunk.chunkDepth & isSurfaceChunk, false);
						    			}
						    		}
						    	}
					    	}
			    		}
		    		}

		    		// Foliage blocks of the chunk become instances of the FoliageRenderer. They are transparent, so the faces around them are still found below
		    		if(isBlock && !isInBorder && IsFoliage(blockMaterial[thisBlock]))
		    			WriteFoliage(x, y, z, thisBlock);

		    		// Transparency
		    		if(isBlock){
		    			isTransparent = blockTransparent[thisBlock];
		    		}
		    		else{
		    			isTransparent = objectTransparent[ushort.MaxValue - thisBlock];
		    		}

		    		if(isTransparent){
				    	for(int i=0; i<6; i++){
				    		if(x == -1 && i != 1)
				    			continue;

				    		if(x == Chunk.chunkWidth && i != 3)
				    			continue;

				    		if(z == -1 && i != 0)
				    			continue;

				    		if(z == Chunk.chunkWidth && i != 2)
				    			continue;

				    		if(y == Chunk.chunkDepth && i != 5)
				    			continue;

				    		if(y == -1 && i != 4)
				    			continue;

				    		c = GetCoords(x, y, z, i);
				    		ii = InvertDir(i);

				    		if(CheckBorder(c.x, c.y, c.z))
				    			continue;

				    		if(!hasBottom)
					    		if(c.y == 0 && ii == 5)
					    			continue;

					    	if(!hasTop)
					    		if(c.y == Chunk.chunkDepth-1 && ii == 4 && !isSurfaceChunk){
					    			continue;
				    		}

				    		neighborBlock = GetBlockData(c.x, c.y, c.z);
				    		neighborState = GetBlockState(c.x, c.y, c.z);
				    		neighborHP = GetBlockHP(c.x, c.y, c.z);
				    		isBlock = neighborBlock <= ushort.MaxValue/2;

				    		if(neighborBlock == 0)
				    			continue;

				    		// Foliage is never drawn as cube faces (see WriteFoliage)
				    		if(isBlock && IsFoliage(blockMaterial[neighborBlock]))
				    			continue;

				    		// Handles Objects. Only the first record of each Object is used (see MergeChunkMeshJob)
				    		if(!isBlock){
				    			WriteFace(c.x, c.y, c.z, ii, neighborBlock, y == Chunk.chunkDepth & isSurfaceChunk, true);
				    			continue;
				    		}

			    			// Cuts down handling of DrawLiquid blocks here
			    			if(blockDrawLiquid[neighborBlock] && i == 4)
			    				continue;

			    			// A full liquid under the same liquid has no visible top
			    			if(i == 5 && neighborBlock == thisBlock && blockDrawLiquid[neighborBlock] && IsFullLiquidState(neighborState))
			    				continue;

			    			floor = 0;

			    			// Side faces between voxels of the same liquid only show the part above the other voxel's surface
			    			if(ii < 4 && IsSameLiquid(thisBlock, neighborBlock)){
			    				if(!LiquidFaceFloor(neighborState, thisState, ii, out floor))
			    					continue;
			    			}
							// Handles Seamless blocks
			    			else if(blockSeamless[neighborBlock]){
				    			if(CheckSeams(thisBlock, neighborBlock, thisState, neighborState)){
				    				continue;
				    			}
			    			}

						    // Liquid faces touching another transparent block are inset, or both faces would share the plane and z-fight
						    WriteFace(c.x, c.y, c.z, ii, neighborBlock, y == Chunk.chunkDepth & isSurfaceChunk, false, inset:blockLiquid[neighborBlock] && thisBlock != 0 && thisBlock <= ushort.MaxValue/2 && !blockLiquid[thisBlock], floor:floor);

				    		if(neighborBlock <= ushort.MaxValue/2){
				    			if(neighborHP == 0 || neighborHP == ushort.MaxValue || neighborHP == blockHP[neighborBlock])
				    				continue;
				    		}
				    		else{
				    			if(neighborHP == 0 || neighborHP == ushort.MaxValue || neighborHP == objectHP[neighborBlock])
				    				continue;			    			
				    		}

				    		decalCode = GetDecalStage(neighborBlock, neighborHP);

			    			if(decalCode >= 0)
			    				WriteDecal(c.x, c.y, c.z, ii, decalCode);
					    } // faces loop
					}
	    		} // y loop
	    	} // z loop

	    records.EndForEachIndex();
    }

    private int InvertDir(int i){
    	if(i == 0)
    		return 2;
    	if(i == 1)
    		return 3;
    	if(i == 2)
    		return 0;
    	if(i == 3)
    		return 1;
    	if(i == 4)
    		return 5;
    	if(i == 5)
    		return 4;
    	return 0;
    }

    private bool CheckCorner(int x, int z){
    	return ((x == -1 || x == Chunk.chunkWidth) && (z == -1 || z == Chunk.chunkWidth));
    }

    private bool CheckCorner(int x, int y, int z){
    	if(y != -1 && y != Chunk.chunkDepth)
    		return ((x == -1 || x == Chunk.chunkWidth) && (z == -1 || z == Chunk.chunkWidth));
    	else
    		return (x == -1 || x == Chunk.chunkWidth || z == -1 || z == Chunk.chunkWidth);
    }

    private bool CheckBorder(int x, int y, int z){
    	return ((x == -1 || x == Chunk.chunkWidth) || (z == -1 || z == Chunk.chunkWidth)) || (y == -1 || y == Chunk.chunkDepth);
    }

	private int3 GetCoords(int x, int y, int z, int dir){
		return new int3(x, y, z) + VoxelData.offsets[dir];
	}

	// Gets the block from the padded snapshot. Borders of missing vertical neighbors are filled with air
	private ushort GetBlockData(int x, int y, int z){
		return blocks[PaddedChunk.Index(x, y, z)];
	}

	// Gets the state from the padded snapshot. Borders of missing vertical neighbors read 0
	private ushort GetBlockState(int x, int y, int z){
		return paddedState[PaddedChunk.Index(x, y, z)];
	}

	private ushort GetBlockHP(int x, int y, int z){
		return hp[x*Chunk.chunkWidth*Chunk.chunkDepth+y*Chunk.chunkWidth+z];	
	}

	public int GetDecalStage(ushort block, ushort hp){
		float hpPercentage;

		if(block <= ushort.MaxValue/2)
			hpPercentage = (float)hp / (float)blockHP[block];
		else
			hpPercentage = (float)hp / (float)objectHP[ushort.MaxValue - block];

		if(hpPercentage > 1f)
			hpPercentage = 1f;

	    for(int i=0; i < Constants.DECAL_STAGE_SIZE; i++){
			if(hpPercentage <= Constants.DECAL_STAGE_PERCENTAGE[i])
				return (Constants.DECAL_STAGE_SIZE - 1) - i;
		}

		return -1;
	}

	// Gets neighbor height
	private byte GetNeighborHeight(int x, int z, int dir){
		// Y value doesn't matter here
		int3 coord = new int3(x, 0, z) + VoxelData.offsets[dir];

		return heights[PaddedChunk.MapIndex(coord.x, coord.z)];
	}

	// Gets neighbor light level
	private int GetNeighborLight(int x, int y, int z, int dir, bool isNatural=true){
		return GetNeighborLight(x, y, z, VoxelData.offsets[dir], isNatural:isNatural);
	}

	// Gets neighbor light level. Light outside of the snapshot border of missing vertical neighbors is 0
	private int GetNeighborLight(int x, int y, int z, int3 dir, bool isNatural=true){
		int3 coord = new int3(x, y, z) + dir;
		byte value = light[PaddedChunk.Index(coord.x, coord.y, coord.z)];

		if(isNatural)
			return value & 0x0F;
		return value >> 4;
	}

    // Checks if neighbor is transparent or invisible
    private bool CheckPlacement(int neighborBlock){
    	if(neighborBlock <= ushort.MaxValue/2)
    		return blockTransparent[neighborBlock] || blockInvisible[neighborBlock];
    	else
			return objectTransparent[ushort.MaxValue-neighborBlock] || objectInvisible[ushort.MaxValue-neighborBlock];
    }

    // Checks if seamlesses are side by side
    private bool CheckSeams(int thisBlock, int neighborBlock, ushort thisState, ushort neighborState){
    	bool thisSeamless;
    	bool neighborSeamless;


    	if(thisBlock <= ushort.MaxValue/2)
    		thisSeamless = blockSeamless[thisBlock];
    	else
    		thisSeamless = objectSeamless[ushort.MaxValue-thisBlock];

    	if(neighborBlock <= ushort.MaxValue/2)
    		neighborSeamless = blockSeamless[neighborBlock];
    	else
    		neighborSeamless = objectSeamless[ushort.MaxValue-neighborBlock];

    	if(!thisSeamless || !neighborSeamless)
    		return false;

    	// Different leaves join like the same leaves: both would draw a face on the shared plane, and the wind moves both the same way, so they'd z-fight
    	if(thisBlock != neighborBlock)
    		return IsLeaves(thisBlock) && IsLeaves(neighborBlock);

    	// The state only splits seams between liquids, where it's the fluid level. The state of other seamless blocks (leaves, ice) isn't drawn,
    	// like the opt-out bit of leaves. Only top and bottom faces of liquids get here, side faces use LiquidFaceFloor
    	if(thisBlock <= ushort.MaxValue/2 && blockLiquid[thisBlock])
    		return thisState == neighborState;

    	return true;
    }

    // Both voxels are the same liquid block
    private bool IsSameLiquid(int thisBlock, int neighborBlock){
    	return thisBlock == neighborBlock && thisBlock <= ushort.MaxValue/2 && blockLiquid[thisBlock];
    }

    /*
    A side face between 2 voxels of the same liquid shows only the part of the face that sticks out above the other voxel's surface.
    Every state has its own shape (see LiquidMeshData), so even 2 voxels of the same sloped state can meet at different heights, and the
    lower part of a face is always inside the other voxel's liquid. Drawing it would double the transparent faces on the same plane.
    Returns false if the face is completely covered. Otherwise, floor holds the other voxel's surface height under each top corner of the face,
    which MergeChunkMeshJob uses as the bottom of the face (see MeshRecord.floor)
    */
    private bool LiquidFaceFloor(ushort faceState, ushort otherState, int dir, out byte floor){
    	int top0, top1, other0, other1;

    	LiquidEdge(faceState, dir, out top0, out top1);
    	LiquidEdge(otherState, InvertDir(dir), out other0, out other1);

    	// The other voxel's face looks the other way, so its corner 1 is above the same spot as corner 0 of this face
    	floor = (byte)(other1 | (other0 << 4));

    	return top0 > other1 || top1 > other0;
    }

    // Blocks drawn with the Leaves material. Objects never are
    private bool IsLeaves(int block){
    	return block <= ushort.MaxValue/2 && blockMaterial[block] == ShaderIndex.LEAVES;
    }

    private bool Boolean(byte a){
    	if(a == 0)
    		return false;
    	return true;
    }

    // Writes the record of a face. Faces of Objects become Object records, since Objects are added by PrepareAssetsJob
    private void WriteFace(int x, int y, int z, int dir, ushort blockCode, bool isSurfaceBlock, bool isObject, bool inset=false, byte floor=0){
    	MeshRecord record = new MeshRecord();
    	ShaderIndex renderThread;
    	int4 natural, extra;
    	byte dampness;

    	if(blockCode <= ushort.MaxValue/2)
    		renderThread = blockMaterial[blockCode];
    	else
    		renderThread = objectMaterial[ushort.MaxValue-blockCode];

    	record.x = (short)x;
    	record.y = (short)y;
    	record.z = (short)z;
    	record.dir = (byte)dir;
    	record.block = blockCode;
    	record.material = (byte)renderThread;
    	record.isObject = isObject;
    	record.inset = inset;
    	record.floor = floor;

    	if(renderThread == ShaderIndex.ASSETS || renderThread == ShaderIndex.ASSETS_SOLID || renderThread == ShaderIndex.ANIMATED_OBJECTS){
    		record.kind = MeshRecord.OBJECT;
    	}
    	else{
    		record.kind = MeshRecord.FACE;
    		CalculateFaceLight(x, y, z, dir, isSurfaceBlock, out natural, out extra, out dampness);
    		record.natural = MeshRecord.Pack(natural);
    		record.extra = MeshRecord.Pack(extra);
    		record.dampness = dampness;

    		if(renderThread == ShaderIndex.LEAVES)
    			record.pinned = PinnedCorners(x, y, z, dir);
    	}

    	records.Write(record);
    }

    /*
    The leaf wind only moves vertices sideways, so a leaf face slides flat over the faces of the blocks next to it and z-fights with them.
    Corners that touch a block drawn as cube faces are kept still (bit i = vertex i of the face, see IsLeafAnchor).
    Every voxel is centered on integer coordinates, so vertex i of the face is at its position + v*0.5, and the 8 voxels around that corner are position + (a*v.x, b*v.y, c*v.z), with a, b and c being 0 or 1.
    It only depends on the corner, so every face sharing a corner agrees, also across chunk borders, since the padded snapshot has all neighbors
    */
    private byte PinnedCorners(int x, int y, int z, int dir){
    	byte pinned = 0;
    	int3 v;

    	for(int i=0; i < 4; i++){
    		v = (int3)(float3)CubeMeshData.vertices[CubeMeshData.faceTriangles[dir*4+i]];

    		if(IsCornerAnchored(x, y, z, v))
    			pinned |= (byte)(1 << i);
    	}

    	return pinned;
    }

    private bool IsCornerAnchored(int x, int y, int z, int3 v){
    	for(int a=0; a <= 1; a++){
    		for(int b=0; b <= 1; b++){
    			for(int c=0; c <= 1; c++){
    				if(a == 0 && b == 0 && c == 0)
    					continue;
    				if(IsLeafAnchor(GetBlockData(x + a*v.x, y + b*v.y, z + c*v.z)))
    					return true;
    			}
    		}
    	}

    	return false;
    }

    // Blocks drawn as cube faces of the chunk mesh, which a swaying leaf face could slide over and z-fight with.
    // Air, invisible blocks, other leaves, Foliage (grass blades) and Objects (models) don't hold leaves still
    private bool IsLeafAnchor(ushort block){
    	if(block == 0 || block > ushort.MaxValue/2)
    		return false;
    	if(blockInvisible[block])
    		return false;

    	return DrawsCubeFaces(blockMaterial[block]);
    }

    // Materials whose blocks are drawn as cube faces of the chunk mesh. Any other material (leaves, foliage, models) has no flat faces for leaves to z-fight with
    private bool DrawsCubeFaces(ShaderIndex material){
    	return material == ShaderIndex.OPAQUE || material == ShaderIndex.ICE
    		|| material == ShaderIndex.WATER || material == ShaderIndex.LAVA;
    }

    // Materials whose blocks are drawn by the FoliageRenderer: grass blades and Ground Cover (sticks)
    private bool IsFoliage(ShaderIndex material){
    	return material == ShaderIndex.FOLIAGE || material == ShaderIndex.GROUND_COVER;
    }

    /*
    Writes the record of a Foliage block (see IsFoliage), drawn by the FoliageRenderer instead of the chunk mesh.
    It takes the light of its own voxel, which is transparent and doesn't affect light, so it's as lit as the top face of the block below it
    */
    private void WriteFoliage(int x, int y, int z, ushort blockCode){
    	MeshRecord record = new MeshRecord();
    	byte value = light[PaddedChunk.Index(x, y, z)];

    	record.kind = MeshRecord.FOLIAGE;
    	record.x = (short)x;
    	record.y = (short)y;
    	record.z = (short)z;
    	record.block = blockCode;
    	record.material = (byte)blockMaterial[blockCode];
    	record.natural = (ushort)(value & 0x0F);
    	record.extra = (ushort)(value >> 4);
    	record.dampness = ToByte(this.canRain && y > heights[PaddedChunk.MapIndex(x, z)]);

    	records.Write(record);
    }

    private void WriteDecal(int x, int y, int z, int dir, int decal){
    	MeshRecord record = new MeshRecord();

    	record.kind = MeshRecord.DECAL;
    	record.x = (short)x;
    	record.y = (short)y;
    	record.z = (short)z;
    	record.dir = (byte)dir;
    	record.decal = (byte)decal;

    	records.Write(record);
    }

	/*
	Light levels of the 4 corners of a face (natural and extra light) and its dampness.
	Corners leave out the light that can't reach them (see SetCorner), so the side voxels that block light are found once for both kinds of light
	*/
	private void CalculateFaceLight(int x, int y, int z, int dir, bool fullLight, out int4 natural, out int4 extra, out byte dampness){
		int maxLightLevel = 15;
		int currentLightLevel = GetNeighborLight(x, y, z, dir);
		int currentExtraLevel = GetNeighborLight(x, y, z, dir, isNatural:false);
		byte height = GetNeighborHeight(x, z, dir);
		int3 auxPos = new int3(x,y,z) + VoxelData.offsets[dir];
		bool naturalFull = currentLightLevel == maxLightLevel || fullLight;
		bool extraFull = currentExtraLevel == maxLightLevel;
		int4 sides = default(int4);
		int blocking = 0;

		dampness = ToByte(this.canRain && y > height);

		if(!naturalFull || !extraFull){
			sides = CornerSides(dir);
			blocking = BlockingSides(auxPos, sides);
		}

		// If light is full blown
		if(naturalFull)
			natural = new int4(maxLightLevel);
		else
			natural = SetCorner(auxPos, currentLightLevel, sides, blocking, true);

		if(extraFull)
			extra = new int4(maxLightLevel);
		else
			extra = SetCorner(auxPos, currentExtraLevel, sides, blocking, false);
	}

	// Directions of the 4 voxels beside the voxel in front of a face, in the order of its corners: corner i is between sides i and i+1
	private int4 CornerSides(int dir){
		switch(dir){
			case 0: return new int4(1, 4, 3, 5);	// North
			case 1: return new int4(2, 4, 0, 5);	// East
			case 2: return new int4(3, 4, 1, 5);	// South
			case 3: return new int4(0, 4, 2, 5);	// West
			case 4: return new int4(1, 2, 3, 0);	// Up
			default: return new int4(1, 0, 3, 2);	// Down
		}
	}

	// Bit i is set when side i of the voxel in front of a face (see CornerSides) blocks light
	private int BlockingSides(int3 pos, int4 sides){
		int mask = 0;

		for(int i=0; i < 4; i++){
			if(BlocksLight(pos + VoxelData.offsets[sides[i]]))
				mask |= 1 << i;
		}

		return mask;
	}

	// Same test the light engine uses to stop light (see CalculateShadowMapJob)
	private bool BlocksLight(int3 coord){
		ushort block = GetBlockData(coord.x, coord.y, coord.z);

		if(block <= ushort.MaxValue/2)
			return !blockTransparent[block];
		return !objectTransparent[ushort.MaxValue-block];
	}

	/*
	Every corner takes the highest light of the 4 voxels around it on the open side of the face: the voxel in front of the face, its two sides and
	the diagonal between them. Light only spreads through the faces of voxels, so when both sides block light, the diagonal can't reach the corner
	and is left out. Otherwise light behind a solid edge, like lava diagonally above a cave ceiling, would light the corner.
	Faces that share a vertex in the same plane have open voxels in front of them, so they never leave out that vertex's diagonal and stay seamless
	*/
	private int4 SetCorner(int3 pos, int currentLightLevel, int4 sides, int blocking, bool isNatural){
		int4 sideLight = new int4(
			GetNeighborLight(pos.x, pos.y, pos.z, sides.x, isNatural:isNatural),
			GetNeighborLight(pos.x, pos.y, pos.z, sides.y, isNatural:isNatural),
			GetNeighborLight(pos.x, pos.y, pos.z, sides.z, isNatural:isNatural),
			GetNeighborLight(pos.x, pos.y, pos.z, sides.w, isNatural:isNatural)
		);
		int4 corners = default(int4);
		int next, diagonalLight;
		int3 diagonal;

		for(int i=0; i < 4; i++){
			next = (i+1) & 3;
			diagonalLight = 0;

			if((blocking & (1 << i)) == 0 || (blocking & (1 << next)) == 0){
				diagonal = VoxelData.offsets[sides[i]] + VoxelData.offsets[sides[next]];
				diagonalLight = GetNeighborLight(pos.x, pos.y, pos.z, diagonal, isNatural:isNatural);
			}

			corners[i] = Max(sideLight[i], sideLight[next], diagonalLight, currentLightLevel);
		}

		return corners;
	}

    /*
    Returns the maximum between light levels
    */
    private int Max(int a, int b, int c, int d){
    	int maximum = a;

    	if(maximum - b < 0)
    		maximum = b;
    	if(maximum - c < 0)
    		maximum = c;
    	if(maximum - d < 0)
    		maximum = d;
    	return maximum;
    }

	// Cube Mesh Data get verts
	public static void faceVertices(NativeArray<Vector3> fv, int dir, float scale, Vector3 pos)
	{
		for (int i = 0; i < fv.Length; i++)
		{
			fv[i] = (CubeMeshData.vertices[CubeMeshData.faceTriangles[dir*4+i]] * scale) + pos;
		}
	}

	// Gets the vertices of a given state in a liquid
	
	public static void VertsByState(NativeArray<Vector3> fv, int dir, ushort s, Vector3 pos, float scale=0.5f){
        if(s == ushort.MaxValue)
            s = 0;

		// Falling and Landed liquids are full blocks
		if(s >= 19 && s <= 23){
		    for (int i = 0; i < fv.Length; i++)
		    {
		    	fv[i] = (LiquidMeshData.verticesOnState[LiquidMeshData.faceTriangles[dir*4+i]] * scale) + pos;
		    }
		}
		else{
		    for (int i = 0; i < fv.Length; i++)
		    {
		    	fv[i] = (LiquidMeshData.verticesOnState[((int)s*8)+ LiquidMeshData.faceTriangles[dir*4+i]] * scale) + pos;
		    }
		}
	}


	/*
	Gets the heights of the 2 top corners (vertices 0 and 1) of a side face of a liquid state, in quarters of a block above the bottom of the voxel.
	Vertex 3 of a side face is below vertex 0 and vertex 2 is below vertex 1. Reads the same table as VertsByState, so full states read 4
	*/
	public static void LiquidEdge(ushort s, int dir, out int h0, out int h1){
		// Falling and Landed liquids are full blocks, like Still 3 (and ushort.MaxValue, the state of a voxel without metadata)
		int start = s <= 18 ? s*8 : 0;

		h0 = (int)math.round((LiquidMeshData.verticesOnState[start + LiquidMeshData.faceTriangles[dir*4]].y + 1f) * 2f);
		h1 = (int)math.round((LiquidMeshData.verticesOnState[start + LiquidMeshData.faceTriangles[dir*4+1]].y + 1f) * 2f);
	}

	// Checks if a liquid state fills the whole voxel
	public static bool IsFullLiquidState(ushort s){
		return s == 0 || s == ushort.MaxValue || (s >= 19 && s <= 23);
	}

	public byte ToByte(bool b){
		if(b)
			return 1;
		return 0;
	}
}
