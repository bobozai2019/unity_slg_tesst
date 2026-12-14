Shader "Sanguo/TerrainLab/Stone"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" }
        Pass
        {
            Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "HillRoad.hlsl"
            float4 _PlayerCitySite, _FrontierSite, _RidgeSite;
            struct V { float4 pos : SV_POSITION; half4 tint : COLOR; float2 xz : TEXCOORD0; };
            V Vert(float3 vertex : POSITION, half4 tint : COLOR)
            {
                V o;
                o.pos = TransformObjectToHClip(vertex);
                o.xz = TransformObjectToWorld(vertex).xz;
                o.tint = tint;
                return o;
            }
            half4 Frag(V i) : SV_Target
            {
                {
                    float2 fortress = i.xz - _FrontierSite.xy;
                    float2 ridge = i.xz - _RidgeSite.xy;
                    clip(min(dot(fortress,fortress)-_FrontierSite.z*_FrontierSite.z,
                             dot(ridge,ridge)-_RidgeSite.z*_RidgeSite.z));
                }
                float2 delta = abs(i.xz - _PlayerCitySite.xy);
                clip(.25 - HillGrade(i.xz).x);
                clip(delta.x + delta.y - _PlayerCitySite.z);
                return half4(i.tint.rgb,1);
            }
            ENDHLSL
        }
    }
}
