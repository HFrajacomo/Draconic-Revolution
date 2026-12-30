using System.Collections;
using System.Collections.Generic;
using UnityEngine;

[RequireComponent (typeof(MeshRenderer), typeof(MeshFilter))]
public class ChunkRenderer : MonoBehaviour
{
	public MeshRenderer rend;
	public MeshFilter filter;

	public Material decalMaterial;

	// Materials of the chunk mesh, one array per combination of ShaderIndexes, made once
	private Material[][] chunkMaterials = new Material[1 << WriteChunkMeshJob.SHADER_COUNT][];

	void Start(){
		VoxelLoader.SetAtlasTextures(this);
	}

	// Materials are indexed by ShaderIndex. The ones after the chunk mesh's submeshes (like Animated Objects) are drawn by other meshes
	public Material GetAnimatedObjectsMaterial(){
		Material[] materials = this.rend.sharedMaterials;

		if(materials.Length <= (int)ShaderIndex.ANIMATED_OBJECTS)
			return null;

		return materials[(int)ShaderIndex.ANIMATED_OBJECTS];
	}

	public Material GetWaterMaterial(){
		Material[] materials = this.rend.sharedMaterials;

		if(materials.Length <= (int)ShaderIndex.WATER)
			return null;

		return materials[(int)ShaderIndex.WATER];
	}

	/*
	Materials of a chunk mesh, one per submesh. The mask has one bit per ShaderIndex in the mesh (see WriteChunkMeshJob).
	The array is shared by every chunk with the same mask, so it must not be changed
	*/
	public Material[] GetChunkMaterials(int shaderMask){
		if(this.chunkMaterials[shaderMask] == null)
			this.chunkMaterials[shaderMask] = PickMaterials(shaderMask);

		return this.chunkMaterials[shaderMask];
	}

	private Material[] PickMaterials(int shaderMask){
		Material[] materials = this.rend.sharedMaterials;
		List<Material> picked = new List<Material>();

		for(int i=0; i < WriteChunkMeshJob.SHADER_COUNT; i++){
			if((shaderMask & (1 << i)) != 0)
				picked.Add(materials[i]);
		}

		return picked.ToArray();
	}

	void OnDestroy(){
		this.rend = null;
		this.filter = null;
	}
}
