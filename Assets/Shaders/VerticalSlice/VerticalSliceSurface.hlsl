#ifndef VERTICAL_SLICE_SURFACE_INCLUDED
#define VERTICAL_SLICE_SURFACE_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

TEXTURE2D(_BaseMap);
SAMPLER(sampler_BaseMap);
TEXTURE2D(_PackedMask);
SAMPLER(sampler_PackedMask);
TEXTURE2D(_NormalMap);
SAMPLER(sampler_NormalMap);
TEXTURE2D(_EmissionMap);
SAMPLER(sampler_EmissionMap);

// Depth, shadow and color passes need the same layout or batching can read stale values.
CBUFFER_START(UnityPerMaterial)
    float4 _BaseMap_ST;
    half4 _BaseColor;
    half4 _EmissionColor;
    half _Cutoff;
    half _NormalStrength;
    half _FlashIntensity;
    half _SkinResponse;
    half _Overlay;
    half _WindAmplitude;
    float _RootHeight;
    float _TipHeight;
    float _ZWrite;
    float _SourceBlend;
    float _DestinationBlend;
CBUFFER_END

struct SurfaceVertex
{
    float4 positionOS : POSITION;
    float3 normalOS : NORMAL;
    float4 tangentOS : TANGENT;
    float2 uv : TEXCOORD0;
};

struct SurfaceInterpolators
{
    float4 positionCS : SV_POSITION;
    float3 positionWS : TEXCOORD0;
    half3 normalWS : TEXCOORD1;
    half4 tangentWS : TEXCOORD2;
    float2 uv : TEXCOORD3;
    half leafWeight : TEXCOORD4;
};

// Anchor the lower stem in every pass. World phase keeps adjacent tufts in the
// same gust, while the higher frequency adds independent movement at their tips.
SurfaceInterpolators SurfacePosition(SurfaceVertex input)
{
    SurfaceInterpolators output;
    float3 position = TransformObjectToWorld(input.positionOS.xyz);
    output.leafWeight = 0;
#if defined(VERTICAL_SLICE_FOLIAGE)
    float height = position.y - TransformObjectToWorld(float3(0, 0, 0)).y;
    output.leafWeight = smoothstep(_RootHeight, _TipHeight, height);
    float phase = dot(position.xz, float2(1.34, 0.73)) - _Time.y * 2.2;
    float flutter = sin(phase * 3.2 + position.y * 4.0) * 0.22;
    position.xz += _WindAmplitude * output.leafWeight * float2(sin(phase) + flutter, 0.4 * cos(phase));
#endif
    output.positionWS = position;
    output.positionCS = TransformWorldToHClip(position);
    output.normalWS = TransformObjectToWorldNormal(input.normalOS);
    output.tangentWS = half4(TransformObjectToWorldDir(input.tangentOS.xyz), input.tangentOS.w * GetOddNegativeScale());
    output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
    return output;
}

half4 ReadSurface(SurfaceInterpolators input)
{
    half4 surface = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv) * _BaseColor;
    clip(surface.a - _Cutoff);
    return surface;
}

half3 SurfaceNormal(SurfaceInterpolators input)
{
    half3 normal = SafeNormalize(input.normalWS);
    half3 tangent = SafeNormalize(input.tangentWS.xyz);
    half3 bitangent = cross(normal, tangent) * input.tangentWS.w;
    half3 detail = UnpackNormalScale(SAMPLE_TEXTURE2D(_NormalMap, sampler_NormalMap, input.uv), _NormalStrength);
    normal = SafeNormalize(detail.x * tangent + detail.y * bitangent + normal * detail.z);
    // Round the lit canopy without flattening the stems.
    return SafeNormalize(lerp(normal, half3(0, 1, 0), input.leafWeight * 0.42h));
}

float3 _LightDirection;
float3 _LightPosition;

SurfaceInterpolators ShadowPosition(SurfaceVertex input)
{
    SurfaceInterpolators output = SurfacePosition(input);
    float3 direction = _LightDirection;
#if defined(_CASTING_PUNCTUAL_LIGHT_SHADOW)
    direction = normalize(_LightPosition - output.positionWS);
#endif
    output.positionCS = TransformWorldToHClip(ApplyShadowBias(output.positionWS, output.normalWS, direction));
#if UNITY_REVERSED_Z
    output.positionCS.z = min(output.positionCS.z, output.positionCS.w * UNITY_NEAR_CLIP_VALUE);
#else
    output.positionCS.z = max(output.positionCS.z, output.positionCS.w * UNITY_NEAR_CLIP_VALUE);
#endif
    return output;
}

half4 DepthOnly(SurfaceInterpolators input) : SV_Target
{
    ReadSurface(input);
    return 0;
}

half4 DepthNormal(SurfaceInterpolators input) : SV_Target
{
    ReadSurface(input);
    half3 normal = SurfaceNormal(input);
#if defined(_GBUFFER_NORMALS_OCT)
    float2 encoded = PackNormalOctQuadEncode(normal) * 0.5 + 0.5;
    return half4(PackFloat2To888(saturate(encoded)), 0);
#else
    return half4(normal, 0);
#endif
}

Light Sunlight(float3 positionWS)
{
#if defined(_MAIN_LIGHT_SHADOWS_SCREEN)
    return GetMainLight(ComputeScreenPos(TransformWorldToHClip(positionWS)));
#else
    return GetMainLight(TransformWorldToShadowCoord(positionWS));
#endif
}

half3 LanternLight(SurfaceInterpolators input, half3 normal)
{
    half3 total = 0;
#if defined(_ADDITIONAL_LIGHTS)
    // Forward+ obtains the point light list from screen tiles. The conventional
    // forward path uses the per-object list through the same URP loop.
    InputData inputData = (InputData)0;
    inputData.positionWS = input.positionWS;
    inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
    uint count = GetAdditionalLightsCount();
    LIGHT_LOOP_BEGIN(count)
        Light lamp = GetAdditionalLight(lightIndex, input.positionWS);
        total += lamp.color * lamp.distanceAttenuation * saturate(dot(normal, lamp.direction) * 0.8h + 0.2h);
    LIGHT_LOOP_END
#endif
    return total;
}

half3 FinishSurface(half3 color, float3 positionWS)
{
    // Start beyond the portrait and combat cameras. Thin the mist above the
    // rooftops so silhouettes stay readable against the horizon.
    float distanceFromEye = distance(positionWS, _WorldSpaceCameraPos);
    float mist = smoothstep(6.0, 39.0, distanceFromEye) * exp2(-max(0.0, positionWS.y) * 0.13);
    half3 flash = half3(1.0h, 0.62h, 0.28h) * (_FlashIntensity * 0.52h);
    return lerp(color + flash, unity_FogColor.rgb, mist * 0.86);
}
#endif
