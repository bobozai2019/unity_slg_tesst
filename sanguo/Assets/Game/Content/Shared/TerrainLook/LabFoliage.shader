Shader "Sanguo/TerrainLab/Cutout"
{
    Properties { _Atlas("Vegetation", 2D) = "white" {} }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="TransparentCutout" "Queue"="AlphaTest" }
        Pass
        {
            Cull Off
            ZWrite On
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "HillRoad.hlsl"
            TEXTURE2D(_Atlas); SAMPLER(sampler_Atlas);
            float4 _PlayerCitySite, _FrontierSite, _RidgeSite;
            struct V { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; half4 tint : COLOR; float2 xz : TEXCOORD1; };
            V Vert(float3 vertex : POSITION, float2 uv : TEXCOORD0, half4 tint : COLOR)
            {
                V o;
                float3 ws = HillVegetation(TransformObjectToWorld(vertex));
                o.pos = TransformWorldToHClip(ws);
                o.xz = ws.xz;
                o.tint = tint;
                o.uv = uv;
                return o;
            }
            // Plant builds vertical cards. Their entire XZ extent varies linearly
            // with atlas U, even after HillVegetation changes the vertex height.
            float RidgeClearance(float2 xz, float u)
            {
                float2 p = xz - _RidgeSite.xy;
                float radius = _RidgeSite.z;
                float2 du = float2(ddx(u), ddy(u));
                float2 dx = ddx(p), dy = ddy(p);
                // Evaluate derivatives before divergence. The widest current card
                // is 1.37 * 1.46 * 1.6 < 3.21 units, including wet-bank grass.
                UNITY_BRANCH
                if (radius <= 0 || dot(p, p) > (radius + 4) * (radius + 4))
                    return 1;

                // Atlas cells are 256px with 6px gutters on both sides.
                float2 perU = (dx * du.x + dy * du.y) / max(dot(du, du), 1e-12);
                float2 left = p - perU * ((frac(u * 4) * 256 - 6) / 1024);
                float2 span = perU * (244.0 / 1024.0);
                float t = saturate(-dot(left, span) / max(dot(span, span), 1e-8));
                float2 nearest = left + span * t;
                return dot(nearest, nearest) - radius * radius;
            }
            half4 Frag(V i) : SV_Target
            {
                half4 col = SAMPLE_TEXTURE2D(_Atlas,sampler_Atlas,i.uv);
                {
                    float2 fortress = i.xz - _FrontierSite.xy;
                    clip(min(dot(fortress,fortress)-_FrontierSite.z*_FrontierSite.z,
                             RidgeClearance(i.xz, i.uv.x)));
                }
                float2 delta = abs(i.xz - _PlayerCitySite.xy);
                clip(.25 - HillGrade(i.xz).x);
                clip(min(col.a - .41,delta.x + delta.y - _PlayerCitySite.z));
                return half4(col.rgb * i.tint.rgb * 1.22,1);
            }
            ENDHLSL
        }
    }
}
