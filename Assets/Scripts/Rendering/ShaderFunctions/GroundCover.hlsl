#ifndef GROUND_COVER_INCLUDED
#define GROUND_COVER_INCLUDED

#include "Assets/Scripts/Rendering/ShaderFunctions/FoliageCommon.hlsl"

/*
Ground Cover (ShaderIndex.GROUND_COVER, like sticks), drawn by the FoliageRenderer through GroundCover.shadergraph with no mesh.
It's a texture lying on the ground, one voxel wide, with some thickness: its first quad is the top, and the others are the walls around
its opaque texels, read from _GroundCoverMesh. Both are built here from the Vertex ID.
Far instances are drawn by a second draw, whose _Vertices_Per_Instance only has the top.

Uses these properties of the graph's Blackboard, besides the ones of FoliageCommon.hlsl:
	_TextureArray, _PBRArray (GROUND_COVER texture arrays), _Vertices_Per_Instance. All set by the FoliageRenderer
*/

// Walls end this much (in texels) inside their texels, so the point sampling never reads the next one
#define GROUND_COVER_UV_MARGIN 0.02

// The walls of every texture (see GroundCoverMesh, which packs them)
StructuredBuffer<uint> _GroundCoverMesh;

// Turns a vector of the texture by quarter turns around the center of the voxel
float2 GroundCoverTurn(float2 value, uint turn){
	if(turn == 1)
		return float2(value.y, -value.x);
	if(turn == 2)
		return -value;
	if(turn == 3)
		return float2(-value.y, value.x);

	return value;
}

/*
Builds a vertex of a Ground Cover instance. vertexID is the Vertex ID node.
position, normal and tangent are in object space, so they don't depend on the matrix of the procedural draw.
foliageUV = (u, v, texture layer, random of the instance), foliageLight = (natural level, extra level, dampness, fade).
baseColor.x is 1 in walls and 0 in the top. tipColor isn't used, and neither is time: they keep the graph the same as Foliage.shadergraph
*/
void GroundCoverVertex_float(float vertexID, float time,
	out float3 position, out float3 normal, out float3 tangent, out float4 foliageUV, out float4 foliageLight, out float3 baseColor, out float3 tipColor){

	uint id = (uint)(vertexID + 0.5);
	float2 corner = FOLIAGE_QUAD_CORNERS[id % VERTS_PER_QUAD];

	tipColor = float3(0, 0, 0);

#ifdef SHADERGRAPH_PREVIEW
	position = float3(corner.x - 0.5, 0, corner.y - 0.5);
	normal = float3(0, 1, 0);
	tangent = float3(1, 0, 0);
	foliageUV = float4(corner, 0, 0.5);
	foliageLight = float4(15, 0, 0, 1);
	baseColor = float3(0, 0, 0);
#else
	uint verticesPerInstance = max((uint)(_Vertices_Per_Instance + 0.5), (uint)VERTS_PER_QUAD);
	uint quad = (id % verticesPerInstance) / VERTS_PER_QUAD;
	FoliageVisible instance = _VisibleFoliage[id / verticesPerInstance];
	uint layer = instance.light >> 16;
	uint turn = (instance.light >> 10) & 0x03;
	float thickness = asfloat(instance.baseColor);
	bool isDrawn = true;

	// The top: the whole texture, with u along x and v along z
	float2 uv = corner;
	float2 flatPosition = corner - 0.5;
	float2 flatNormal = float2(0, 0);
	float2 flatTangent = float2(1, 0);
	float height = thickness;
	bool isWall = quad > 0;

	if(isWall){
		uint wallCount = verticesPerInstance / VERTS_PER_QUAD - 1;
		uint wall = _GroundCoverMesh[layer * wallCount + quad - 1];
		float start = (float)(wall & 0x3F);
		float end = (float)((wall >> 6) & 0x3F);
		float border = (float)((wall >> 12) & 0x3F);
		uint direction = (wall >> 18) & 0x03;
		float side = (direction & 0x01) == 0 ? 1.0 : -1.0;
		// The texels the wall belongs to are behind it
		float along = lerp(start + GROUND_COVER_UV_MARGIN, end - GROUND_COVER_UV_MARGIN, corner.x);
		float across = border - side * 0.5;
		float edge = lerp(start, end, corner.x);

		// Textures with fewer walls than the others have empty ones
		isDrawn = ((wall >> 20) & 0x01) != 0;
		height = corner.y * thickness;

		if(direction < 2){
			uv = float2(across, along);
			flatPosition = float2(border, edge);
			flatNormal = float2(side, 0);
			flatTangent = float2(0, 1);
		}
		else{
			uv = float2(along, across);
			flatPosition = float2(edge, border);
			flatNormal = float2(0, side);
			flatTangent = float2(1, 0);
		}

		uv /= FOLIAGE_TEXTURE_SIZE;
		flatPosition = flatPosition / FOLIAGE_TEXTURE_SIZE - 0.5;
	}

	// Shadow views (cascades) that can't see the instance skip it (see FoliageVertex in Foliage.hlsl)
#if defined(SHADERPASS) && defined(SHADERPASS_SHADOWS) && (SHADERPASS == SHADERPASS_SHADOWS)
	if(!FoliageInView(instance.position))
		isDrawn = false;
#endif

	// Vertices collapsed on one point have no area, so nothing is rasterized
	if(!isDrawn){
		flatPosition = float2(0, 0);
		height = 0;
	}

	flatPosition = GroundCoverTurn(flatPosition, turn);
	flatNormal = GroundCoverTurn(flatNormal, turn);
	flatTangent = GroundCoverTurn(flatTangent, turn);

	float3 positionWS = instance.position + float3(flatPosition.x, height, flatPosition.y);

	position = TransformWorldToObject(GetCameraRelativePositionWS(positionWS));
	normal = TransformWorldToObjectNormal(isWall ? float3(flatNormal.x, 0, flatNormal.y) : float3(0, 1, 0));
	tangent = TransformWorldToObjectDir(float3(flatTangent.x, 0, flatTangent.y));

	foliageUV = float4(uv, (float)layer, FoliageRandom(FoliageMix(instance.seed), 24));
	foliageLight = float4(instance.light & 0x0F, (instance.light >> 4) & 0x0F, (instance.light >> 8) & 0x01, instance.fade);
	baseColor = float3(isWall ? 1 : 0, 0, 0);
#endif
}

/*
Surface of a Ground Cover fragment. fragPos is the Absolute World position.
The texture is drawn with its own colors. Walls show the texel they stand on, always from the sharpest mip and opaque, since they only exist around opaque texels
*/
void GroundCoverSurface_float(float4 foliageUV, float4 foliageLight, float3 baseColor, float3 tipColor, float3 fragPos,
	out float3 color, out float3 emission, out float occlusion, out float smoothness, out float alpha){

	float2 uv = foliageUV.xy;
	float layer = round(foliageUV.z);
	bool isWall = baseColor.x > 0.5;
	// Must be called outside of a branch, since it uses screen derivatives
	float mip = FoliageMipLevel(uv);

	if(isWall)
		mip = 0;

	float4 albedoSample = SAMPLE_TEXTURE2D_ARRAY_LOD(_TextureArray, sampler_TextureArray, uv, layer, mip);
	float4 pbr = SAMPLE_TEXTURE2D_ARRAY_LOD(_PBRArray, sampler_PBRArray, uv, layer, mip);

	FoliageShade(albedoSample.rgb, pbr, foliageLight, fragPos, color, emission, occlusion, smoothness);
	alpha = isWall ? 1.0 : albedoSample.a;

	// Distance fade: the same texels as the grass around it (see FoliageSurface in Foliage.hlsl)
	if(FoliageTexelRandom(uv, foliageUV.w) >= foliageLight.w)
		alpha = 0;
}

#endif
