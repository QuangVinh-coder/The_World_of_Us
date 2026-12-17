Shader "VerticalSlice/WorldStylized"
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
        _EmissionMap ("Arcane Inlay", 2D) = "black" {}
        [HDR] _EmissionColor ("Inlay Radiance", Color) = (0,0,0,1)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="AlphaTest" "RenderType"="TransparentCutout" }
        Cull Back
        HLSLINCLUDE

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
                // Darken occluded plaster joints twice, keeping sunlit timber legible.
                half crevice = lerp(0.38h, 1.0h, mask.g * mask.g);
                half sunBand = smoothstep(-0.12h, 0.2h, facing) * sun.shadowAttenuation;
                half3 direct = sun.color * sunBand * (0.28h + 0.48h * saturate(facing));
                // Bounce fades over the height of a doorway, leaving the roof cool.
                half bounce = 1.0h - smoothstep(0.0h, 2.4h, input.positionWS.y);
                half3 fill = max(half3(0.27h, 0.28h, 0.33h), SampleSH(normal));
                fill += half3(0.21h, 0.105h, 0.05h) * bounce;
                half3 color = surface.rgb * crevice * (fill + direct + LanternLight(input, normal));
                half reflection = saturate(dot(normal, SafeNormalize(view + sun.direction)));
                // Smooth metal receives a narrower bright facet than dry stone.
                half facet = smoothstep(0.78h + 0.16h * mask.a, 0.995h, reflection);
                half3 highlight = lerp(half3(0.13h, 0.11h, 0.09h), surface.rgb, mask.r);
                color += highlight * facet * mask.a * sunBand;
                color += SAMPLE_TEXTURE2D(_EmissionMap, sampler_EmissionMap, input.uv).rgb * _EmissionColor.rgb * mask.b;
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
