Shader "GameProject3D/Stylized/StylizedSurfaceURP"
{
    Properties
    {
        [Header(Base Surface Textures)]
        [MainTexture] _BaseMap ("Base Color Map (sRGB)", 2D) = "white" {}
        [MainColor] _BaseColor ("Base Color Tint", Color) = (1.0, 1.0, 1.0, 1.0)
        [Normal] _BumpMap ("Normal Map (OpenGL Plus Y Linear)", 2D) = "bump" {}
        _BumpScale ("Normal Strength", Range(0.0, 2.0)) = 1.0

        [Header(Packed Mask R Metallic G Occlusion B DetailRim A Smoothness)]
        _PackedMaskMap ("Packed Mask Map (Linear)", 2D) = "white" {}
        _MetallicScale ("Metallic Multiplier", Range(0.0, 1.0)) = 1.0
        _SmoothnessScale ("Smoothness Multiplier", Range(0.0, 1.0)) = 1.0
        _OcclusionStrength ("Ambient Occlusion Strength", Range(0.0, 1.0)) = 0.85

        [Header(Stylized Lighting Ramp)]
        _RampThreshold ("Diffuse Ramp Threshold", Range(-0.5, 0.8)) = 0.12
        _RampSmoothness ("Diffuse Ramp Softness", Range(0.02, 0.5)) = 0.18
        _ShadowTintColor ("Stylized Shadow Tint", Color) = (0.36, 0.42, 0.58, 1.0)
        _AmbientStrength ("Ambient Hemisphere Strength", Range(0.0, 2.0)) = 0.9

        [Header(Stylized Specular and Fresnel Rim)]
        _SpecularColor ("Specular Highlight Color", Color) = (1.0, 0.96, 0.88, 1.0)
        _SpecularThreshold ("Specular Cutoff Threshold", Range(0.2, 0.99)) = 0.82
        _SpecularSmoothness ("Specular Edge Softness", Range(0.01, 0.35)) = 0.08
        _SpecularStrength ("Specular Intensity", Range(0.0, 2.0)) = 0.45
        _RimColor ("Fresnel Rim Color", Color) = (0.95, 0.92, 0.82, 1.0)
        _RimPower ("Fresnel Rim Exponent", Range(0.5, 8.0)) = 3.2
        _RimStrength ("Fresnel Rim Intensity", Range(0.0, 2.0)) = 0.35

        [Header(Optional HDR Emission)]
        _EmissionMap ("Emission Map (sRGB)", 2D) = "black" {}
        [HDR] _EmissionColor ("Emission Color HDR", Color) = (0.0, 0.0, 0.0, 1.0)
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "Queue" = "Geometry"
            "RenderPipeline" = "UniversalPipeline"
            "UniversalMaterialType" = "Lit"
            "IgnoreProjector" = "True"
        }

        // Keeping the exact UnityPerMaterial constant buffer layout inside HLSLINCLUDE
        // guarantees every pass in this shader declares identical per-material uniforms,
        // which is mandatory for Unity URP SRP Batcher compatibility.
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            half4 _BaseColor;
            half4 _ShadowTintColor;
            half4 _SpecularColor;
            half4 _RimColor;
            half4 _EmissionColor;
            half _BumpScale;
            half _MetallicScale;
            half _SmoothnessScale;
            half _OcclusionStrength;
            half _RampThreshold;
            half _RampSmoothness;
            half _AmbientStrength;
            half _SpecularThreshold;
            half _SpecularSmoothness;
            half _SpecularStrength;
            half _RimPower;
            half _RimStrength;
        CBUFFER_END
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            Cull Back
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex StylizedSurfaceVertex
            #pragma fragment StylizedSurfaceFragment

            // URP 17.0.4 Forward+ and shadow/SSAO multi-compile keywords matching PC_RPAsset.
            // Omitting _FORWARD_PLUS breaks clustered additional lights in Forward+ rendering mode.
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
            TEXTURE2D(_BumpMap);
            SAMPLER(sampler_BumpMap);
            TEXTURE2D(_PackedMaskMap);
            SAMPLER(sampler_PackedMaskMap);
            TEXTURE2D(_EmissionMap);
            SAMPLER(sampler_EmissionMap);

            struct SurfaceVertexInput
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 tangentOS : TANGENT;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct SurfaceVertexOutput
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                half3 normalWS : TEXCOORD2;
                half4 tangentWS : TEXCOORD3;
                half fogFactor : TEXCOORD4;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            SurfaceVertexOutput StylizedSurfaceVertex(SurfaceVertexInput input)
            {
                SurfaceVertexOutput output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                VertexPositionInputs positionInputs = GetVertexPositionInputs(input.positionOS.xyz);
                VertexNormalInputs normalInputs = GetVertexNormalInputs(input.normalOS, input.tangentOS);

                output.positionCS = positionInputs.positionCS;
                output.positionWS = positionInputs.positionWS;
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                output.normalWS = normalInputs.normalWS;
                output.tangentWS = half4(normalInputs.tangentWS, input.tangentOS.w * GetOddNegativeScale());
                output.fogFactor = ComputeFogFactor(positionInputs.positionCS.z);
                return output;
            }

            // Evaluates a stylized soft-stepped diffuse ramp plus stylized Blinn-Phong specular highlight.
            // Using smoothstep around _RampThreshold preserves crisp anime-inspired form readability
            // without harsh pixel-aliased hard steps.
            half3 EvaluateStylizedDirectLight(
                Light lightData,
                half3 normalWS,
                half3 viewDirectionWS,
                half3 baseAlbedo,
                half metallic,
                half smoothness,
                bool isMainLight)
            {
                half normalDotLight = dot(normalWS, lightData.direction);
                half shadowTerm = lightData.shadowAttenuation * lightData.distanceAttenuation;

                // Soft-stepped stylized diffuse terminator.
                half halfSmoothness = max(_RampSmoothness * 0.5h, 0.005h);
                half diffuseRamp = smoothstep(_RampThreshold - halfSmoothness, _RampThreshold + halfSmoothness, normalDotLight);
                half litFactor = diffuseRamp * saturate(shadowTerm);

                // Main light blends between cool/warm stylized shadow tint and full sunlit radiance;
                // additional point/spot lights only add positive illumination so dark rooms stay accurate.
                half3 diffuseRadiance = isMainLight
                    ? lerp(_ShadowTintColor.rgb, half3(1.0h, 1.0h, 1.0h), litFactor) * lightData.color
                    : (litFactor * lightData.color);

                // Stylized specular lobe shaped by smoothness and metallic response.
                half3 halfVector = SafeNormalize(lightData.direction + viewDirectionWS);
                half normalDotHalf = saturate(dot(normalWS, halfVector));
                half specularExponent = lerp(8.0h, 96.0h, smoothness);
                half specularRaw = pow(normalDotHalf, specularExponent);
                half specularMask = smoothstep(
                    _SpecularThreshold - _SpecularSmoothness,
                    _SpecularThreshold + _SpecularSmoothness,
                    specularRaw);
                half3 specularTint = lerp(_SpecularColor.rgb, baseAlbedo, metallic * 0.75h);
                half specularWeight = _SpecularStrength * lerp(0.25h, 1.15h, smoothness) * litFactor;
                half3 specularContribution = specularTint * specularMask * specularWeight * lightData.color;

                // Dielectrics retain full diffuse color; metals shift energy toward specular reflectance.
                half3 diffuseAlbedo = baseAlbedo * (1.0h - metallic * 0.65h);
                return diffuseAlbedo * diffuseRadiance + specularContribution;
            }

            half4 StylizedSurfaceFragment(SurfaceVertexOutput input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                // Sample sRGB base color and linear packed surface data per Contracts/asset_contract.json:
                // R = Metallic, G = Ambient Occlusion, B = Detail/Rim Mask, A = Smoothness.
                half4 baseSample = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv);
                half3 baseAlbedo = baseSample.rgb * _BaseColor.rgb;
                half4 packedMask = SAMPLE_TEXTURE2D(_PackedMaskMap, sampler_PackedMaskMap, input.uv);

                half metallic = saturate(packedMask.r * _MetallicScale);
                half textureOcclusion = lerp(1.0h, packedMask.g, _OcclusionStrength);
                half detailRimMask = packedMask.b;
                half smoothness = saturate(packedMask.a * _SmoothnessScale);

                // Unpack OpenGL +Y tangent-space normal map into world space.
                half3 tangentNormal = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, input.uv), _BumpScale);
                half3 normalizedNormalWS = SafeNormalize(input.normalWS);
                half3 normalizedTangentWS = SafeNormalize(input.tangentWS.xyz);
                half3 bitangentWS = cross(normalizedNormalWS, normalizedTangentWS) * input.tangentWS.w;
                half3x3 tangentToWorld = half3x3(normalizedTangentWS, bitangentWS, normalizedNormalWS);
                half3 normalWS = SafeNormalize(mul(tangentNormal, tangentToWorld));

                half3 viewDirectionWS = SafeNormalize(GetWorldSpaceViewDir(input.positionWS));

                // Populate URP InputData required by URP 17.0.4 Forward+ ClusterInit and SSAO.
                InputData inputData = (InputData)0;
                inputData.positionWS = input.positionWS;
                inputData.normalWS = normalWS;
                inputData.viewDirectionWS = viewDirectionWS;
                inputData.shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);

                // Sample screen-space ambient occlusion when enabled on PC_Renderer.asset.
                AmbientOcclusionFactor ambientOcclusion = GetScreenSpaceAmbientOcclusion(inputData.normalizedScreenSpaceUV);
                half combinedOcclusion = textureOcclusion * ambientOcclusion.indirectAmbientOcclusion;

                // Evaluate main directional sun light.
                Light mainLight = GetMainLight(inputData.shadowCoord, inputData.positionWS, half4(1.0h, 1.0h, 1.0h, 1.0h));
                mainLight.color *= ambientOcclusion.directAmbientOcclusion;
                half3 totalDirectLight = EvaluateStylizedDirectLight(mainLight, normalWS, viewDirectionWS, baseAlbedo, metallic, smoothness, true);

                // Evaluate URP 17.0.4 Forward+ clustered additional lights (e.g., courtyard lantern point light).
                #if defined(_ADDITIONAL_LIGHTS)
                uint additionalLightCount = GetAdditionalLightsCount();
                #if USE_FORWARD_PLUS
                for (uint directionalIndex = 0u; directionalIndex < min(URP_FP_DIRECTIONAL_LIGHTS_COUNT, MAX_VISIBLE_LIGHTS); ++directionalIndex)
                {
                    Light extraDirectional = GetAdditionalLight(directionalIndex, inputData.positionWS, half4(1.0h, 1.0h, 1.0h, 1.0h));
                    totalDirectLight += EvaluateStylizedDirectLight(extraDirectional, normalWS, viewDirectionWS, baseAlbedo, metallic, smoothness, false);
                }
                #endif
                LIGHT_LOOP_BEGIN(additionalLightCount)
                    Light additionalLight = GetAdditionalLight(lightIndex, inputData.positionWS, half4(1.0h, 1.0h, 1.0h, 1.0h));
                    totalDirectLight += EvaluateStylizedDirectLight(additionalLight, normalWS, viewDirectionWS, baseAlbedo, metallic, smoothness, false);
                LIGHT_LOOP_END
                #endif

                // Indirect ambient hemisphere lighting prevents dark crushed shadows in stylized sunlit scenes.
                half3 indirectAmbient = SampleSH(normalWS) * baseAlbedo * _AmbientStrength * combinedOcclusion;

                // Sun-aligned Fresnel rim light enhances 3rd-person character and prop silhouette separation.
                half fresnelBase = pow(saturate(1.0h - saturate(dot(normalWS, viewDirectionWS))), _RimPower);
                half sunRimAlignment = saturate(dot(normalWS, mainLight.direction) * 0.5h + 0.5h);
                half3 rimLighting = _RimColor.rgb * fresnelBase * sunRimAlignment * _RimStrength * lerp(0.5h, 1.0h, detailRimMask) * mainLight.color;

                // Optional HDR emission for arcane crystals, staff core, and courtyard lantern glass.
                half3 emissionSample = SAMPLE_TEXTURE2D(_EmissionMap, sampler_EmissionMap, input.uv).rgb;
                half3 emissionContribution = emissionSample * _EmissionColor.rgb;

                half3 finalColor = totalDirectLight + indirectAmbient + rimLighting + emissionContribution;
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
            Cull Back

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex ShadowCasterVertex
            #pragma fragment ShadowCasterFragment
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            // Unity assigns these globals during directional and punctual shadow map passes.
            float3 _LightDirection;
            float3 _LightPosition;

            struct ShadowVertexInput
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct ShadowVertexOutput
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            ShadowVertexOutput ShadowCasterVertex(ShadowVertexInput input)
            {
                ShadowVertexOutput output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(input.normalOS);

                #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                float3 lightDirectionWS = normalize(_LightPosition - positionWS);
                #else
                float3 lightDirectionWS = _LightDirection;
                #endif

                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirectionWS));
                #if UNITY_REVERSED_Z
                positionCS.z = min(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #else
                positionCS.z = max(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #endif

                output.positionCS = positionCS;
                return output;
            }

            half4 ShadowCasterFragment(ShadowVertexOutput input) : SV_Target
            {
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
            Cull Back

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex DepthOnlyVertex
            #pragma fragment DepthOnlyFragment
            #pragma multi_compile_instancing

            struct DepthVertexInput { float4 positionOS : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct DepthVertexOutput { float4 positionCS : SV_POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID UNITY_VERTEX_OUTPUT_STEREO };

            DepthVertexOutput DepthOnlyVertex(DepthVertexInput input)
            {
                DepthVertexOutput output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                return output;
            }

            half4 DepthOnlyFragment(DepthVertexOutput input) : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }

            ZWrite On
            Cull Back

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex DepthNormalsVertex
            #pragma fragment DepthNormalsFragment
            #pragma multi_compile_instancing

            struct DepthNormalsInput
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct DepthNormalsOutput
            {
                float4 positionCS : SV_POSITION;
                half3 normalWS : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            DepthNormalsOutput DepthNormalsVertex(DepthNormalsInput input)
            {
                DepthNormalsOutput output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                return output;
            }

            // Outputs world-space normal required by Unity 6 URP RenderGraph SSAO (DepthNormals source).
            half4 DepthNormalsFragment(DepthNormalsOutput input) : SV_Target
            {
                half3 normalWS = NormalizeNormalPerPixel(input.normalWS);
                return half4(normalWS, 0.0h);
            }
            ENDHLSL
        }
    }

    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
