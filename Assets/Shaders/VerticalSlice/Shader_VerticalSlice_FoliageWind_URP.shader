Shader "VerticalSlice/FoliageWind"
{
    Properties
    {
        [MainTexture] _BaseMap ("Base Color", 2D) = "white" {}
        [MainColor] _BaseColor ("Tint", Color) = (1,1,1,1)
        [Normal] _NormalMap ("Normal", 2D) = "bump" {}
        _NormalStrength ("Normal Strength", Range(0,1)) = 0.45
        _PackedMask ("Linear Metal, Occlusion, Detail, Smoothness", 2D) = "white" {}
        _Cutoff ("Coverage Cutoff", Range(0,1)) = 0.45
        [HideInInspector] _FlashIntensity ("Impact Light", Float) = 0
        [HideInInspector] _ZWrite ("Write Depth", Float) = 1
        [HideInInspector] _SourceBlend ("Source", Float) = 1
        [HideInInspector] _DestinationBlend ("Destination", Float) = 0
        _WindAmplitude ("Wind Travel In Meters", Range(0,0.2)) = 0.045
        _RootHeight ("Anchored Height", Float) = 0
        _TipHeight ("Free Height", Float) = 0.4
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="AlphaTest" "RenderType"="TransparentCutout" }
        Cull Off
        HLSLINCLUDE
        #define VERTICAL_SLICE_FOLIAGE 1
        #include "VerticalSliceSurface.hlsl"
        ENDHLSL

        Pass
        {
            Name "Forward"
            Tags { "LightMode"="UniversalForward" }
            Blend [_SourceBlend] [_DestinationBlend]
            ZWrite [_ZWrite]
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex SurfacePosition
            #pragma fragment ShadeSurface
            #pragma multi_compile _ _FORWARD_PLUS
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT

            half4 ShadeSurface(SurfaceInterpolators input) : SV_Target
            {
                half4 surface = ReadSurface(input);
                half4 mask = SAMPLE_TEXTURE2D(_PackedMask, sampler_PackedMask, input.uv);
                half3 normal = SurfaceNormal(input);
                half3 view = GetWorldSpaceNormalizeViewDir(input.positionWS);
                Light sun = Sunlight(input.positionWS);
                half facing = dot(normal, sun.direction);
                // Recover edge color when a mip averages an opaque leaf with
                // transparent black. The clip threshold bounds the amplification.
                half3 leaf = saturate(surface.rgb / max(surface.a, _Cutoff));
                half3 fill = half3(0.33h, 0.43h, 0.39h) * lerp(0.45h, 1.0h, mask.g);
                half diffuse = saturate((facing + 0.38h) * 0.72h);
                half transmission = saturate(-facing) * input.leafWeight;
                half3 light = (diffuse + transmission * half3(0.97h, 0.71h, 0.28h)) * sun.color;
                half3 color = leaf * (fill + light * sun.shadowAttenuation + LanternLight(input, normal));
                color += half3(0.13h, 0.11h, 0.015h) * input.leafWeight * mask.b;
                return half4(FinishSurface(color, input.positionWS), surface.a);
            }
            ENDHLSL
        }
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode"="ShadowCaster" }
            ZWrite On
            ColorMask 0
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex ShadowPosition
            #pragma fragment DepthOnly
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            ENDHLSL
        }
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            ZWrite On
            ColorMask R
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex SurfacePosition
            #pragma fragment DepthOnly
            ENDHLSL
        }
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode"="DepthNormalsOnly" }
            ZWrite On
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex SurfacePosition
            #pragma fragment DepthNormal
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            ENDHLSL
        }
    }
}
