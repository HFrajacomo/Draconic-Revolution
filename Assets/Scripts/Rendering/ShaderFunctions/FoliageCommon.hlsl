#ifndef FOLIAGE_COMMON_INCLUDED
#define FOLIAGE_COMMON_INCLUDED

#include "Assets/Scripts/Rendering/ShaderFunctions/VoxelLightIntensity.hlsl"

/*
What everything drawn by the FoliageRenderer shares: the visible instances written by FoliageCull.compute, the culling of shadow views,
the choice of the mip, the distance fade and the voxel light and rain. Used by Foliage.hlsl (grass) and GroundCover.hlsl (sticks).

Uses these properties of the Blackboard of both graphs:
	_Rain_Color, _Blend_Opacity
	_Global_Wind_And_Rain, _Total_Rain_Ticks (globals set by GlobalWindHandler)
*/

// Two triangles
#define VERTS_PER_QUAD 6

// Radius of a sphere 0.5 above the bottom center of the voxel that holds every quad of a grass instance, wherever its offset and the wind take them:
// sideways half a quad + FOLIAGE_MAX_OFFSET * sqrt(2) + FOLIAGE_MAX_LEAN (see Foliage.hlsl), up and down half a quad. Ground Cover always fits in it
#define FOLIAGE_BOUNDS_RADIUS 1.7

// Must follow VoxelLoader.TEXTURE_SIZE
#define FOLIAGE_TEXTURE_SIZE 32.0
// Mip selection (see FoliageMipLevel): how stretched a texel can get before a coarser mip is used, and the coarsest mip used (2 = 8x8)
#define FOLIAGE_MAX_ANISOTROPY 8.0
#define FOLIAGE_MAX_MIP 2.0

// Must follow FoliageVisible in FoliageCull.compute
struct FoliageVisible{
	float3 position; // Unity position of the bottom center of the voxel
	uint light; // bits 0-3 = natural light, bits 4-7 = extra light, bit 8 = dampness, bit 9 = Ground Cover, bits 10-11 = its quarter turns, bits 16-31 = texture layer
	uint baseColor; // packed sRGB. In Ground Cover, the bits of a float with its thickness
	uint tipColor; // packed sRGB. Not used by Ground Cover
	float fade; // 1 near the camera, going to 0 at the Foliage distance. Texels dissolve as it drops (see FoliageTexelRandom)
	uint seed; // Hash of the absolute block position
};

// Set by the FoliageRenderer
StructuredBuffer<FoliageVisible> _VisibleFoliage;

// Corner (u, v) of each vertex of a quad: two triangles
static const float2 FOLIAGE_QUAD_CORNERS[VERTS_PER_QUAD] = {
	float2(0, 0), float2(0, 1), float2(1, 1),
	float2(0, 0), float2(1, 1), float2(1, 0)
};

// [0, 1) from 8 bits of a hash
float FoliageRandom(uint hash, uint shift){
	return (float)((hash >> shift) & 0xFF) / 256.0;
}

// Second hash of the seed, so the random values of an instance don't follow each other
uint FoliageMix(uint seed){
	seed ^= seed >> 16;
	seed *= 0x7feb352du;
	seed ^= seed >> 15;
	seed *= 0x846ca68bu;
	seed ^= seed >> 16;
	return seed;
}

/*
Whether an instance can be seen by the view being drawn, tested against the side planes of its view-projection matrix.
Only used by the shadow pass ("Grass Shadows", see FoliageRenderer): the shadow-only draw goes into every cascade of the light,
and most cascades see none of its instances. Near and far planes aren't tested, since directional shadows clamp the casters in front of the near plane
*/
#ifndef SHADERGRAPH_PREVIEW
bool FoliageInView(float3 bottomCenter){
	float4 center = float4(GetCameraRelativePositionWS(bottomCenter + float3(0, 0.5, 0)), 1.0);
	float4x4 viewProjection = UNITY_MATRIX_VP;
	float4 planes[4] = {
		viewProjection[3] + viewProjection[0],
		viewProjection[3] - viewProjection[0],
		viewProjection[3] + viewProjection[1],
		viewProjection[3] - viewProjection[1]
	};

	[unroll]
	for(int i=0; i < 4; i++){
		if(dot(planes[i], center) < -FOLIAGE_BOUNDS_RADIUS * length(planes[i].xyz))
			return false;
	}

	return true;
}
#endif

// Overlay blend, like the Blend node used by the rain of the other voxel graphs
float3 FoliageOverlay(float3 base, float3 blend, float opacity){
	float3 result1 = 1.0 - 2.0 * (1.0 - base) * (1.0 - blend);
	float3 result2 = 2.0 * base * blend;
	float3 zeroOrOne = step(base, 0.5);
	float3 result = result2 * zeroOrOne + (1.0 - zeroOrOne) * result1;

	return lerp(base, result, opacity);
}

// [0, 1) random of a texel of an instance, from its texel coordinates and the instance's tint random
float FoliageTexelRandom(float2 uv, float instanceRandom){
	uint2 texel = (uint2)floor(saturate(uv) * (FOLIAGE_TEXTURE_SIZE - 0.001));
	uint hash = FoliageMix(texel.x | (texel.y << 8) | ((uint)(instanceRandom * 256.0) << 16));

	return FoliageRandom(hash, 0);
}

/*
Mip level of a Foliage fragment. The hardware picks the mip of the most compressed direction of the texel footprint, so blades seen edge-on
fall to tiny mips: flat blocks of averaged color whose alpha merges the blades into one shape.
Anisotropic filtering would fix that, but Unity ignores it with Point filtering. This picks the mip of the least compressed direction instead,
unless it's stretched more than FOLIAGE_MAX_ANISOTROPY times, and never goes past FOLIAGE_MAX_MIP, so blade shapes survive the alpha clip
*/
float FoliageMipLevel(float2 uv){
	float2 texel = uv * FOLIAGE_TEXTURE_SIZE;
	float2 dx = ddx(texel);
	float2 dy = ddy(texel);
	float lengthX = dot(dx, dx);
	float lengthY = dot(dy, dy);
	float major = max(lengthX, lengthY);
	float minor = max(min(lengthX, lengthY), major / (FOLIAGE_MAX_ANISOTROPY * FOLIAGE_MAX_ANISOTROPY));

	// Squared lengths, so half of their log2
	return clamp(0.5 * log2(max(minor, 1e-8)), 0.0, FOLIAGE_MAX_MIP);
}

/*
Voxel light (Fullbright included, see VoxelLightShade) and rain of a fragment, which work like in the Leaves graph. fragPos is the Absolute World position.
pbr works like the other voxels: R = smoothness, G = color multiplier on rain, B = smoothness added on rain.
foliageLight = (natural level, extra level, dampness, fade)
*/
void FoliageShade(float3 albedo, float4 pbr, float4 foliageLight, float3 fragPos, out float3 color, out float3 emission, out float occlusion, out float smoothness){
	float albedoMask;
	float3 extraEmission;
	float skyOcclusion;

	VoxelLightShade_float(foliageLight.x / 15.0, foliageLight.y / 15.0, fragPos, albedo, albedoMask, extraEmission, skyOcclusion);

	float3 shaded = albedo * albedoMask;
	float rainProgress = saturate(_Global_Wind_And_Rain.z / max(_Total_Rain_Ticks, 1.0));
	bool wet = foliageLight.z > 0.5 && (_Global_Wind_And_Rain.w == 1 || _Global_Wind_And_Rain.z != 0);

	color = shaded;
	smoothness = pbr.r;

	if(wet){
		color = lerp(shaded, FoliageOverlay(shaded, _Rain_Color.rgb, _Blend_Opacity), pbr.g * rainProgress);
		smoothness = saturate(pbr.r + pbr.b * rainProgress);
	}

	emission = extraEmission;
	occlusion = skyOcclusion;
}

#endif
