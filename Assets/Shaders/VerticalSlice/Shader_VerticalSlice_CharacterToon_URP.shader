Shader "VerticalSlice/CharacterToon"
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
        _SkinResponse ("Resident Ramp", Range(0,1)) = 1
        _Overlay ("Face Overlay", Range(0,1)) = 0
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
                // Decode the five discrete blue-channel material bands (leather, collar,
                // hair = 170/255 = 0.667, oral = 212/255 = 0.831, skin = 255/255 = 1.0)
                // with narrow transitions so texture filtering never leaks peach skin shade
                // onto white anime teeth or hair silk onto the oral cavity.
                half leather = 1.0h - smoothstep(0.31h, 0.37h, mask.b);
                half skin = smoothstep(0.90h, 0.95h, mask.b) * _SkinResponse;
                half oral = smoothstep(0.74h, 0.78h, mask.b) * (1.0h - smoothstep(0.88h, 0.92h, mask.b)) * _SkinResponse;
                half hair = smoothstep(0.52h, 0.58h, mask.b) * (1.0h - smoothstep(0.74h, 0.78h, mask.b)) * _SkinResponse;
                half illumination = (facing + 1.0h) * 0.5h * sun.shadowAttenuation;
                // Separate midtone and sun bands. Preserve a warm, saturated terminator
                // even when direct light disappears under bangs and cast shadows.
                half midtone = smoothstep(0.37h, 0.40h, illumination);
                half sunlight = smoothstep(0.63h, 0.66h, illumination);
                half3 coolShade = half3(0.43h, 0.46h, 0.61h) * (1.0h - leather * 0.12h);
                half3 shadow = lerp(coolShade, half3(0.92h, 0.53h, 0.41h), skin);
                half3 middle = lerp(half3(0.80h, 0.79h, 0.90h), half3(1.04h, 0.77h, 0.67h), skin);
                half3 ramp = lerp(lerp(shadow, middle, midtone), 0.52h + 0.55h * sun.color, sunlight);
                half3 color = surface.rgb * (ramp + LanternLight(input, normal)) * lerp(0.63h, 1.0h, mask.g);
                half3 halfway = SafeNormalize(view + sun.direction);
                half metalHighlight = smoothstep(0.93h, 0.965h, dot(normal, halfway)) * mask.r;
                // Project the half vector across the strand direction. The narrow
                // shifted lobe forms a silk band instead of a circular plastic spot.
                half3 strand = SafeNormalize(cross(input.tangentWS.xyz, normal) + 0.19h * normal);
                half silk = 1.0h - smoothstep(0.045h, 0.19h, abs(dot(strand, halfway)));
                color += sun.color * mask.a * midtone * (metalHighlight + hair * silk * 0.32h);
                half rim = pow(1.0h - saturate(dot(normal, view)), 3.5h);
                color += max(0, SampleSH(half3(0,1,0))) * rim * lerp(0.32h, 0.09h, skin);
                // Keep anime teeth crisp ivory-white (~93%-102% albedo) inside upper-lip
                // cast shadows without exceeding the >1.0 URP Bloom threshold, while inner
                // mouth corners retain rich warm rose-crimson albedo contrast.
                color = lerp(color, surface.rgb * (0.93h + 0.09h * sunlight), oral);
                // Iris and brow geometry follows the original skinned head. Preserve
                // ink contrast and eye highlights without inventing new face geometry.
                color = lerp(color, surface.rgb * (0.92h + 0.12h * sunlight), _Overlay);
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
