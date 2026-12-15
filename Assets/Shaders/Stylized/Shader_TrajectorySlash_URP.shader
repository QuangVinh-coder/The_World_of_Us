Shader "GameProject3D/Stylized/TrajectorySlashURP"
{
    Properties
    {
        [Header(Flow and Dissolve Mask)]
        _FlowMaskMap ("Slash Flow and Dissolve Mask (Linear)", 2D) = "white" {}
        _ScrollSpeed ("UV Scroll Speed XY and Distortion ZW", Vector) = (-1.8, 0.35, 0.9, -0.5)
        _DistortionStrength ("UV Distortion Strength", Range(0.0, 0.45)) = 0.14

        [Header(Stylized Arcane Colors HDR)]
        [HDR] _CoreColor ("Inner Arc Core Color HDR", Color) = (0.35, 1.35, 1.65, 1.0)
        [HDR] _EdgeEmissionColor ("Leading Edge Emission HDR", Color) = (2.4, 2.1, 1.15, 1.0)
        _EdgeEmissionWidth ("Leading Edge Glow Width", Range(0.02, 0.45)) = 0.18

        [Header(Dissolve and Presentation Opacity)]
        _DissolveProgress ("Dissolve Progress", Range(0.0, 1.0)) = 0.15
        _DissolveEdgeSoftness ("Dissolve Edge Softness", Range(0.02, 0.45)) = 0.14
        _TipFocusPower ("Weapon Tip Edge Focus", Range(0.5, 4.0)) = 1.65
        _Opacity ("Master Opacity", Range(0.0, 1.0)) = 0.92
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "TrajectorySlashForward"
            Tags { "LightMode" = "UniversalForward" }

            // ZWrite Off with standard alpha blending preserves clean transparent layering
            // without punching opaque holes in the depth buffer or obscuring the character mesh.
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex TrajectorySlashVertex
            #pragma fragment TrajectorySlashFragment
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            // All material uniforms live in UnityPerMaterial for full URP SRP Batcher compatibility.
            CBUFFER_START(UnityPerMaterial)
                float4 _FlowMaskMap_ST;
                float4 _ScrollSpeed;
                half4 _CoreColor;
                half4 _EdgeEmissionColor;
                half _DistortionStrength;
                half _EdgeEmissionWidth;
                half _DissolveProgress;
                half _DissolveEdgeSoftness;
                half _TipFocusPower;
                half _Opacity;
            CBUFFER_END

            TEXTURE2D(_FlowMaskMap);
            SAMPLER(sampler_FlowMaskMap);

            struct SlashVertexInput
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct SlashVertexOutput
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
                half fogFactor : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            SlashVertexOutput TrajectorySlashVertex(SlashVertexInput input)
            {
                SlashVertexOutput output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                VertexPositionInputs positionInputs = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = positionInputs.positionCS;
                output.uv = TRANSFORM_TEX(input.uv, _FlowMaskMap);
                output.color = input.color;
                output.fogFactor = ComputeFogFactor(positionInputs.positionCS.z);
                return output;
            }

            half4 TrajectorySlashFragment(SlashVertexOutput input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                // UV.x runs from tail (0) to leading weapon edge (1); UV.y runs from weapon base (0) to weapon tip (1).
                float2 baseUv = input.uv;

                // Sample scrolling distortion field from the green and blue channels of the procedural flow mask.
                float2 distortionUv = baseUv * float2(1.5, 1.2) + _ScrollSpeed.zw * _Time.y;
                half4 distortionSample = SAMPLE_TEXTURE2D(_FlowMaskMap, sampler_FlowMaskMap, distortionUv);
                float2 uvOffset = (distortionSample.gb * 2.0h - 1.0h) * _DistortionStrength;

                // Sample main energy streaks scrolling along the weapon sweep direction.
                float2 flowUv = baseUv + float2(_ScrollSpeed.x, _ScrollSpeed.y) * _Time.y + uvOffset;
                half4 flowMaskSample = SAMPLE_TEXTURE2D(_FlowMaskMap, sampler_FlowMaskMap, flowUv);

                // Shape the arc so the outer tip sweeps sharply while the trailing tail tapers smoothly.
                half radialTipMask = pow(saturate(baseUv.y), _TipFocusPower) * smoothstep(1.0h, 0.88h, baseUv.y);
                half trailLengthFade = smoothstep(0.0h, 0.25h, baseUv.x) * smoothstep(1.0h, 0.92h, baseUv.x);
                half rawShapeMask = saturate(radialTipMask * trailLengthFade * lerp(0.55h, 1.35h, flowMaskSample.r));

                // Soft dissolve threshold driven deterministically by CombatPresentationController during Recovery/Interrupt.
                half dissolveField = rawShapeMask * 0.65h + flowMaskSample.r * 0.35h;
                half dissolveAlpha = smoothstep(
                    _DissolveProgress,
                    _DissolveProgress + max(_DissolveEdgeSoftness, 0.02h),
                    dissolveField);

                // Highlight the outer weapon-tip edge and dissolve border with HDR emission for subtle URP Bloom.
                half tipEdgeBand = smoothstep(1.0h - _EdgeEmissionWidth, 0.94h, baseUv.y) * smoothstep(1.0h, 0.95h, baseUv.y);
                half dissolveEdgeBand = smoothstep(_DissolveProgress, _DissolveProgress + _EdgeEmissionWidth, dissolveField)
                    * (1.0h - smoothstep(_DissolveProgress + _EdgeEmissionWidth, _DissolveProgress + _EdgeEmissionWidth * 2.0h, dissolveField));
                half edgeHighlightFactor = saturate(tipEdgeBand * 1.15h + dissolveEdgeBand * 0.85h + smoothstep(0.72h, 0.96h, baseUv.x) * 0.45h);

                half3 finalColor = lerp(_CoreColor.rgb, _EdgeEmissionColor.rgb, edgeHighlightFactor) * input.color.rgb;
                half finalAlpha = saturate(dissolveAlpha * rawShapeMask * 1.65h * _Opacity * input.color.a);

                finalColor = MixFog(finalColor, input.fogFactor);
                return half4(finalColor, finalAlpha);
            }
            ENDHLSL
        }
    }

    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
