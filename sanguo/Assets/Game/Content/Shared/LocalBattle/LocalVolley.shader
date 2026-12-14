Shader "Sanguo/Local Volley"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent+10" "RenderType"="Transparent" }
        Pass
        {
            Cull Off
            ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float4 _VolleyClock; // tick, duration, curvature, world units per screen pixel
            CBUFFER_END
            struct Input
            {
                float3 origin : POSITION;
                float4 target : TEXCOORD0; // world position, launch tick
                float4 ribbon : TEXCOORD1; // signed opacity, progress or dust UV, delay, signed lift
            };
            struct Output
            {
                float4 position : SV_POSITION;
                float4 uv : TEXCOORD0;
                half4 tint : COLOR;
            };
            Output Vert(Input i)
            {
                Output o;
                float age = _VolleyClock.x - i.target.w;
                float duration = _VolleyClock.y;
                float pixel = _VolleyClock.w;
                float farView = smoothstep(22, 65, pixel * _ScreenParams.y * .5);
                float3 a = TransformWorldToView(i.origin);
                float3 b = TransformWorldToView(i.target.xyz);
                float3 p;
                float edge = sign(i.ribbon.x);
                if (i.ribbon.y > 1.5)
                {
                    // A single soft patch of grit per squad, never a pulse on every arrow.
                    float dust = (age - duration - i.ribbon.z) / 3.3;
                    float v = saturate(dust);
                    float2 uv = float2(edge, i.ribbon.y - 3);
                    float radius = max(.39, pixel * 2.6) * lerp(.52,1,v);
                    p = b;
                    p.xy += (uv * float2(1,.63) + float2(.1,v*.46-.18)) * radius;
                    o.uv = float4(uv, 1, v);
                    o.tint = half4(.62,.48,.29, smoothstep(0,.14,v) * (1-v) * lerp(.7,.42,farView));
                }
                else
                {
                    float delay = i.ribbon.z;
                    float arrival = (delay - 1.6 * min(1, duration/7)) * .44;
                    float t = saturate((age - delay) / (duration + arrival - delay));
                    float3 delta = b - a;
                    float d2 = max(.00001, dot(delta.xy,delta.xy));
                    // Elevation is always world up. Limit only the lift when it projects along
                    // the shot: the projected derivative retains at least 32% forward motion.
                    float3 vertical = mul((float3x3)UNITY_MATRIX_V, float3(0,1,0));
                    float lift = min(6, length(delta) * .235 * _VolleyClock.z * abs(i.ribbon.w));
                    lift = min(lift, .17 * d2 / max(.00001, abs(dot(vertical.xy,delta.xy))));
                    float3 peak = vertical * lift;
                    float2 velocity = delta.xy + peak.xy * (4 - 8*t);
                    float span = min(t,lerp(.12,.15,farView));
                    float2 tailVelocity = velocity + 8 * span * peak.xy;
                    float maxSpeed2 = max(dot(velocity,velocity),dot(tailVelocity,tailVelocity));
                    float trail = min(span,24 * pixel * rsqrt(max(.00001,maxSpeed2)));
                    float u = i.ribbon.y;
                    float k = lerp(max(0,t-trail),t,u);
                    p = a + delta * k + peak * (4*k*(1-k));
                    float2 tangent = delta.xy + peak.xy * (4 - 8*k);
                    float2 normal = float2(tangent.y,-tangent.x) * rsqrt(max(.00001,dot(tangent,tangent)));
                    float width = max(.028, pixel * lerp(1.48,1.12,farView));
                    p.xy += normal * edge * width;
                    float visible = smoothstep(0,.06,t) * (1-smoothstep(.95,1,t));
                    half3 tint = i.ribbon.w > 0 ? half3(1,.74,.41) : half3(.54,.79,1);
                    o.tint = half4(tint, visible * abs(i.ribbon.x) * lerp(.96,.86,farView));
                    o.uv = float4(edge,u,0,0);
                }
                p.z += .95;
                o.position = mul(UNITY_MATRIX_P,float4(p,1));
                return o;
            }

            half4 Frag(Output i) : SV_Target
            {
                if (i.uv.z > .5)
                {
                    half2 v = i.uv.xy;
                    half cloud = 1 - smoothstep(.08,.86,length(v));
                    half a = length(v - half2(-.58,.22) * (1+i.uv.w*.5));
                    half b = length(v - half2(.51,.5) * (1+i.uv.w*.5));
                    half grit = 1 - smoothstep(.035,.16,min(a,b));
                    return half4(lerp(i.tint.rgb,half3(.9,.77,.53),grit), max(cloud,grit) * i.tint.a);
                }
                // A pointed leading edge and a fading, narrow tail. No luminous head sprite.
                half u = i.uv.y;
                half taper = (.29 + .71*u) * (1 - smoothstep(.79,1,u));
                half edge = 1 - smoothstep(max(0,taper-.56),taper+.08,abs(i.uv.x));
                half3 color = lerp(i.tint.rgb,half3(1,.98,.91),.45*u);
                return half4(color,edge * smoothstep(0,.57,u) * i.tint.a);
            }
            ENDHLSL
        }
    }
}
