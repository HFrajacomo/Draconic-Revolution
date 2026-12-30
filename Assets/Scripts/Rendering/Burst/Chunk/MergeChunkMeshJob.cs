using UnityEngine;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

/*
Turns the MeshRecords written by BuildChunkJob into mesh data.
Slices are read in order, so the mesh is the same as building the chunk in a single pass
*/
[BurstCompile]
public struct MergeChunkMeshJob : IJob{
	// How far liquid faces touching a non-liquid transparent block are pulled into the liquid
	private const float LIQUID_INSET = 0.004f;

	[ReadOnly]
	public ChunkPos pos;
	[ReadOnly]
	public NativeStream.Reader records;
	[ReadOnly]
	public NativeArray<ushort> state;
	[ReadOnly]
	public NativeArray<int3> blockTiles;
	[ReadOnly]
	public NativeArray<bool> blockNeedRotation;
	[ReadOnly]
	public NativeArray<bool> blockNaturallyRotated;
	[ReadOnly]
	public NativeArray<int2> blockVariationRange;
	[ReadOnly]
	public NativeArray<int> blockVariationTiles;

	// Objects
	public NativeList<int3> loadAssetList;
	public NativeBitArray assetCoordinates; // Indexed by voxel index

	// Collidable faces, indexed by direction*VOXEL_COUNT + voxel index. Merged into the collider by GreedyColliderJob
	public NativeBitArray colliderFaces;

	// Foliage blocks, uploaded to the FoliageRenderer (see FoliageInstance)
	public NativeList<uint2> foliage;

	// Rendering Primitives
	public NativeList<Vector3> verts;
	public NativeList<Vector3> UVs;
	public NativeList<Vector4> lightUV; // w = 1 + damage decal code of Objects (see DamageDecal), or the wind weight of leaf faces (1 sways, 0 still)
	public NativeList<Vector3> normals;
	public NativeList<Vector4> tangents;

	// Decals
	public NativeList<Vector3> decalVerts;
	public NativeList<Vector3> decalNormals;
	public NativeList<Vector2> decalUVs;
	public NativeList<int> decalTris;

	// Render Thread Triangles
	public NativeList<int> normalTris;
	public NativeList<int> liquidTris;
	public NativeList<int> leavesTris;
	public NativeList<int> iceTris;
	public NativeList<int> lavaTris;

	// Cache
	public NativeArray<Vector3> cacheCubeVert;
	public NativeArray<Vector3> cacheCubeUV;
	public NativeArray<Vector4> extraUV;
	public NativeArray<Vector3> cacheCubeNormal;
	public NativeArray<Vector4> cacheCubeTangent;


	public void Execute(){
		int count;
		MeshRecord record;

		Reserve(records.Count());

		for(int i=0; i < records.ForEachCount; i++){
			count = records.BeginForEachIndex(i);

			for(int j=0; j < count; j++){
				record = records.Read<MeshRecord>();

				// Objects are only added once, the first time one of their faces is visible
				if(record.isObject){
					int index = record.x*Chunk.chunkWidth*Chunk.chunkDepth+record.y*Chunk.chunkWidth+record.z;

					if(assetCoordinates.IsSet(index))
						continue;

					assetCoordinates.Set(index, true);
				}

				if(record.kind == MeshRecord.FACE)
					WriteFace(record);
				else if(record.kind == MeshRecord.DECAL)
					BuildDecal(record.x, record.y, record.z, record.dir, record.decal);
				else if(record.kind == MeshRecord.FOLIAGE)
					WriteFoliage(record);
				else
					loadAssetList.Add(new int3(record.x, record.y, record.z));
			}

			records.EndForEachIndex();
		}
	}

	// Ground Cover picks its texture and its turn from its world (X, Z), like the tops of naturallyRotated blocks
	private void WriteFoliage(MeshRecord record){
		if((ShaderIndex)record.material != ShaderIndex.GROUND_COVER){
			foliage.Add(FoliageInstance.Pack(record.x, record.y, record.z, blockTiles[record.block].x, record.natural, record.extra, record.dampness));
			return;
		}

		int2 range = blockVariationRange[record.block];
		int worldX = pos.x*Chunk.chunkWidth + record.x;
		int worldZ = pos.z*Chunk.chunkWidth + record.z;

		// It has no textures (see VoxelLoader.FindTextureVariations)
		if(range.y == 0)
			return;

		int layer = blockVariationTiles[range.x + NaturalRotation.GetVariation(worldX, worldZ, range.y)];

		foliage.Add(FoliageInstance.PackGroundCover(record.x, record.y, record.z, layer, record.natural, record.extra, record.dampness, NaturalRotation.Get(worldX, worldZ)));
	}

	// Makes sure the vertex lists can take every record without growing
	private void Reserve(int recordCount){
		int needed = verts.Length + recordCount*4;

		if(verts.Capacity < needed){
			verts.SetCapacity(needed);
			UVs.SetCapacity(needed);
			lightUV.SetCapacity(needed);
			normals.SetCapacity(needed);
			tangents.SetCapacity(needed);
		}
	}

	private void WriteFace(MeshRecord record){
		int x = record.x;
		int y = record.y;
		int z = record.z;
		int dir = record.dir;
		ShaderIndex renderThread = (ShaderIndex)record.material;
		Vector3 position = new Vector3(x, y+(pos.y*Chunk.chunkDepth), z);
		bool turned = false;
		int naturalTurn = 0;

		if(renderThread == ShaderIndex.WATER || renderThread == ShaderIndex.LAVA){
			BuildChunkJob.VertsByState(cacheCubeVert, dir, state[x*Chunk.chunkWidth*Chunk.chunkDepth+y*Chunk.chunkWidth+z], position);
			LiquidTexture(cacheCubeUV, x, z);

			if(record.floor != 0)
				ClipLiquidFace(cacheCubeVert, record.floor, position.y - 0.5f);
		}
		else{
			BuildChunkJob.faceVertices(cacheCubeVert, dir, 0.5f, position);
			int axis = BlockAxis.Y;

			if(blockNeedRotation[record.block])
				axis = BlockAxis.GetAxis(state[x*Chunk.chunkWidth*Chunk.chunkDepth+y*Chunk.chunkWidth+z]);

			turned = IsTurned(dir, axis);
			AddTexture(cacheCubeUV, dir, record.block, axis, turned);

			if(dir == 4 && blockNaturallyRotated[record.block]){
				naturalTurn = NaturalRotation.Get(pos.x*Chunk.chunkWidth + x, pos.z*Chunk.chunkWidth + z);
				RotateTopTexture(cacheCubeUV, naturalTurn);
			}
		}

		if(renderThread == ShaderIndex.OPAQUE || renderThread == ShaderIndex.ICE)
			colliderFaces.Set(dir*Chunk.chunkWidth*Chunk.chunkWidth*Chunk.chunkDepth + x*Chunk.chunkWidth*Chunk.chunkDepth+y*Chunk.chunkWidth+z, true);

		CalculateNormal(cacheCubeNormal, dir);

		// Pulled against its normal, into the liquid, so it doesn't z-fight with the face of the transparent block it touches
		if(record.inset){
			for(int i=0; i < 4; i++)
				cacheCubeVert[i] = cacheCubeVert[i] - cacheCubeNormal[i]*LIQUID_INSET;
		}

		verts.AddRange(cacheCubeVert);
		int vCount = verts.Length;

		UVs.AddRange(cacheCubeUV);

		// w is the wind weight of leaf faces: 0 keeps corners that touch other blocks still (see BuildChunkJob.PinnedCorners)
		for(int i=0; i < 4; i++)
			extraUV[i] = new Vector4(MeshRecord.Unpack(record.natural, i), MeshRecord.Unpack(record.extra, i), record.dampness, ((record.pinned >> i) & 1) != 0 ? 0f : 1f);
		lightUV.AddRange(extraUV);

		normals.AddRange(cacheCubeNormal);

		CalculateTangent(cacheCubeTangent, dir, turned, naturalTurn);
		tangents.AddRange(cacheCubeTangent);

		switch(renderThread){
			case ShaderIndex.OPAQUE:
				AddTriangles(normalTris, vCount);
				break;
			case ShaderIndex.WATER:
				AddTriangles(liquidTris, vCount);
				break;
			case ShaderIndex.LEAVES:
				AddTriangles(leavesTris, vCount);
				break;
			case ShaderIndex.ICE:
				AddTriangles(iceTris, vCount);
				break;
			default:
				AddTriangles(lavaTris, vCount);
				break;
		}
	}

	private void AddTriangles(NativeList<int> tris, int vCount){
    	tris.Add(vCount -4);
    	tris.Add(vCount -4 +1);
    	tris.Add(vCount -4 +2);
    	tris.Add(vCount -4);
    	tris.Add(vCount -4 +2);
    	tris.Add(vCount -4 +3);
	}

	private Vector3 GetDecalPosition(float x, float y, float z, int dir){
		Vector3 normal;

		if(dir == 0)
			normal = new Vector3(0, 0, Constants.DECAL_OFFSET);
		else if(dir == 1)
			normal = new Vector3(Constants.DECAL_OFFSET, 0, 0);
		else if(dir == 2)
			normal = new Vector3(0, 0, -Constants.DECAL_OFFSET);
		else if(dir == 3)
			normal = new Vector3(-Constants.DECAL_OFFSET, 0, 0);
		else if(dir == 4)
			normal = new Vector3(0, Constants.DECAL_OFFSET, 0);
		else
			normal = new Vector3(0, -Constants.DECAL_OFFSET, 0);

		return new Vector3(x + normal.x, y + normal.y, z + normal.z);
	}

	private void BuildDecal(int x, int y, int z, int dir, int decal){
		BuildChunkJob.faceVertices(cacheCubeVert, dir, 0.5f, GetDecalPosition(x, y+(this.pos.y*Chunk.chunkDepth), z, dir));
		decalVerts.AddRange(cacheCubeVert);
		int vCount = decalVerts.Length;

		CalculateNormal(cacheCubeNormal, dir);
		decalNormals.AddRange(cacheCubeNormal);

		FillUV(decal);

		AddTriangles(decalTris, vCount);
	}

	private void FillUV(int decal){
		float xSize = 1 / (float)Constants.DECAL_STAGE_SIZE;
		float xMin = (float)decal * xSize;

		decalUVs.Add(new Vector2(xMin, 0));
		decalUVs.Add(new Vector2(xMin, 1));
		decalUVs.Add(new Vector2(xMin + xSize, 1));
		decalUVs.Add(new Vector2(xMin + xSize, 0));
	}

	// Direction a face of a rotated block would have if the block was pointing up. Only tells top, bottom and sides apart
	private int GetTextureDirection(int dir, int axis){
		if(axis == BlockAxis.Y)
			return dir;
		if(dir == (axis == BlockAxis.X ? 1 : 0))
			return 4;
		if(dir == (axis == BlockAxis.X ? 3 : 2))
			return 5;

		return 0;
	}

	// Side textures go up along V. Faces whose U runs along the axis of the block need their texture turned by 90 degrees
	private bool IsTurned(int dir, int axis){
		if(axis == BlockAxis.X)
			return dir != 1 && dir != 3;
		if(axis == BlockAxis.Z)
			return dir == 1 || dir == 3;

		return false;
	}

	// Sets UV mapping for a direction
	private void AddTexture(NativeArray<Vector3> array, int dir, ushort blockCode, int axis, bool turned){
		int textureDir = GetTextureDirection(dir, axis);
		int textureID;

		if(textureDir == 4)
			textureID = blockTiles[blockCode].x;
		else if(textureDir == 5)
			textureID = blockTiles[blockCode].y;
		else
			textureID = blockTiles[blockCode].z;

		if(turned){
			array[0] = new Vector3(1, 1, textureID);
			array[1] = new Vector3(1, 0, textureID);
			array[2] = new Vector3(0, 0, textureID);
			array[3] = new Vector3(0, 1, textureID);
			return;
		}

		array[0] = new Vector3(0, 1, textureID);
		array[1] = new Vector3(1, 1, textureID);
		array[2] = new Vector3(1, 0, textureID);
		array[3] = new Vector3(0, 0, textureID);
	}

	/*
	Turns the texture of a top face by 90 degrees per step (see NaturalRotation): vertex i takes the UV vertex (i+turns)%4 had.
	Only UVs move, so the light and the triangles of each vertex stay the same. CalculateTangent turns the tangent with them
	*/
	private void RotateTopTexture(NativeArray<Vector3> array, int turns){
		if(turns == 0)
			return;

		Vector3 uv0 = array[0];
		Vector3 uv1 = array[1];
		Vector3 uv2 = array[2];
		Vector3 uv3 = array[3];

		if(turns == 1){
			array[0] = uv1;
			array[1] = uv2;
			array[2] = uv3;
			array[3] = uv0;
		}
		else if(turns == 2){
			array[0] = uv2;
			array[1] = uv3;
			array[2] = uv0;
			array[3] = uv1;
		}
		else{
			array[0] = uv3;
			array[1] = uv0;
			array[2] = uv1;
			array[3] = uv2;
		}
	}

	// Gets UV Map for Liquid blocks
	/*
	Cuts a liquid side face down to the part above the surface of the same liquid next to it (see BuildChunkJob.LiquidFaceFloor).
	Vertices 0 and 1 are the top corners, vertex 3 is below vertex 0 and vertex 2 is below vertex 1. floor has the other surface's height under
	corners 0 and 1, in quarters of a block above bottom.
	When the face is above the other surface at both corners, the bottom vertices move up to that surface.
	When the edges cross (the face is above at one corner only), the visible part is a triangle that ends where both edges meet.
	The other corner's 2 vertices both move to that point, so the face keeps its 4 vertices and its winding
	*/
	private void ClipLiquidFace(NativeArray<Vector3> v, byte floor, float bottom){
		float floor0 = bottom + (floor & 0x0F) * 0.25f;
		float floor1 = bottom + (floor >> 4) * 0.25f;
		float above0 = v[0].y - floor0;
		float above1 = v[1].y - floor1;
		Vector3 cross;

		if(above0 > 0f && above1 > 0f){
			v[3] = new Vector3(v[3].x, floor0, v[3].z);
			v[2] = new Vector3(v[2].x, floor1, v[2].z);
		}
		else if(above0 > 0f){
			cross = Vector3.Lerp(v[0], v[1], above0 / (above0 - above1));
			v[3] = new Vector3(v[3].x, floor0, v[3].z);
			v[1] = cross;
			v[2] = cross;
		}
		else if(above1 > 0f){
			cross = Vector3.Lerp(v[0], v[1], above0 / (above0 - above1));
			v[2] = new Vector3(v[2].x, floor1, v[2].z);
			v[0] = cross;
			v[3] = cross;
		}
	}

	private void LiquidTexture(NativeArray<Vector3> array, int x, int z){
		int size = Chunk.chunkWidth;
		float tileSize = 1f/size;

		array[0] = new Vector3(x*tileSize,z*tileSize, 0);
		array[1] = new Vector3(x*tileSize,(z+1)*tileSize, 0);
		array[2] = new Vector3((x+1)*tileSize,(z+1)*tileSize, 0);
		array[3] = new Vector3((x+1)*tileSize,z*tileSize, 0);
	}

	private void CalculateNormal(NativeArray<Vector3> normals, int dir){
		Vector3 normal;

		if(dir == 0)
			normal = new Vector3(0, 0, 1);
		else if(dir == 1)
			normal = new Vector3(1, 0, 0);
		else if(dir == 2)
			normal = new Vector3(0, 0, -1);
		else if(dir == 3)
			normal = new Vector3(-1, 0, 0);
		else if(dir == 4)
			normal = new Vector3(0, 1, 0);
		else
			normal = new Vector3(0, -1, 0);

		normals[0] = normal;
		normals[1] = normal;
		normals[2] = normal;
		normals[3] = normal;
	}

	/*
	Follows the U direction of the texture. Turned textures have it where V was.
	Top faces turned by natural rotation have it turned around +Y by 90 degrees per step (see RotateTopTexture)
	*/
	private void CalculateTangent(NativeArray<Vector4> tangents, int dir, bool turned, int naturalTurn){
		Vector4 tangent;

		if(naturalTurn == 1)
			tangent = new Vector4(0, 0, -1, -1);
		else if(naturalTurn == 2)
			tangent = new Vector4(1, 0, 0, -1);
		else if(naturalTurn == 3)
			tangent = new Vector4(0, 0, 1, -1);
		else if(turned){
			if(dir == 4)
				tangent = new Vector4(0, 0, -1, -1);
			else if(dir == 5)
				tangent = new Vector4(0, 0, 1, -1);
			else
				tangent = new Vector4(0, 1, 0, -1);
		}
		else if(dir == 0)
			tangent = new Vector4(-1, 0, 0, -1);
		else if(dir == 1)
			tangent = new Vector4(0, 0, 1, -1);
		else if(dir == 2)
			tangent = new Vector4(1, 0, 0, -1);
		else if(dir == 3)
			tangent = new Vector4(0, 0, -1, -1);
		else if(dir == 4)
			tangent = new Vector4(-1, 0, 0, -1);
		else
			tangent = new Vector4(-1, 0, 0, -1);

		tangents[0] = tangent;
		tangents[1] = tangent;
		tangents[2] = tangent;
		tangents[3] = tangent;
	}
}
