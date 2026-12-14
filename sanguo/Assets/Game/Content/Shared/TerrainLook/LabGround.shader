Shader "Sanguo/TerrainLab/Baked"
{
    Properties
    {
        _Map("Land and water", 2D) = "white" {}
        _Shade("Canopy and cliff shadows", 2D) = "black" {}
        _Brush("Brush", 2D) = "gray" {}
        _Canopy("Shadow layers", Vector) = (1,1,0,1)
        _Finish("Detail, shadow, gravel, reserved", Vector) = (.65,.80,.75,0)
        _GravelColor("Gravel", Color) = (.65,.58,.48,1)
        _WorldTile("World tile UV scale and bias", Vector) = (1,1,0,0)
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma target 3.5
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "HillRoad.hlsl"
            TEXTURE2D(_Map); SAMPLER(sampler_Map);
            TEXTURE2D(_Shade); SAMPLER(sampler_Shade);
            TEXTURE2D(_Brush); SAMPLER(sampler_Brush);
            CBUFFER_START(UnityPerMaterial)
                float4 _Canopy, _Finish, _GravelColor, _WorldTile;
            CBUFFER_END
            float4 _PlayerCitySite, _FrontierSite;
            struct V { float4 pos : SV_POSITION; float4 uv : TEXCOORD0; float2 xz : TEXCOORD1; };
            V Vert(float3 vertex : POSITION, float2 uv : TEXCOORD0)
            {
                V o;
                float3 ws = TransformObjectToWorld(vertex);
                float2 road = HillGrade(ws.xz);
                ws.y = lerp(ws.y, road.y * 25.5 - 2, smoothstep(0, .10, road.x));
                o.pos = TransformWorldToHClip(ws);
                o.xz = ws.xz;
                float2 brush = _WorldTile.z > 0 ? o.xz : vertex.xz;
                o.uv = float4(uv*_WorldTile.xy+_WorldTile.zw, mul(float2x2(.088,.054,-.054,.088),brush));
                return o;
            }
            half4 Frag(V i) : SV_Target
            {
                half4 col = SAMPLE_TEXTURE2D(_Map,sampler_Map,i.uv.xy);
                half4 s = SAMPLE_TEXTURE2D(_Shade,sampler_Shade,i.uv.xy);
                // World tiles use the half-texel bias. The lab's B is a third tree layer.
                bool world = _WorldTile.z > 0;
                half snowCover = world ? s.b : 0;
                s.b = world ? 0 : s.b;
                s *= _Canopy;
                half4 detail = SAMPLE_TEXTURE2D(_Brush,sampler_Brush,i.uv.zw);
                half water = saturate(2*col.a-1);
                half gravel = saturate(1-2*col.a)*_Finish.z;
                half canopy = max(s.r,max(s.g,s.b));
                float2 delta = abs(i.xz - _PlayerCitySite.xy);
                half visible = saturate(delta.x+delta.y - _PlayerCitySite.z + 1);
                half4 road = HillSample(i.xz);
                // Fortress clipping removes trees, never the wall contact in Shade A.
                float2 offset = i.xz - _FrontierSite.xy;
                canopy *= lerp(1, smoothstep(0,1.25,length(offset)-_FrontierSite.z),_FrontierSite.w);
                half darkness = max(canopy,s.a)*_Finish.y*visible*(1-smoothstep(.025,.6,road.b));
                half brush = (detail.r-.5) * _Finish.x * lerp(.74,.24,water);
                half3 rgb = col.rgb * (1 + brush * (1-.72*snowCover));
                rgb *= 1 - detail.b*gravel*.88;
                rgb = lerp(rgb,_GravelColor.rgb*(.48+detail.g*1.27),detail.a*gravel);
                rgb *= 1 - darkness * half3(.86,.80,.66);
                half mask = road.r;
                // Let the worn centre continue a little farther than the shoulders.
                // Both ends break into the existing local paint rather than a flat cap.
                half grain = detail.r-.5;
                half wear = saturate(road.a + .54*grain*road.a*(1-road.a)*4);
                half trail = smoothstep(.12,.84,mask + .22*grain - .51*(1-wear))
                    * smoothstep(.015,.98,wear);
                // Carry a narrow trace of loose dirt to the original centreline
                // at junctions even where the broad, compressed track has ended.
                half dust = smoothstep(.32,.94,mask + .28*grain) * (.24 + .24*grain);
                trail += (1-trail) * (1-wear) * dust;
                half snow = world ? snowCover : saturate((min(col.b,col.g)-.35)*2);
                half3 earth = lerp(half3(.395,.217,.099),half3(.51,.425,.34),snow);
                half ruts = smoothstep(.035,.16,abs(mask-.76));
                ruts = lerp(1,ruts,smoothstep(.29,.63,detail.r));
                earth *= (.84 + .13*detail.r + .095*ruts) * (1-.14*detail.a);
                rgb = lerp(rgb,earth,.89*trail);
                return half4(rgb,1);
            }
            ENDHLSL
        }
    }
}
