#ifndef WATER_WIND_INCLUDED
#define WATER_WIND_INCLUDED

#include "Assets/Scripts/Rendering/ShaderFunctions/WorldOrigin.hlsl"

/*
Wind of the Water shader (Water.shadergraph). Every movement along the wind is integrated by WaterWind.cs, frame by frame,
and arrives here as offsets: a shader computing time * windDirection would jump whenever the wind turns, by as much as the time that has passed.

The normal map is sampled twice, in world space (XZ):
	Layer A at _Normal_Tiling, scrolling with the wind
	Layer B at _Normal_Tiling * WATER_LAYER_B_SCALE, scrolling slower and turned WaterWind.LAYER_B_ANGLE degrees off the wind, so the layers never move together
Both layers also drift a little on their own (_Flow_Idle), so still water never freezes

Side faces (waterfalls, edges against air) get their own normal map that falls down the face (see WaterSideUV), since falling water is never a flat mirror.
The graph's Double-Sided Mode must be Flipped Normals: the far faces of a column are seen from behind, and their normals must face the viewer
*/

// Set by WaterWind.cs. Not material properties, so they don't go in the graph's Blackboard
float4 _Water_Flow; // xy = offset of layer A, zw = offset of layer B. UV units in [0, 1): the texture repeats every 1
float4 _Water_Wind; // xy = wind (GlobalWindHandler's resistant wind: wind / MAX_GLOBAL_WIND_POWER), z = its length
float4 _Water_Fall; // x = offset of the falling normal map of side faces. UV units in [0, 1)

// Must follow WaterWind.LAYER_B_SCALE
#define WATER_LAYER_B_SCALE 1.37

/*
UVs of the two normal map layers and how much the wind roughens them. unityWS is the Unity position (Position node in Absolute World space: HDRP's World space is camera-relative).
The Unity position stays small (the floating origin keeps it near 0), so it's used whole and the UVs have no seams for the mip selection to trip on.
The origin is added as its own wrapped term, so the pattern stays anchored to the world when the origin is shifted.
chop multiplies the normal strength: 1 with no wind, 1 + windChop at full wind
*/
void WaterNormalUV_float(float3 unityWS, float tiling, float windChop, out float2 uvA, out float2 uvB, out float chop){
	float tilingB = tiling * WATER_LAYER_B_SCALE;

	uvA = unityWS.xz * tiling + frac(_WorldOrigin.xz * tiling) - _Water_Flow.xy;
	uvB = unityWS.xz * tilingB + frac(_WorldOrigin.xz * tilingB) - _Water_Flow.zw;
	chop = 1.0 + windChop * _Water_Wind.z;
}

/*
UV of the falling normal map of a side face. unityWS is the Unity position (Position node in Absolute World space), tangentWS the face's tangent (Tangent Vector node, World space).
U runs along the tangent and V up the face, matching the tangent frame of side faces (their bitangent points up), so the normal map isn't turned.
The tangent isn't flipped on back faces, so both sides of a sheet show the same pattern. Side faces are axis-aligned, so the origin term stays exact.
stretch below 1 stretches the texture vertically into streaks. _Water_Fall grows over time, so the pattern falls
*/
void WaterSideUV_float(float3 unityWS, float3 tangentWS, float tiling, float stretch, out float2 uv){
	float along = dot(unityWS.xz, tangentWS.xz) * tiling + frac(dot(_WorldOrigin.xz, tangentWS.xz) * tiling);
	float up = unityWS.y * tiling * stretch + _Water_Fall.x;

	uv = float2(along, up);
}

#endif
