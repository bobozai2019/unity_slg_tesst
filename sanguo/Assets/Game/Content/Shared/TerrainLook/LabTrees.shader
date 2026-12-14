Shader "Sanguo/TerrainLab/Trees"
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
            float4 _PlayerCitySite, _FrontierSite, _RidgeSite, _RidgeApron;
            struct V
            {
                float4 pos : SV_POSITION;
                float3 local : TEXCOORD0;
                half4 tint : COLOR;
            };
            V Vert(float3 vertex : POSITION, half4 tint : COLOR)
            {
                V o;
                o.local = TransformObjectToWorld(vertex);
                // A=0 is reserved for groves whose whole placement was checked
                // against baked grade lines. Legacy groves still use the map.
                if (tint.a > 0) o.local = HillVegetation(o.local);
                // Preserve buried stem vertices and taper both LODs at the same world-space entrance.
                float2 offset = o.local.xz - _RidgeApron.xz;
                float d2 = dot(offset, offset);
                float r2 = _RidgeApron.w * _RidgeApron.w;
                UNITY_BRANCH
                if (d2 < r2)
                {
                    float weight = 1 - smoothstep(.5625 * r2, r2, d2);
                    float h = max(o.local.y - _RidgeApron.y, 0);
                    o.local.xz -= offset * (.46 * weight * saturate(h));
                    o.local.y -= h * (.74 * weight);
                }
                o.pos = TransformWorldToHClip(o.local);
                o.tint = tint;
                return o;
            }
            half4 Frag(V i) : SV_Target
            {
                // Keep hard planar lighting even though adjacent triangles share vertices.
                float3 n = normalize(cross(ddy(i.local), ddx(i.local)));
                {
                    float2 fortress = i.local.xz - _FrontierSite.xy;
                    float2 ridge = i.local.xz - _RidgeSite.xy;
                    clip(min(dot(fortress,fortress)-_FrontierSite.z*_FrontierSite.z,
                             dot(ridge,ridge)-_RidgeSite.z*_RidgeSite.z));
                }
                float2 delta = abs(i.local.xz - _PlayerCitySite.xy);
                if (i.tint.a > 0) clip(.25 - HillGrade(i.local.xz).x);
                clip(delta.x + delta.y - _PlayerCitySite.z);
                n *= dot(n,GetWorldSpaceViewDir(i.local)) >= 0 ? 1 : -1;
                half light = .64 + .57*saturate(dot(n, float3(.56,.77,.30)));
                return half4(i.tint.rgb * light, 1);
            }
            ENDHLSL
        }
    }
}
