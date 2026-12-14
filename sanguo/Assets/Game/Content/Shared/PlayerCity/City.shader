Shader "Sanguo/Player City"
{
    Properties
    {
        _TeamMask ("Team color", 2D) = "black" {}
        _MainTex ("Art", 2D) = "white" {}
        _Tint ("Tint", Color) = (1,1,1,1)
        _Mode ("Surface", Float) = 0
        _Write ("Depth", Float) = 1
        _Test ("Test", Float) = 4
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Cull Off
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite [_Write]
            ZTest [_Test]
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            TEXTURE2D(_TeamMask);
            CBUFFER_START(UnityPerMaterial)
                float4 _Tint;
                float _Mode;
            CBUFFER_END
            struct Output { float4 pos:SV_POSITION; float2 uv:TEXCOORD0; half4 color:COLOR; float3 local:TEXCOORD1; };
            Output Vert(float3 p:POSITION, float2 uv:TEXCOORD0, half4 color:COLOR)
            {
                Output o;
                o.color = color;
                o.local = p;
                o.pos = TransformObjectToHClip(p);
                // Project all foundation faces from above so the clipped corners also remove the side faces.
                o.uv = _Mode > .5 && _Mode < 1.5 ? p.xz + .5 : uv;
                return o;
            }
            float hash(float2 p)
            {
                float3 f = frac(p.xyx * .1031);
                f += dot(f,f.yzx+33.33);
                return frac((f.x+f.y)*f.z);
            }
            float noise(float2 p)
            {
                float2 i = floor(p), u = smoothstep(0,1,frac(p));
                return lerp(lerp(hash(i),hash(i+float2(1,0)),u.x),
                    lerp(hash(i+float2(0,1)),hash(i+1),u.x),u.y);
            }
            half4 Frag(Output i):SV_Target
            {
                if (_Mode > 4.5)
                {
                    float3 p = i.local;
                    float3 n = abs(normalize(cross(ddx(p), ddy(p))));
                    float row = p.y * 8;
                    float2 uv = float2((p.x + p.z * .65) * 4 + floor(row) * .5, row);
                    if (n.y > .8) uv = float2((p.x - p.z) * 3.2, (p.x + p.z) * 3.2);
                    float2 tile = min(frac(uv), 1 - frac(uv));
                    float mortar = smoothstep(.01,.09,min(tile.x,tile.y));
                    float stone = .78 + .13*mortar + .14*hash(floor(uv)) + .09*(noise(p.xz*70)-.5);
                    float shade = .69 + .28*n.y + .15*n.z;
                    return half4(i.color.rgb * _Tint.rgb * stone * shade,1);
                }
                if (_Mode > 3.5) return half4(i.color.rgb * _Tint.rgb, i.color.a * _Tint.a);
                if (_Mode > 2.5)
                {
                    half4 tower = SAMPLE_TEXTURE2D(_MainTex,sampler_MainTex,i.uv);
                    float r = length(i.uv-.5)*2;
                    float ring = smoothstep(.68,.92,r)*(1-smoothstep(.91,.97,r));
                    float shadow = 1-smoothstep(.15,.31,length((i.uv-float2(.38,.36))*float2(1.65,4.8)));
                    float3 grass = lerp(float3(.42,.86,.05),float3(.06,.035,.008),shadow);
                    float alpha = max(shadow*.52,ring*.62);
                    return half4(lerp(grass,tower.rgb*float3(.22,.68,.46),tower.a),max(alpha,tower.a));
                }
                if (_Mode > 1.5)
                {
                    float edge = max(abs(i.uv.x-.5),abs(i.uv.y-.5));
                    return half4(_Tint.rgb, edge>.475 ? .98 : .34);
                }
                if (_Mode > .5)
                {
                    float2 p = (i.uv-.5)*50;
                    float edge = max(abs(p.y) * 1.1547005, abs(p.x) + abs(p.y) * .5773503);
                    clip(25.01-edge);
                    float fine = noise(p*29)*.06 + noise(p*12)*.04 + noise(p*5)*.14 + noise(p*2)*.15;
                    float grain = fine + noise(p*.62)*.26 + noise(p*.21)*.35;
                    float3 grass = float3(.29,.246,.038);
                    float3 dirt = float3(.58,.325,.09);
                    float wear = 1-smoothstep(2,18,length(p-float2(0,-6)) + 12*(grain-.5));
                    float3 col = lerp(grass,dirt,wear) * (.34+grain*1.26);
                    col += (fine-.19)*.19;
                    return half4(col * (1-.54*smoothstep(20,24,edge)),1);
                }
                half4 art = SAMPLE_TEXTURE2D_BIAS(_MainTex,sampler_MainTex,i.uv,-1.05);
                clip(art.a-.025);
                half mask = SAMPLE_TEXTURE2D(_TeamMask,sampler_MainTex,i.uv).r;
                half team = saturate((mask-.52)*2.1);
                art.rgb *= lerp(half3(1,1,1),half3(.33,1.3,3.3),team);
                return art*_Tint;
            }
            ENDHLSL
        }
    }
}
