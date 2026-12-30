#ifndef VOXEL_LIGHT_INTENSITY_INCLUDED
#define VOXEL_LIGHT_INTENSITY_INCLUDED

// Set by VoxelLightHandler. xyz = position, w = radius. An element with y < -10 ends the list
float4 _VOXEL_LIGHT_BUFFER[32];

// Set by ShaderLoader and AmbientHandler
float _VoxelLightFalloff;
float _VoxelLightFloor;
float _ExtraLightIntensity;
// Set by ShaderLoader. Brightness (nits) of the glow of a white surface that glows the most (see VoxelLightShadeGlow)
float _VoxelGlowIntensity;
// Set by AmbientHandler from the Ambience Preset. Uniform glow (nits) of every surface, lighting faces no light reaches
float _VoxelLightAmbient;
// Set by AmbientHandler. Brightness (nits) of Dark Adaptation at the camera, and xyz = camera position, w = radius
float _DarkAdaptation;
float4 _DarkAdaptationCenter;
// Set by AmbientHandler from the Ambience Preset. Shaft Light: rgb = brightness (nits) of a white surface facing it, xyz of the direction points towards it
float4 _VoxelShaftLight;
float4 _VoxelShaftDirection;
// Set by AmbientHandler from the Ambience Preset. Shaft Ambient: rgb = brightness (nits) of the sky's ambient light that comes down shafts. It lights every face by its Natural Light
float4 _VoxelShaftAmbient;
// Set by ChunkLoader from Configurations (the Fullbright option). 1 = every surface is lit as if its natural and extra light were level 15
float _VoxelFullbright;

static const float VOXEL_LIGHT_DEFAULT_FALLOFF = 0.8;
static const float DARK_ADAPTATION_EDGE_ON = 0.35;
// The Shaft Light follows the Natural Light curve raised to this power, so it is strong in direct sunlight (level 15) and fades fast in indirect light
static const float SHAFT_LIGHT_SHARPNESS = 4;

// Returns the strongest moving light (held torches, spells...) reaching fragPos, normalized to [0,1]
float GetMovingVoxelLight(float3 fragPos){
    float intensity = 0;
    float dist;

    for (int i = 0; i < 32; i++){
        if(_VOXEL_LIGHT_BUFFER[i].y < -10){
            break;
        }

        dist = distance(fragPos, _VOXEL_LIGHT_BUFFER[i].xyz);

        if (dist < _VOXEL_LIGHT_BUFFER[i].w){
            intensity = max(intensity, 1 - (dist/_VOXEL_LIGHT_BUFFER[i].w));
        }
    }

    return saturate(intensity);
}

// Maps a normalized light level (level/15) to brightness. Every level below 15 multiplies the light by the falloff,
// remapped so that level 15 is 1 and level 0 is 0
float VoxelLightCurve(float level){
    float falloff = _VoxelLightFalloff > 0 ? _VoxelLightFalloff : VOXEL_LIGHT_DEFAULT_FALLOFF;
    float minimum = pow(falloff, 15);

    return saturate((pow(falloff, 15 * (1 - saturate(level))) - minimum) / (1 - minimum));
}

void CalculateMovingVoxelLight_float(float3 fragPos, out float intensity){
    intensity = GetMovingVoxelLight(fragPos);
}

/*
Dark Adaptation: inside caves, unlit surfaces near the camera glow very faintly, like eyes getting used to the dark.
Fades to black at _DarkAdaptationCenter.w blocks, and faces pointing at the camera get more than faces seen edge-on,
so the floor and block edges read as a dark outline instead of a flat wash. Fragment stage only (uses derivatives)
*/
float GetDarkAdaptation(float3 fragPos){
    if(_DarkAdaptation <= 0 || _DarkAdaptationCenter.w <= 0)
        return 0;

    float3 toCamera = _DarkAdaptationCenter.xyz - fragPos;
    float dist = length(toCamera);
    float fade = saturate(1 - dist / _DarkAdaptationCenter.w);
    float3 faceNormal = normalize(cross(ddy(fragPos), ddx(fragPos)));
    float facing = abs(dot(faceNormal, toCamera / max(dist, 0.001)));

    return _DarkAdaptation * fade * fade * lerp(DARK_ADAPTATION_EDGE_ON, 1, facing);
}

/*
Shaft Light: underground ambiences have no realtime sun, so surfaces that see the sky through a shaft are lit here by the sky's
directional light (the sun by day, the moon by night). It has no shadows and is only gated by Natural Light, so light sources never receive it.
naturalLight is the curved Natural Light. Fragment stage only (uses derivatives)
*/
float3 GetShaftLight(float3 fragPos, float naturalLight){
    if(max(_VoxelShaftLight.r, max(_VoxelShaftLight.g, _VoxelShaftLight.b)) <= 0)
        return float3(0, 0, 0);

    // Visible faces always point at the camera, so the face normal is flipped towards it
    float3 faceNormal = normalize(cross(ddy(fragPos), ddx(fragPos)));
    faceNormal *= sign(dot(faceNormal, _DarkAdaptationCenter.xyz - fragPos));

    return _VoxelShaftLight.rgb * saturate(dot(faceNormal, _VoxelShaftDirection.xyz)) * pow(naturalLight, SHAFT_LIGHT_SHARPNESS);
}

// natural and extra are normalized light levels (level/15)
// albedoMask multiplies the Base Color, so realtime lights still shade the surface where there is voxel light
// extraEmission is the brightness given by Extra Lights (light blocks and moving lights), independent of the sky's ambient light.
// It only scales the surface's own color. The color of a light comes from the realtime Point Light of its source
// skyOcclusion goes into Occlusion: natural light is how much of the sky a voxel sees, so sky ambient and reflections fade without it
// An unlit voxel keeps _VoxelLightFloor of the sky ambient (albedoMask * skyOcclusion), so it is near-black instead of black
// Inside caves, unlit surfaces near the camera also get Dark Adaptation, so a very dark outline of the cave is visible
// Every surface also glows by the ambience's _VoxelLightAmbient, so faces no light reaches are not pitch black
// Underground, surfaces that see the sky through a shaft are also lit by the Shaft Light, and every face reached by Natural Light by the Shaft Ambient
// Fullbright treats every surface as natural and extra level 15: the Extra Light emission lights it even where the ambience gives no light (caves)
void VoxelLightShade_float(float natural, float extra, float3 fragPos, float3 albedo, out float albedoMask, out float3 extraEmission, out float skyOcclusion){
    if(_VoxelFullbright > 0.5){
        natural = 1;
        extra = 1;
    }

    float extraLight = VoxelLightCurve(max(extra, GetMovingVoxelLight(fragPos)));
    float naturalLight = VoxelLightCurve(natural);
    float floorRoot = sqrt(saturate(_VoxelLightFloor));
    float darkness = 1 - max(naturalLight, extraLight);
    float3 shaftLight = GetShaftLight(fragPos, naturalLight) + _VoxelShaftAmbient.rgb * naturalLight;

    albedoMask = lerp(floorRoot, 1, max(naturalLight, extraLight));
    skyOcclusion = lerp(floorRoot, 1, naturalLight);
    extraEmission = albedo * (extraLight * _ExtraLightIntensity + darkness * GetDarkAdaptation(fragPos) + _VoxelLightAmbient + shaftLight);
}

// Same as VoxelLightShade, for surfaces that can glow by themselves in their own color, whatever light reaches them (Aura Crystals).
// glowMask is the alpha of the -PBR texture. It's inverted, so textures without alpha never glow: 1 = no glow, 0 = the most glow
void VoxelLightShadeGlow_float(float natural, float extra, float3 fragPos, float3 albedo, float glowMask, out float albedoMask, out float3 extraEmission, out float skyOcclusion){
    VoxelLightShade_float(natural, extra, fragPos, albedo, albedoMask, extraEmission, skyOcclusion);
    extraEmission += albedo * (1 - saturate(glowMask)) * _VoxelGlowIntensity;
}

/*
Ambient light of the sky for the Override Baked GI of the opaque voxel graphs (Baked GI and Baked Back GI blocks).
Reads HDRP's GPU ambient probe (_AmbientProbeData), which HDRP computes from the sky every frame and Unity's legacy environment never touches.
Why the graphs override Baked GI: with the Light Probe System on Adaptive Probe Volumes (which stopped the sky flicker of standalone builds),
Deferred only keeps a material's Ambient Occlusion on pixels without emission. The voxel shaders gate the sky ambient through AO (skyOcclusion)
and emit in caves, so caves got the full sky ambient. Overriding Baked GI marks the pixel as lightmapped, so HDRP stores ambient * AO in the
GBuffer as it did before APV. normalWS is the normal-mapped normal; the back GI (transmission) uses the flipped one, like HDRP's APV fallback.
The SH is evaluated here instead of through SampleSH9, so it doesn't depend on SphericalHarmonics.hlsl being included in every pass
*/
float3 EvaluateVoxelAmbientProbe(float3 n){
#if defined(AMBIENT_PROBE_BUFFER) && !defined(SHADERGRAPH_PREVIEW)
    float4 vA = float4(n, 1);
    float4 vB = n.xyzz * n.yzzx;
    float vC = n.x * n.x - n.y * n.y;

    float3 result;
    result.r = dot(_AmbientProbeData[0], vA) + dot(_AmbientProbeData[3], vB);
    result.g = dot(_AmbientProbeData[1], vA) + dot(_AmbientProbeData[4], vB);
    result.b = dot(_AmbientProbeData[2], vA) + dot(_AmbientProbeData[5], vB);
    result += _AmbientProbeData[6].rgb * vC;

    return result;
#else
    return float3(0, 0, 0);
#endif
}

void VoxelAmbientGI_float(float3 normalWS, out float3 bakedGI, out float3 backBakedGI){
    float3 n = normalWS * rsqrt(max(dot(normalWS, normalWS), 1e-6));

    bakedGI = EvaluateVoxelAmbientProbe(n);
    backBakedGI = EvaluateVoxelAmbientProbe(-n);
}

// Ground Emission: up-facing blocks glow by their natural light (multiplied by _SkyLightMultiplier in the graph).
// Goes through the same curve, so dim cave floors barely glow
void VoxelLightGround_float(float natural, out float groundLight){
    groundLight = _VoxelFullbright > 0.5 ? 1 : VoxelLightCurve(natural);
}
// Same as VoxelLightShade, reading the raw Light UV of chunk meshes (x = natural level, y = extra level)
void VoxelLightShadeUV_float(float4 lightUV, float3 fragPos, float3 albedo, out float albedoMask, out float3 extraEmission, out float skyOcclusion){
    VoxelLightShade_float(lightUV.x / 15, (lightUV.y - 1) / 15, fragPos, albedo, albedoMask, extraEmission, skyOcclusion);
}

// Particles (ParticleLit graph): the voxel light of their spawn point comes in TEXCOORD0.zw (natural, extra), mapped like
// _EntityLightNatural and _EntityLightExtra (see ParticleEmissionHandler.GetVoxelLight). TEXCOORD0.xy is the texture sheet UV.
// The texture is tinted and faded by the vertex color (block variant tint and color over lifetime).
// normalWS faces up, like the top of a block, so camera-facing particles are lit the same from every view angle
void VoxelLightShadeParticle_float(float4 uv0, float4 texColor, float4 vertexColor, float3 fragPos, out float3 baseColor, out float alpha, out float3 extraEmission, out float skyOcclusion, out float3 normalWS){
    float3 albedo = texColor.rgb * vertexColor.rgb;
    float albedoMask;

    VoxelLightShade_float(uv0.z, uv0.w, fragPos, albedo, albedoMask, extraEmission, skyOcclusion);
    baseColor = albedo * albedoMask;
    alpha = texColor.a * vertexColor.a;
    normalWS = float3(0, 1, 0);
}

#endif