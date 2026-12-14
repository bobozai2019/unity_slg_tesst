Shader "Sanguo/Local Battle"
{
    Properties { _MainTex ("Atlas", 2D) = "white" {} }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="AlphaTest" }
        Pass
        {
            Cull Off
            ZWrite On
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            UNITY_INSTANCING_BUFFER_START(Data)
                UNITY_DEFINE_INSTANCED_PROP(float4, _Frame)
                UNITY_DEFINE_INSTANCED_PROP(float4, _Team)
            UNITY_INSTANCING_BUFFER_END(Data)
            struct Input
            {
                float3 p:POSITION;
                float2 uv:TEXCOORD0;
                half4 tint:COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Output { float4 pos:SV_POSITION; float2 uv:TEXCOORD0; half4 tint:COLOR; };
            Output Vert(Input i)
            {
                UNITY_SETUP_INSTANCE_ID(i);
                Output o;
                o.pos = TransformObjectToHClip(i.p);
                #ifdef UNITY_INSTANCING_ENABLED
                    float4 rect = UNITY_ACCESS_INSTANCED_PROP(Data, _Frame);
                    o.uv = rect.xy + rect.zw * i.uv;
                    o.tint = UNITY_ACCESS_INSTANCED_PROP(Data, _Team);
                #else
                    o.uv = i.uv;
                    o.tint = i.tint;
                #endif
                return o;
            }
            half4 Frag(Output i):SV_Target
            {
                if (i.uv.x < 0) return half4(i.tint.rgb,1);
                half4 pixel = SAMPLE_TEXTURE2D(_MainTex,sampler_MainTex,i.uv);
                clip(pixel.a * i.tint.a - .33);
                return half4(lerp(pixel.rgb, i.tint.rgb * (.48 + pixel.g), .46), 1);
            }
            ENDHLSL
        }
    }
}
