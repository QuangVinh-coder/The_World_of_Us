Shader "GameProject3D/Stylized/StylizedFoliageURP"
{
    Properties
    {
        [Header(Base Foliage Texture and Alpha Clip)]
        [MainTexture] _BaseMap ("Base Color and Alpha Map (sRGB)", 2D) = "white" {}
        [MainColor] _BaseColor ("Base Color Tint", Color) = (1.0, 1.0, 1.0, 1.0)
        _AlphaCutoff ("Alpha Clip Cutoff", Range(0.0, 0.99)) = 0.5

        [Header(Two Tone Sunlit Canopy Shading)]
        _SunlitCanopyTint ("Sunlit Canopy Tint", Color) = (1.08, 1.12, 0.86, 1.0)
        _ShadedCanopyTint ("Shaded Canopy Tint", Color) = (0.42, 0.58, 0.52, 1.0)
        _CanopyGradientStart ("Canopy Height Start Meters", Float) = 0.0
        _CanopyGradientSpan ("Canopy Height Span Meters", Float) = 1.0
        _RampThreshold ("Diffuse Ramp Threshold", Range(-0.5, 0.8)) = 0.05
        _RampSmoothness ("Diffuse Ramp Softness", Range(0.02, 0.6)) = 0.25
        _SubsurfaceColor ("Backlit Translucency Color", Color) = (0.85, 0.98, 0.48, 1.0)
        _SubsurfaceStrength ("Backlit Translucency Strength", Range(0.0, 1.5)) = 0.35
        _AmbientStrength ("Ambient Hemisphere Strength", Range(0.0, 2.0)) = 0.95

        [Header(Deterministic Wind Vertex Sway)]
        _WindSpeed ("Wind Oscillation Speed", Float) = 1.6
        _WindAmplitude ("Wind Sway Amplitude Meters", Float) = 0.06
        _WindFrequency ("Wind Spatial Frequency", Float) = 1.35
        _WindMaskStartHeight ("Wind Root Anchor Height Meters", Float) = 0.05
        _WindMaskHeight ("Wind Full Sway Height Meters", Float) = 0.65
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "TransparentCutout"
            "Queue" = "AlphaTest"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }

        // Shared UnityPerMaterial constant buffer across all passes guarantees SRP Batcher compatibility.
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor;
            half4 _SunlitCanopyTint;
            half4 _ShadedCanopyTint;
            half4 _SubsurfaceColor;
            half _AlphaCutoff;
            float _CanopyGradientStart;
            float _CanopyGradientSpan;
            half _RampThreshold;
            half _RampSmoothness;
            half _SubsurfaceStrength;
            half _AmbientStrength;
            float _WindSpeed;
            float _WindAmplitude;
            float _WindFrequency;
            float _WindMaskStartHeight;
            float _WindMaskHeight;
        CBUFFER_END

        // Computes deterministic world-space wind displacement anchored at the base of the mesh.
        // Anchoring below _WindMaskStartHeight prevents grass roots or tree trunks from detaching from terrain.
        float3 ApplyDeterministicWindDisplacement(float3 positionOS)
        {
            float3 positionWS = TransformObjectToWorld(positionOS);
            float heightMask = saturate((positionOS.y - _WindMaskStartHeight) / max(_WindMaskHeight, 0.05));
            float smoothMask = heightMask * heightMask;

            float phasePrimary = _Time.y * _WindSpeed + positionWS.x * _WindFrequency + positionWS.z * (_WindFrequency * 0.73);
            float phaseSecondary = _Time.y * (_WindSpeed * 1.47) + positionWS.z * (_WindFrequency * 1.15);

            float swayX = sin(phasePrimary) * _WindAmplitude * smoothMask;
            float swayZ = cos(phaseSecondary) * (_WindAmplitude * 0.65) * smoothMask;

            positionWS.x += swayX;
            positionWS.z += swayZ;
            return positionWS;
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            // Double-sided rendering keeps grass blades and leaf cards readable from all camera angles
            // while alpha-clipping eliminates expensive transparent overdraw.
            Cull Off
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex FoliageForwardVertex
            #pragma fragment FoliageForwardFragment

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile _ _FORWARD_PLUS
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            struct FoliageVertexInput
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct FoliageVertexOutput
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                half3 normalWS : TEXCOORD2;
                half canopyHeightFactor : TEXCOORD3;
                half fogFactor : TEXCOORD4;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            FoliageVertexOutput FoliageForwardVertex(FoliageVertexInput input)
            {
                FoliageVertexOutput output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                float3 displacedPositionWS = ApplyDeterministicWindDisplacement(input.positionOS.xyz);
                output.positionWS = displacedPositionWS;
                output.positionCS = TransformWorldToHClip(displacedPositionWS);
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.canopyHeightFactor = saturate((input.positionOS.y - _CanopyGradientStart) / max(_CanopyGradientSpan, 0.05));
                output.fogFactor = ComputeFogFactor(output.positionCS.z);
                return output;
            }

            half4 FoliageForwardFragment(FoliageVertexOutput input, half facing : VFACE) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                half4 albedoSample = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv);
                // Hard alpha-clip cutoff prevents transparent sorting artifacts and GPU overdraw on RTX 3050.
                clip(albedoSample.a - _AlphaCutoff);

                half3 baseAlbedo = albedoSample.rgb * _BaseColor.rgb;
                half3 normalWS = SafeNormalize(input.normalWS) * (facing >= 0.0h ? 1.0h : -1.0h);
                half3 viewDirectionWS = SafeNormalize(GetWorldSpaceViewDir(input.positionWS));

                InputData inputData = (InputData)0;
                inputData.positionWS = input.positionWS;
                inputData.normalWS = normalWS;
                inputData.viewDirectionWS = viewDirectionWS;
                inputData.shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);

                AmbientOcclusionFactor ambientOcclusion = GetScreenSpaceAmbientOcclusion(inputData.normalizedScreenSpaceUV);

                Light mainLight = GetMainLight(inputData.shadowCoord, inputData.positionWS, half4(1.0h, 1.0h, 1.0h, 1.0h));
                mainLight.color *= ambientOcclusion.directAmbientOcclusion;

                // Blend foliage normals slightly upward to emulate hand-painted anime canopy volume.
                half3 stylizedNormalWS = SafeNormalize(lerp(normalWS, half3(0.0h, 1.0h, 0.0h), 0.35h));
                half normalDotLight = dot(stylizedNormalWS, mainLight.direction);
                half halfSmoothness = max(_RampSmoothness * 0.5h, 0.005h);
                half rampFactor = smoothstep(_RampThreshold - halfSmoothness, _RampThreshold + halfSmoothness, normalDotLight);
                half sunlitWeight = saturate(rampFactor * mainLight.shadowAttenuation * lerp(0.55h, 1.0h, input.canopyHeightFactor));

                // Weight two-tone canopy tint toward green foliage pixels so shared-mesh tree bark retains warm wood hues.
                half foliageGreenMask = saturate((baseAlbedo.g - max(baseAlbedo.r, baseAlbedo.b)) * 4.0h + 0.15h);
                half3 canopyTone = lerp(_ShadedCanopyTint.rgb, _SunlitCanopyTint.rgb, sunlitWeight);
                half3 neutralTone = lerp(half3(0.45h, 0.48h, 0.56h), half3(1.0h, 1.0h, 1.0h), sunlitWeight);
                half3 appliedTone = lerp(neutralTone, canopyTone, foliageGreenMask);

                half3 mainLightContribution = baseAlbedo * appliedTone * mainLight.color;

                // Backlit leaf translucency adds sunlit golden-green warmth when looking toward the sun.
                half backlitAlignment = pow(saturate(dot(viewDirectionWS, -mainLight.direction)), 2.5h);
                half3 subsurfaceGlow = _SubsurfaceColor.rgb * backlitAlignment * _SubsurfaceStrength * foliageGreenMask * mainLight.color * mainLight.shadowAttenuation;

                // Support Forward+ clustered additional lights (such as lantern warmth illuminating nearby grass).
                half3 additionalContribution = half3(0.0h, 0.0h, 0.0h);
                #if defined(_ADDITIONAL_LIGHTS)
                uint additionalLightCount = GetAdditionalLightsCount();
                LIGHT_LOOP_BEGIN(additionalLightCount)
                    Light additionalLight = GetAdditionalLight(lightIndex, inputData.positionWS, half4(1.0h, 1.0h, 1.0h, 1.0h));
                    half extraNdotL = saturate(dot(stylizedNormalWS, additionalLight.direction) * 0.65h + 0.35h);
                    additionalContribution += baseAlbedo * additionalLight.color * (extraNdotL * additionalLight.distanceAttenuation * additionalLight.shadowAttenuation);
                LIGHT_LOOP_END
                #endif

                half3 indirectAmbient = SampleSH(stylizedNormalWS) * baseAlbedo * _AmbientStrength * ambientOcclusion.indirectAmbientOcclusion;
                half3 finalColor = mainLightContribution + subsurfaceGlow + additionalContribution + indirectAmbient;
                finalColor = MixFog(finalColor, input.fogFactor);
                return half4(finalColor, 1.0h);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }

            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Off

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex FoliageShadowVertex
            #pragma fragment FoliageShadowFragment
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            float3 _LightDirection;
            float3 _LightPosition;

            struct FoliageShadowInput
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct FoliageShadowOutput
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            FoliageShadowOutput FoliageShadowVertex(FoliageShadowInput input)
            {
                FoliageShadowOutput output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                float3 displacedPositionWS = ApplyDeterministicWindDisplacement(input.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(input.normalOS);

                #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                float3 lightDirectionWS = normalize(_LightPosition - displacedPositionWS);
                #else
                float3 lightDirectionWS = _LightDirection;
                #endif

                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(displacedPositionWS, normalWS, lightDirectionWS));
                #if UNITY_REVERSED_Z
                positionCS.z = min(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #else
                positionCS.z = max(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #endif

                output.positionCS = positionCS;
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                return output;
            }

            half4 FoliageShadowFragment(FoliageShadowOutput input) : SV_Target
            {
                half alphaSample = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).a;
                clip(alphaSample - _AlphaCutoff);
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }

            ZWrite On
            ColorMask R
            Cull Off

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex FoliageDepthVertex
            #pragma fragment FoliageDepthFragment
            #pragma multi_compile_instancing

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            struct FoliageDepthInput
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct FoliageDepthOutput
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            FoliageDepthOutput FoliageDepthVertex(FoliageDepthInput input)
            {
                FoliageDepthOutput output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                float3 displacedPositionWS = ApplyDeterministicWindDisplacement(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(displacedPositionWS);
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                return output;
            }

            half4 FoliageDepthFragment(FoliageDepthOutput input) : SV_Target
            {
                half alphaSample = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).a;
                clip(alphaSample - _AlphaCutoff);
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }

            ZWrite On
            Cull Off

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex FoliageDepthNormalsVertex
            #pragma fragment FoliageDepthNormalsFragment
            #pragma multi_compile_instancing

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            struct FoliageDepthNormalsInput
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct FoliageDepthNormalsOutput
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            FoliageDepthNormalsOutput FoliageDepthNormalsVertex(FoliageDepthNormalsInput input)
            {
                FoliageDepthNormalsOutput output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                float3 displacedPositionWS = ApplyDeterministicWindDisplacement(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(displacedPositionWS);
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                return output;
            }

            half4 FoliageDepthNormalsFragment(FoliageDepthNormalsOutput input, half facing : VFACE) : SV_Target
            {
                half alphaSample = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).a;
                clip(alphaSample - _AlphaCutoff);
                half3 normalWS = NormalizeNormalPerPixel(input.normalWS) * (facing >= 0.0h ? 1.0h : -1.0h);
                return half4(normalWS, 0.0h);
            }
            ENDHLSL
        }
    }

    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
