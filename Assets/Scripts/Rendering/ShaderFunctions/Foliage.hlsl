#ifndef FOLIAGE_INCLUDED
#define FOLIAGE_INCLUDED

#include "Assets/Scripts/Rendering/ShaderFunctions/LeavesWind.hlsl"
#include "Assets/Scripts/Rendering/ShaderFunctions/FoliageCommon.hlsl"

/*
Foliage (ShaderIndex.FOLIAGE), drawn by the FoliageRenderer through Foliage.shadergraph with no mesh.
FoliageCull.compute writes the visible instances (see FoliageCommon.hlsl), and every instance is drawn as QUADS crossed quads (VERTS_PER_INSTANCE vertices) built here from the Vertex ID.
Every quad is always a full voxel (1x1), so its texels are as big as the texels of the blocks around it. How big the foliage looks only depends on its texture:
its transparent pixels are cut out (alpha clipping), so a blade drawn over the bottom third of the texture is a third of a voxel tall.

Uses these properties of the graph's Blackboard:
	_TextureArray, _PBRArray (FOLIAGE texture arrays, set by the FoliageRenderer)
	_Tint_Jitter, _Gradient_Bias, _Wind_Speed, _Wind_Wavelength, _MaxDisplacement, _Wind_Height, _Rain_Color, _Blend_Opacity
	_Global_Wind_And_Rain, _Total_Rain_Ticks (globals set by GlobalWindHandler)
*/

// Must follow FoliageRenderer.GRASS_VERTICES
#define QUADS 3
#define VERTS_PER_INSTANCE 18

// Wind keeps moving the blades a little when there's no global wind
#define IDLE_SWAY 0.04

// Farthest an instance's root moves from the center of its voxel on each axis. Must follow FoliageRenderer.MAX_OFFSET
#define FOLIAGE_MAX_OFFSET 0.15
// Farthest the top of a quad leans with the wind, in voxels. Must follow FoliageRenderer.MAX_LEAN
#define FOLIAGE_MAX_LEAN 0.9
// Lowest _Wind_Height used, so a 0 doesn't divide by zero. Must follow FoliageRenderer.MIN_WIND_HEIGHT
#define FOLIAGE_MIN_WIND_HEIGHT 0.05

float3 UnpackFoliageColor(uint packed){
	float3 srgb = float3(packed & 0xFF, (packed >> 8) & 0xFF, (packed >> 16) & 0xFF) / 255.0;

	return SRGBToLinear(srgb);
}

/*
Builds a vertex of a Foliage instance. vertexID is the Vertex ID node.
position, normal and tangent are in object space, so they don't depend on the matrix of the procedural draw.
Normals point up, so the blades are shaded like the ground they stand on.
foliageUV = (u, v, texture layer, tint random), foliageLight = (natural level, extra level, dampness, fade). Colors are linear
*/
void FoliageVertex_float(float vertexID, float time,
	out float3 position, out float3 normal, out float3 tangent, out float4 foliageUV, out float4 foliageLight, out float3 baseColor, out float3 tipColor){

	uint id = (uint)(vertexID + 0.5);
	uint quad = (id % VERTS_PER_INSTANCE) / VERTS_PER_QUAD;
	float2 corner = FOLIAGE_QUAD_CORNERS[id % VERTS_PER_QUAD];

#ifdef SHADERGRAPH_PREVIEW
	float previewAngle = quad * (PI / QUADS);
	float2 previewDir = float2(cos(previewAngle), sin(previewAngle));

	position = float3(previewDir.x * (corner.x - 0.5), corner.y - 0.5, previewDir.y * (corner.x - 0.5));
	normal = float3(0, 1, 0);
	tangent = float3(previewDir.x, 0, previewDir.y);
	foliageUV = float4(corner, 0, 0.5);
	foliageLight = float4(15, 0, 0, 1);
	baseColor = float3(0.04, 0.15, 0.02);
	tipColor = float3(0.27, 0.48, 0.1);
#else
	FoliageVisible instance = _VisibleFoliage[id / VERTS_PER_INSTANCE];

	// Shadow views (cascades) that can't see the instance skip it: its vertices collapse on one point, so its triangles have no area
	// and nothing is rasterized. Checking SHADERPASS_SHADOWS is defined keeps this out of passes where both names would be undefined (0 == 0)
#if defined(SHADERPASS) && defined(SHADERPASS_SHADOWS) && (SHADERPASS == SHADERPASS_SHADOWS)
	if(!FoliageInView(instance.position)){
		position = TransformWorldToObject(GetCameraRelativePositionWS(instance.position));
		normal = TransformWorldToObjectNormal(float3(0, 1, 0));
		tangent = TransformWorldToObjectDir(float3(1, 0, 0));
		foliageUV = float4(0, 0, 0, 0);
		foliageLight = float4(0, 0, 0, 0);
		baseColor = float3(0, 0, 0);
		tipColor = float3(0, 0, 0);
		return;
	}
#endif

	uint seed = instance.seed;
	uint mixed = FoliageMix(seed);

	// Every instance gets its own rotation, offset in the voxel, wind phase and tint, but its quads are always a full voxel. The low 16 bits of the seed are the thinning rank (see FoliageCull)
	float angle = FoliageRandom(seed, 16) * (PI / QUADS) + quad * (PI / QUADS);
	float2 direction = float2(cos(angle), sin(angle));
	float2 offset = (float2(FoliageRandom(mixed, 0), FoliageRandom(mixed, 8)) - 0.5) * (2.0 * FOLIAGE_MAX_OFFSET);
	float3 root = instance.position + float3(offset.x, 0, offset.y);
	float3 positionWS = root + float3(direction.x, 0, direction.y) * (corner.x - 0.5) + float3(0, corner.y, 0);

	// Wind: the root stays still and the top leans the most. The phase is the same travelling wave as the leaves (see LeavesWind)
	// The phase wraps (frac) in time and space, so every wave built from it must use a whole multiple of it, or it jumps at each wrap
	float phase;
	float2 wind = _Global_Wind_And_Rain.xy;
	float randomPhase = FoliageRandom(mixed, 16) * 6.28318530718;
	float idleAngle = FoliageRandom(seed, 24) * 6.28318530718;
	float2 idleAxis = float2(cos(idleAngle), sin(idleAngle));

	LeavesWindPhase_float(root, time, _Wind_Speed, _Wind_Wavelength, phase);

	float gust = 0.5 + 0.5 * sin(phase + randomPhase * 0.35);
	float flutter = sin(3.0 * phase + randomPhase);

	// Every term follows the wind vector itself (never its normalized direction, which spins when the wind crosses zero).
	// The idle flutter, which remains with no wind, moves along a fixed axis of its own per instance
	float2 sway = (wind * (0.35 + 0.65 * gust) + float2(-wind.y, wind.x) * (0.15 * flutter) + idleAxis * (IDLE_SWAY * flutter)) * _MaxDisplacement;

	// _Wind_Height is the height, as a share of the voxel, that leans by the whole sway. The quad leans as a straight line over its root,
	// so the lean of its top is sway / _Wind_Height: what's drawn below that height leans less, and the empty texture above it leans more
	float2 lean = sway / max(_Wind_Height, FOLIAGE_MIN_WIND_HEIGHT);
	float leanLength = length(lean);

	// The top of a quad never leans farther than FOLIAGE_MAX_LEAN of the voxel
	if(leanLength > FOLIAGE_MAX_LEAN)
		lean *= FOLIAGE_MAX_LEAN / leanLength;

	// The top also goes down as the quad leans, so every texel keeps its distance from the root and blades keep their length
	positionWS.xz += lean * corner.y;
	positionWS.y -= (1.0 - sqrt(1.0 - dot(lean, lean))) * corner.y;

	position = TransformWorldToObject(GetCameraRelativePositionWS(positionWS));
	normal = TransformWorldToObjectNormal(float3(0, 1, 0));
	tangent = TransformWorldToObjectDir(float3(direction.x, 0, direction.y));

	foliageUV = float4(corner, (float)(instance.light >> 16), FoliageRandom(mixed, 24));
	foliageLight = float4(instance.light & 0x0F, (instance.light >> 4) & 0x0F, (instance.light >> 8) & 0x01, instance.fade);
	baseColor = UnpackFoliageColor(instance.baseColor);
	tipColor = UnpackFoliageColor(instance.tipColor);
#endif
}

/*
Surface of a Foliage fragment. fragPos is the Absolute World position.
The texture is grayscale: its luminance multiplies the grass gradient of the biome, from baseColor at the root (v = 0) to tipColor at the tip (v = 1).
The PBR texture works like the other voxels: R = smoothness, G = color multiplier on rain, B = smoothness added on rain.
Voxel light and rain are the same for everything the FoliageRenderer draws (see FoliageShade)
*/
void FoliageSurface_float(float4 foliageUV, float4 foliageLight, float3 baseColor, float3 tipColor, float3 fragPos,
	out float3 color, out float3 emission, out float occlusion, out float smoothness, out float alpha){

	float2 uv = foliageUV.xy;
	float layer = round(foliageUV.z);
	float mip = FoliageMipLevel(uv);
	float4 albedoSample = SAMPLE_TEXTURE2D_ARRAY_LOD(_TextureArray, sampler_TextureArray, uv, layer, mip);
	float4 pbr = SAMPLE_TEXTURE2D_ARRAY_LOD(_PBRArray, sampler_PBRArray, uv, layer, mip);
	float gradient = pow(saturate(uv.y), max(_Gradient_Bias, 0.001));
	float tint = 1.0 + (foliageUV.w * 2.0 - 1.0) * _Tint_Jitter;
	float3 albedo = Luminance(albedoSample.rgb) * lerp(baseColor, tipColor, gradient) * tint;

	FoliageShade(albedo, pbr, foliageLight, fragPos, color, emission, occlusion, smoothness);
	alpha = albedoSample.a;

	// Distance fade: each texel of the instance disappears at its own random point as the fade drops, so foliage dissolves texel by texel instead of popping
	if(FoliageTexelRandom(uv, foliageUV.w) >= foliageLight.w)
		alpha = 0;
}

#endif
