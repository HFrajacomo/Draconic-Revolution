using System.Collections.Generic;
using UnityEngine;

/*
Client only. The side walls of Ground Cover (ShaderIndex.GROUND_COVER, like sticks lying on the ground), read by GroundCover.hlsl.

Ground Cover is a texture lying flat THICKNESS above the ground. Its walls stand between every opaque texel and the transparent ones next to it, so the texture
looks solid from the side. Walls in a row become a single one, as long as all of them.
They only depend on the texture, so they're built once, from the GROUND_COVER texture array, and shared by every FoliageRenderer.

The buffer holds GetWallCount walls for each texture, in the order of the array. Textures with fewer walls leave the rest at 0, and the shader draws nothing for those
*/
public static class GroundCoverMesh{
	// Texels at least this opaque are part of the shape. Must follow the _AlphaClippingThreshold of GroundCover.mat
	public const float ALPHA_CUTOFF = 0.5f;

	// Height of the shape in voxels: a texel and a half. Must stay above FoliageRenderer.GROUND_FLAT_THICKNESS
	public static readonly float THICKNESS = 1.5f / 32f;

	// Must follow GroundCover.hlsl
	private static readonly int VERTS_PER_QUAD = 6;
	public static readonly int WALL_STRIDE = sizeof(uint);
	private static readonly uint POSITIVE_X = 0;
	private static readonly uint NEGATIVE_X = 1;
	private static readonly uint POSITIVE_Z = 2;
	private static readonly uint NEGATIVE_Z = 3;

	private static GraphicsBuffer buffer;
	private static int wallCount = 0;
	private static bool isCreated = false;


	// Must run after the VoxelLoader built its texture arrays
	public static void Build(){
		if(isCreated)
			return;

		Texture2DArray textures = VoxelLoader.GetTextureArray(ShaderIndex.GROUND_COVER);
		List<uint>[] walls = new List<uint>[textures.depth];
		uint[] data;

		wallCount = 1;

		for(int i=0; i < walls.Length; i++){
			walls[i] = FindWalls(textures.GetPixels32(i), textures.width);
			wallCount = Mathf.Max(wallCount, walls[i].Count);
		}

		data = new uint[walls.Length * wallCount];

		for(int i=0; i < walls.Length; i++)
			walls[i].CopyTo(data, i * wallCount);

		buffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, data.Length, WALL_STRIDE);
		buffer.SetData(data);
		isCreated = true;
	}

	public static void Destroy(){
		if(!isCreated)
			return;

		buffer.Release();
		buffer = null;
		isCreated = false;
	}

	public static GraphicsBuffer GetBuffer(){return buffer;}

	// Vertices of an instance drawn with its walls, and of one that only draws its top
	public static int GetFullVertices(){return (1 + wallCount) * VERTS_PER_QUAD;}
	public static int GetTopVertices(){return VERTS_PER_QUAD;}

	// Every wall of a texture. Its x goes along the x of the voxel, and its y (from the bottom row up) along the z
	private static List<uint> FindWalls(Color32[] pixels, int size){
		List<uint> walls = new List<uint>();

		for(int line=0; line < size; line++){
			AddWalls(walls, pixels, size, line, 1, 0, line + 1, POSITIVE_X);
			AddWalls(walls, pixels, size, line, -1, 0, line, NEGATIVE_X);
			AddWalls(walls, pixels, size, line, 0, 1, line + 1, POSITIVE_Z);
			AddWalls(walls, pixels, size, line, 0, -1, line, NEGATIVE_Z);
		}

		return walls;
	}

	/*
	Walls of one column (walls facing x) or row (walls facing z) of texels, on the side given by (stepX, stepY).
	border is the texel border they stand on
	*/
	private static void AddWalls(List<uint> walls, Color32[] pixels, int size, int line, int stepX, int stepY, int border, uint direction){
		int start = -1;
		int x, y;
		bool hasWall;

		for(int i=0; i <= size; i++){
			x = stepX != 0 ? line : i;
			y = stepX != 0 ? i : line;
			hasWall = i < size && IsOpaque(pixels, size, x, y) && !IsOpaque(pixels, size, x + stepX, y + stepY);

			if(hasWall && start < 0)
				start = i;
			else if(!hasWall && start >= 0){
				walls.Add(PackWall(start, i, border, direction));
				start = -1;
			}
		}
	}

	private static bool IsOpaque(Color32[] pixels, int size, int x, int y){
		if(x < 0 || y < 0 || x >= size || y >= size)
			return false;

		return pixels[y * size + x].a >= ALPHA_CUTOFF * 255f;
	}

	// bits 0-5 = start and bits 6-11 = end along the wall, bits 12-17 = border it stands on (all in texels), bits 18-19 = direction it faces, bit 20 = always 1
	private static uint PackWall(int start, int end, int border, uint direction){
		return (uint)start | ((uint)end << 6) | ((uint)border << 12) | (direction << 18) | (1u << 20);
	}
}
