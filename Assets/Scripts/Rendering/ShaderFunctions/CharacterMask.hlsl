#ifndef CHARACTER_MASK_INCLUDED
#define CHARACTER_MASK_INCLUDED

/*
Colour of a character model texel, used by CharacterMask.shadergraph
	Every model texture is an RGB mask: R = skin colour, G = primary colour, B = secondary colour, A = cut-out
	The channels add up, so a texel can blend colours (a soft edge between skin and cloth, for example)
*/
void CharacterMask_float(float4 mask, float4 skin, float4 primary, float4 secondary, out float3 color, out float alpha){
	color = mask.r * skin.rgb + mask.g * primary.rgb + mask.b * secondary.rgb;
	alpha = mask.a;
}

void CharacterMask_half(half4 mask, half4 skin, half4 primary, half4 secondary, out half3 color, out half alpha){
	color = mask.r * skin.rgb + mask.g * primary.rgb + mask.b * secondary.rgb;
	alpha = mask.a;
}

/*
Colour of a face texel, used by Face.shadergraph
	Face textures are colour images (imported as sRGB), read by what their texel's colour is:
		transparent            -> skin colour (the face is a decal over the head)
		grey (R = G = B)       -> that grey, as it is (black and white included)
		only red   (G = B = 0) -> skin colour x R
		only blue  (R = G = 0) -> primary colour x B (the eye colour)
		only green (R = B = 0) -> secondary colour x G
		red = blue (G = 0)     -> hair colour x R
		anything else          -> itself
	Channels are compared in 8-bit sRGB levels, with FACE_LEVEL_TOLERANCE levels of slack, so a texel painted as
	(200, 0, 200) is still "red = blue" after sampling. The x R / x B / x G factors are those same 0..1 levels, so a
	face pixel and a body mask pixel with the same value give the same shade.
	skinTint multiplies the skin colour (the Dragonling scales, or white).
*/
#define FACE_LEVEL_TOLERANCE 1.5

float3 FaceLinearToLevels(float3 c){
	c = saturate(c);
	float3 low = c * 12.92;
	float3 high = 1.055 * pow(c, 1.0 / 2.4) - 0.055;
	return lerp(high, low, step(c, 0.0031308)) * 255.0;		// the exact sRGB curve (linear toe below 0.0031308)
}

void FaceMask_float(float4 texel, float4 skin, float4 eyes, float4 secondary, float4 hair, float4 skinTint, out float3 color){
	float3 lv = FaceLinearToLevels(texel.rgb);
	float3 f = lv / 255.0;
	float3 skinColor = skin.rgb * skinTint.rgb;
	bool rZero = lv.r < FACE_LEVEL_TOLERANCE;
	bool gZero = lv.g < FACE_LEVEL_TOLERANCE;
	bool bZero = lv.b < FACE_LEVEL_TOLERANCE;
	float3 c = texel.rgb;

	if(abs(lv.r - lv.g) < FACE_LEVEL_TOLERANCE && abs(lv.g - lv.b) < FACE_LEVEL_TOLERANCE)
		c = texel.rgb;
	else if(gZero && bZero)
		c = skinColor * f.r;
	else if(rZero && gZero)
		c = eyes.rgb * f.b;
	else if(rZero && bZero)
		c = secondary.rgb * f.g;
	else if(gZero && abs(lv.r - lv.b) < FACE_LEVEL_TOLERANCE)
		c = hair.rgb * f.r;

	color = lerp(skinColor, c, texel.a);
}

void FaceMask_half(half4 texel, half4 skin, half4 eyes, half4 secondary, half4 hair, half4 skinTint, out half3 color){
	float3 c;
	FaceMask_float(texel, skin, eyes, secondary, hair, skinTint, c);
	color = (half3)c;
}

/*
Colour of a monster model texel, used by MonsterMask.shadergraph (see ModelDescriptor)
	A monster is one mesh with one material: its mask is read as CharacterMask, except inside faceRect
	faceRect (UV min x, min y, width, height) is a square of the mask its face is UV'd into. There the face strip is drawn instead:
	faceFrames square frames side by side, and the one at expressionIndex is shown, coloured with the Face code (FaceMask)
	faceFrames 0 turns the face off. The strip is sampled at mip 0 with its own sampler (point filter), so frames never bleed
	Alpha is the mask's A: a cut-out (clipped below 0.5) on the opaque template, the opacity of each texel on the transparent one (model isTransparent).
	The face's painted texels are always solid, so eyes stay solid on a see-through body. Its transparent texels keep the mask's A
*/
void MonsterMask_float(float4 mask, float4 skin, float4 primary, float4 secondary, float2 uv, UnityTexture2D faceTexture, float4 faceRect, float faceFrames, float expressionIndex, float4 eyes, float4 hair, out float3 color, out float alpha){
	CharacterMask_float(mask, skin, primary, secondary, color, alpha);

	float2 f = (uv - faceRect.xy) / max(faceRect.zw, float2(1e-5, 1e-5));

	if(faceFrames >= 1.0 && f.x >= 0.0 && f.y >= 0.0 && f.x < 1.0 && f.y < 1.0){
		float frame = clamp(floor(expressionIndex + 0.5), 0.0, faceFrames - 1.0);
		float2 st = float2((frame + min(f.x, 0.9999)) / faceFrames, min(f.y, 0.9999));
		float4 texel = SAMPLE_TEXTURE2D_LOD(faceTexture.tex, faceTexture.samplerstate, st, 0);
		float3 c;

		FaceMask_float(texel, skin, eyes, secondary, hair, float4(1.0, 1.0, 1.0, 1.0), c);
		color = c;
		alpha = lerp(mask.a, 1.0, texel.a);
	}
}

void MonsterMask_half(half4 mask, half4 skin, half4 primary, half4 secondary, half2 uv, UnityTexture2D faceTexture, half4 faceRect, half faceFrames, half expressionIndex, half4 eyes, half4 hair, out half3 color, out half alpha){
	float3 c;
	float a;
	MonsterMask_float(mask, skin, primary, secondary, uv, faceTexture, faceRect, faceFrames, expressionIndex, eyes, hair, c, a);
	color = (half3)c;
	alpha = (half)a;
}

#endif
