using UnityEngine;
using UnityEngine.Rendering;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

/*
Writes the geometry built by BuildChunkJob and PrepareAssetsJob directly into writable Mesh data, avoiding managed copies.
Mesh 0: Render | Mesh 1: Collider | Mesh 2: Decals | Mesh 3: Raycast hitboxes | Mesh 4: Rain collider (leaves and water surfaces)
*/
[BurstCompile]
public struct WriteChunkMeshJob : IJob{
	public const int RENDER_MESH = 0;
	public const int COLLIDER_MESH = 1;
	public const int DECAL_MESH = 2;
	public const int RAYCAST_MESH = 3;
	public const int RAIN_MESH = 4;
	public const int MESH_COUNT = 5;
	// How many ShaderIndexes the render mesh can have (OPAQUE to LAVA). Only the ones with triangles get a submesh
	public const int SHADER_COUNT = 7;

	public Mesh.MeshDataArray meshes;
	[ReadOnly]
	public MeshUpdateFlags flags;

	// Layouts
	[ReadOnly]
	public NativeArray<VertexAttributeDescriptor> renderLayout;
	[ReadOnly]
	public NativeArray<VertexAttributeDescriptor> colliderLayout;
	[ReadOnly]
	public NativeArray<VertexAttributeDescriptor> decalLayout;
	[ReadOnly]
	public NativeArray<VertexAttributeDescriptor> raycastLayout;
	[ReadOnly]
	public NativeArray<VertexAttributeDescriptor> rainLayout;

	// Render Mesh
	[ReadOnly]
	public NativeList<Vector3> verts;
	[ReadOnly]
	public NativeList<Vector3> UVs;
	[ReadOnly]
	public NativeList<Vector4> lightUV;
	[ReadOnly]
	public NativeList<Vector3> normals;
	[ReadOnly]
	public NativeList<Vector4> tangents;
	[ReadOnly]
	public NativeList<int> normalTris;
	[ReadOnly]
	public NativeList<int> liquidTris;
	[ReadOnly]
	public NativeList<int> assetTris;
	[ReadOnly]
	public NativeList<int> assetSolidTris;
	[ReadOnly]
	public NativeList<int> leavesTris;
	[ReadOnly]
	public NativeList<int> iceTris;
	[ReadOnly]
	public NativeList<int> lavaTris;

	// Collider Mesh (built by GreedyColliderJob)
	[ReadOnly]
	public NativeList<Vector3> colliderVerts;
	[ReadOnly]
	public NativeList<int> colliderTris;

	// Decal Mesh
	[ReadOnly]
	public NativeList<Vector3> decalVerts;
	[ReadOnly]
	public NativeList<Vector3> decalNormals;
	[ReadOnly]
	public NativeList<Vector2> decalUVs;
	[ReadOnly]
	public NativeList<int> decalTris;

	// Raycast Mesh
	[ReadOnly]
	public NativeList<Vector3> hitboxVerts;
	[ReadOnly]
	public NativeList<Vector3> hitboxNormals;
	[ReadOnly]
	public NativeList<int> hitboxTris;

	// Output
	public NativeArray<Bounds> bounds;
	public NativeArray<int> indexCounts;
	public NativeArray<int> shaderMask; // One bit per ShaderIndex with a submesh in the render mesh

	public void Execute(){
		WriteRenderMesh(meshes[RENDER_MESH], CalculateBounds(verts));
		WriteColliderMesh(meshes[COLLIDER_MESH]);
		WriteDecalMesh(meshes[DECAL_MESH]);
		WriteRaycastMesh(meshes[RAYCAST_MESH]);
		WriteRainMesh(meshes[RAIN_MESH]);
	}

	/*
	Only writes the submeshes that have triangles, in the order of ShaderIndex. Empty ones would still be handed to the renderer, in every pass
	and shadow map of every chunk. ChunkRenderer.GetChunkMaterials gives the materials that match them
	*/
	private void WriteRenderMesh(Mesh.MeshData mesh, Bounds meshBounds){
		int vertexCount = verts.Length;
		int indexCount = normalTris.Length + liquidTris.Length + assetTris.Length + assetSolidTris.Length + leavesTris.Length + iceTris.Length + lavaTris.Length;
		IndexFormat format = GetIndexFormat(vertexCount);
		int start = 0;

		mesh.SetVertexBufferParams(vertexCount, renderLayout);
		mesh.GetVertexData<Vector3>(0).CopyFrom(verts.AsArray());

		NativeArray<ChunkRenderVertex> attributes = mesh.GetVertexData<ChunkRenderVertex>(1);

		for(int i=0; i < vertexCount; i++){
			attributes[i] = new ChunkRenderVertex(normals[i], tangents[i], UVs[i], lightUV[i]);
		}

		mesh.SetIndexBufferParams(indexCount, format);
		int mask = GetShaderBit(ShaderIndex.OPAQUE, normalTris) | GetShaderBit(ShaderIndex.WATER, liquidTris) | GetShaderBit(ShaderIndex.ASSETS, assetTris)
			| GetShaderBit(ShaderIndex.ASSETS_SOLID, assetSolidTris) | GetShaderBit(ShaderIndex.LEAVES, leavesTris) | GetShaderBit(ShaderIndex.ICE, iceTris)
			| GetShaderBit(ShaderIndex.LAVA, lavaTris);

		// A mesh with nothing to draw keeps one empty submesh. Its renderer is off
		mesh.subMeshCount = math.max(1, math.countbits(mask));

		if(mask == 0)
			WriteSubMesh(mesh, 0, normalTris, 0, format, vertexCount, meshBounds);

		int subMesh = 0;

		WriteShader(mesh, normalTris, ref subMesh, ref start, format, vertexCount, meshBounds);
		WriteShader(mesh, liquidTris, ref subMesh, ref start, format, vertexCount, meshBounds);
		WriteShader(mesh, assetTris, ref subMesh, ref start, format, vertexCount, meshBounds);
		WriteShader(mesh, assetSolidTris, ref subMesh, ref start, format, vertexCount, meshBounds);
		WriteShader(mesh, leavesTris, ref subMesh, ref start, format, vertexCount, meshBounds);
		WriteShader(mesh, iceTris, ref subMesh, ref start, format, vertexCount, meshBounds);
		WriteShader(mesh, lavaTris, ref subMesh, ref start, format, vertexCount, meshBounds);

		shaderMask[0] = mask;
		bounds[RENDER_MESH] = meshBounds;
		indexCounts[RENDER_MESH] = indexCount;
	}

	// Merged faces of solid blocks and ice, plus solid objects
	private void WriteColliderMesh(Mesh.MeshData mesh){
		int vertexCount = colliderVerts.Length;
		IndexFormat format = GetIndexFormat(vertexCount);
		Bounds meshBounds = CalculateBounds(colliderVerts);

		mesh.SetVertexBufferParams(vertexCount, colliderLayout);
		mesh.GetVertexData<Vector3>(0).CopyFrom(colliderVerts.AsArray());

		mesh.SetIndexBufferParams(colliderTris.Length, format);
		mesh.subMeshCount = 1;
		WriteSubMesh(mesh, 0, colliderTris, 0, format, vertexCount, meshBounds);

		bounds[COLLIDER_MESH] = meshBounds;
		indexCounts[COLLIDER_MESH] = colliderTris.Length;
	}

	private void WriteDecalMesh(Mesh.MeshData mesh){
		int vertexCount = decalVerts.Length;
		IndexFormat format = GetIndexFormat(vertexCount);
		Bounds meshBounds = CalculateBounds(decalVerts);

		mesh.SetVertexBufferParams(vertexCount, decalLayout);

		NativeArray<ChunkDecalVertex> vertices = mesh.GetVertexData<ChunkDecalVertex>(0);

		for(int i=0; i < vertexCount; i++){
			vertices[i] = new ChunkDecalVertex(decalVerts[i], decalNormals[i], decalUVs[i]);
		}

		mesh.SetIndexBufferParams(decalTris.Length, format);
		mesh.subMeshCount = 1;
		WriteSubMesh(mesh, 0, decalTris, 0, format, vertexCount, meshBounds);

		bounds[DECAL_MESH] = meshBounds;
		indexCounts[DECAL_MESH] = decalTris.Length;
	}

	private void WriteRaycastMesh(Mesh.MeshData mesh){
		int vertexCount = hitboxVerts.Length;
		IndexFormat format = GetIndexFormat(vertexCount);
		Bounds meshBounds = CalculateBounds(hitboxVerts);

		mesh.SetVertexBufferParams(vertexCount, raycastLayout);

		NativeArray<ChunkRaycastVertex> vertices = mesh.GetVertexData<ChunkRaycastVertex>(0);

		for(int i=0; i < vertexCount; i++){
			vertices[i] = new ChunkRaycastVertex(hitboxVerts[i], hitboxNormals[i]);
		}

		mesh.SetIndexBufferParams(hitboxTris.Length, format);
		mesh.subMeshCount = 1;
		WriteSubMesh(mesh, 0, hitboxTris, 0, format, vertexCount, meshBounds);

		bounds[RAYCAST_MESH] = meshBounds;
		indexCounts[RAYCAST_MESH] = hitboxTris.Length;
	}

	// Leaves and water faces, only collided by rain particles. Every face is a quad of 4 consecutive render vertices
	private void WriteRainMesh(Mesh.MeshData mesh){
		int vertexCount = (leavesTris.Length + liquidTris.Length) / 6 * 4;
		int indexCount = leavesTris.Length + liquidTris.Length;
		IndexFormat format = GetIndexFormat(vertexCount);
		Vector3 min = Vector3.zero;
		Vector3 max = Vector3.zero;
		int v = 0;

		mesh.SetVertexBufferParams(vertexCount, rainLayout);
		mesh.SetIndexBufferParams(indexCount, format);

		NativeArray<Vector3> vertices = mesh.GetVertexData<Vector3>(0);

		v = CopyQuads(vertices, leavesTris, v, ref min, ref max);
		CopyQuads(vertices, liquidTris, v, ref min, ref max);

		if(format == IndexFormat.UInt32){
			NativeArray<int> indices = mesh.GetIndexData<int>();

			for(int i=0; i < indexCount; i++)
				indices[i] = QuadIndex(i);
		}
		else{
			NativeArray<ushort> indices = mesh.GetIndexData<ushort>();

			for(int i=0; i < indexCount; i++)
				indices[i] = (ushort)QuadIndex(i);
		}

		Bounds meshBounds = (vertexCount == 0) ? new Bounds(Vector3.zero, Vector3.zero) : new Bounds((min + max) * 0.5f, max - min);

		SubMeshDescriptor descriptor = new SubMeshDescriptor(0, indexCount, MeshTopology.Triangles);
		descriptor.firstVertex = 0;
		descriptor.vertexCount = vertexCount;
		descriptor.bounds = meshBounds;

		mesh.subMeshCount = 1;
		mesh.SetSubMesh(0, descriptor, flags);

		bounds[RAIN_MESH] = meshBounds;
		indexCounts[RAIN_MESH] = indexCount;
	}

	// Copies the 4 vertices of every quad in a triangle list. Returns the next vertex position
	private int CopyQuads(NativeArray<Vector3> vertices, NativeList<int> triangles, int v, ref Vector3 min, ref Vector3 max){
		for(int i=0; i < triangles.Length; i+=6){
			int first = triangles[i];

			for(int j=0; j < 4; j++){
				Vector3 vert = verts[first+j];

				if(v == 0){
					min = vert;
					max = vert;
				}
				else{
					min = Vector3.Min(min, vert);
					max = Vector3.Max(max, vert);
				}

				vertices[v] = vert;
				v++;
			}
		}

		return v;
	}

	// Triangle index i of compacted quads, following the order of MergeChunkMeshJob.AddTriangles
	private int QuadIndex(int i){
		int quad = (i / 6) * 4;

		switch(i % 6){
			case 0:
			case 3:
				return quad;
			case 1:
				return quad + 1;
			case 2:
			case 4:
				return quad + 2;
			default:
				return quad + 3;
		}
	}

	private int GetShaderBit(ShaderIndex shader, NativeList<int> triangles){
		return triangles.Length > 0 ? 1 << (int)shader : 0;
	}

	// Writes the next submesh of the render mesh, if there is anything in it
	private void WriteShader(Mesh.MeshData mesh, NativeList<int> triangles, ref int subMesh, ref int start, IndexFormat format, int vertexCount, Bounds meshBounds){
		if(triangles.Length == 0)
			return;

		start = WriteSubMesh(mesh, subMesh, triangles, start, format, vertexCount, meshBounds);
		subMesh++;
	}

	// Writes the indices of a submesh starting at a given position of the index buffer. Returns the position after it
	private int WriteSubMesh(Mesh.MeshData mesh, int subMesh, NativeList<int> triangles, int start, IndexFormat format, int vertexCount, Bounds meshBounds){
		if(format == IndexFormat.UInt32){
			NativeArray<int> indices = mesh.GetIndexData<int>();

			for(int i=0; i < triangles.Length; i++)
				indices[start+i] = triangles[i];
		}
		else{
			NativeArray<ushort> indices = mesh.GetIndexData<ushort>();

			for(int i=0; i < triangles.Length; i++)
				indices[start+i] = (ushort)triangles[i];
		}

		SubMeshDescriptor descriptor = new SubMeshDescriptor(start, triangles.Length, MeshTopology.Triangles);
		descriptor.firstVertex = 0;
		descriptor.vertexCount = vertexCount;
		descriptor.bounds = meshBounds;

		mesh.SetSubMesh(subMesh, descriptor, flags);

		return start + triangles.Length;
	}

	private IndexFormat GetIndexFormat(int vertexCount){
		if(vertexCount >= ushort.MaxValue)
			return IndexFormat.UInt32;
		return IndexFormat.UInt16;
	}

	private Bounds CalculateBounds(NativeList<Vector3> vertices){
		if(vertices.Length == 0)
			return new Bounds(Vector3.zero, Vector3.zero);

		Vector3 min = vertices[0];
		Vector3 max = vertices[0];

		for(int i=1; i < vertices.Length; i++){
			min = Vector3.Min(min, vertices[i]);
			max = Vector3.Max(max, vertices[i]);
		}

		return new Bounds((min + max) * 0.5f, max - min);
	}
}
