Shader "VerticalSlice/ArcaneVFX"
{
    Properties
    {
        [HDR] _Radiance ("Radiance", Color) = (0.4,2,2,1)
        _FlowSpeed ("Flow Speed", Float) = 1.6
        _Dissolve ("Dissolve", Range(0,1)) = 0
        _Ribbon ("Ribbon Coordinates", Float) = 0
        _Ring ("Ring Profile", Float) = 0
        [HideInInspector] _MeasureCoverage ("Coverage Probe", Float) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent+20" "RenderType"="Transparent" }
        Pass
        {
            Name "ArcaneFlow"
            Tags { "LightMode"="SRPDefaultUnlit" }
            Cull Off
            Blend SrcAlpha One
            ZWrite Off
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex EffectVertex
            #pragma fragment EffectColor
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _Radiance;
                float _FlowSpeed;
                half _Dissolve;
                half _Ribbon;
                half _Ring;
                half _MeasureCoverage;
            CBUFFER_END
            struct EffectData
            {
                float4 position : POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
            };
            struct FlowData
            {
                float4 position : SV_POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
            };
            FlowData EffectVertex(EffectData input)
            {
                FlowData output;
                output.position = TransformObjectToHClip(input.position.xyz);
                output.uv = input.uv;
                output.color = input.color;
                return output;
            }
            half4 EffectColor(FlowData input) : SV_Target
            {
                float2 centered = input.uv * 2.0 - 1.0;
                float phase = input.uv.x * 17.0 - _Time.y * _FlowSpeed;
                float distortion = sin(phase + centered.y * 3.0) * 0.065;
                float radius = length(centered);
                float distanceToCore = lerp(radius, abs(radius - 0.74) * 6.0, _Ring);
                distanceToCore = lerp(distanceToCore, abs(centered.y + distortion), _Ribbon);
                // Taper before billboard edges so additive particles never expose a quad.
                float outline = 1.0 - smoothstep(0.8, 1.0, lerp(radius, abs(centered.y), _Ribbon));
                float field = saturate(1.0 - distanceToCore + distortion);
                float erosion = max(_Dissolve, 1.0 - input.color.a);
                float alpha = smoothstep(erosion, erosion + 0.18, field) * field * outline;
                // The isolated floating point probe adds one for each shaded
                // fragment, including transparent edges that still cost GPU time.
                if (_MeasureCoverage > 0)
                    return half4(1, 1, 1, 1);
                float edge = 1.0 - smoothstep(0.0, 0.22, abs(field - erosion - 0.16));
                half3 color = _Radiance.rgb * input.color.rgb * (0.7 + edge + field * field);
                return half4(color, alpha * input.color.a * _Radiance.a);
            }
            ENDHLSL
        }
    }
}
