Shader "Sanguo/AutumnFoothills/Ground"
{
    Properties
    {
        _Control("Grass / Road / Rock / Shadow", 2D) = "black" {}
        _PaintedDetail("Painted surface detail", 2D) = "gray" {}
        _Dressing("Scree / leaf litter / pebble faces / pebble shadows", 2D) = "black" {}
        _PaintedStrength("Painted surface strength", Range(0,1)) = 0
        _Dry("Dry grass", Color) = (.75,.64,.43,1)
        _Grass("Olive grass", Color) = (.52,.55,.35,1)
        _Road("Packed earth", Color) = (.84,.70,.47,1)
        _Rock("Sandstone", Color) = (.62,.47,.35,1)
        _Water("Creek", Color) = (.37,.54,.49,1)
        _CreekAxis("Creek center, bends and frequency", Vector) = (43,8,.065,2.5)
        _CreekSmallFrequency("Creek minor frequency", Float) = .14
        _UseVertexColor("Use vertex color", Float) = 0
        _SnowBiome("Snow ground and cool shade", Float) = 0
        _ReferenceGround("Reference biome finish", Float) = 0
        _WaterLayout("Water layout", Float) = 0
        _BiomeOrigin("Biome world offset XZ", Vector) = (0,0,0,0)
        _MergedWorld("Merged terrain transition", Float) = 0
        [HideInInspector] _WorldDry0("World Dry 0", Vector) = (0,0,0,0)
        [HideInInspector] _WorldDry1("World Dry 1", Vector) = (0,0,0,0)
        [HideInInspector] _WorldDry2("World Dry 2", Vector) = (0,0,0,0)
        [HideInInspector] _WorldDry3("World Dry 3", Vector) = (0,0,0,0)
        [HideInInspector] _WorldGrass0("World Grass 0", Vector) = (0,0,0,0)
        [HideInInspector] _WorldGrass1("World Grass 1", Vector) = (0,0,0,0)
        [HideInInspector] _WorldGrass2("World Grass 2", Vector) = (0,0,0,0)
        [HideInInspector] _WorldGrass3("World Grass 3", Vector) = (0,0,0,0)
        [HideInInspector] _WorldRoad0("World Road 0", Vector) = (0,0,0,0)
        [HideInInspector] _WorldRoad1("World Road 1", Vector) = (0,0,0,0)
        [HideInInspector] _WorldRoad2("World Road 2", Vector) = (0,0,0,0)
        [HideInInspector] _WorldRoad3("World Road 3", Vector) = (0,0,0,0)
        [HideInInspector] _WorldRock0("World Rock 0", Vector) = (0,0,0,0)
        [HideInInspector] _WorldRock1("World Rock 1", Vector) = (0,0,0,0)
        [HideInInspector] _WorldRock2("World Rock 2", Vector) = (0,0,0,0)
        [HideInInspector] _WorldRock3("World Rock 3", Vector) = (0,0,0,0)
        [HideInInspector] _WorldWater0("World Water 0", Vector) = (0,0,0,0)
        [HideInInspector] _WorldWater1("World Water 1", Vector) = (0,0,0,0)
        [HideInInspector] _WorldWater2("World Water 2", Vector) = (0,0,0,0)
        [HideInInspector] _WorldWater3("World Water 3", Vector) = (0,0,0,0)
        [HideInInspector] _WorldPaintStrength("World brush strengths", Vector) = (0,0,0,0)
        _RiceWidth("Wetland main width", Vector) = (5.3,1.05,.13,.4)
        _RiverBranch("Wetland branch parameters", Vector) = (36,.054,4.65,.85)
        _OasisPool("Oasis center and radii", Vector) = (-19,-9,7.6,8.2)
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Tags { "LightMode"="SRPDefaultUnlit" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            TEXTURE2D(_Control); SAMPLER(sampler_Control);
            TEXTURE2D(_PaintedDetail); SAMPLER(sampler_PaintedDetail);
            TEXTURE2D(_Dressing); SAMPLER(sampler_Dressing);
            CBUFFER_START(UnityPerMaterial)
                float4 _Dry, _Grass, _Road, _Rock, _Water;
                float _UseVertexColor;
                float _PaintedStrength;
                float4 _CreekAxis;
                float _CreekSmallFrequency;
                float _SnowBiome;
                float _ReferenceGround;
                float _WaterLayout;
                float _MergedWorld;
                float4 _BiomeOrigin;
                float4 _WorldDry0, _WorldDry1, _WorldDry2, _WorldDry3;
                float4 _WorldGrass0, _WorldGrass1, _WorldGrass2, _WorldGrass3;
                float4 _WorldRoad0, _WorldRoad1, _WorldRoad2, _WorldRoad3;
                float4 _WorldRock0, _WorldRock1, _WorldRock2, _WorldRock3;
                float4 _WorldWater0, _WorldWater1, _WorldWater2, _WorldWater3;
                float4 _WorldPaintStrength;
                float4 _RiceWidth, _RiverBranch, _OasisPool;
            CBUFFER_END
            struct Attributes { float4 positionOS:POSITION; float3 normalOS:NORMAL; float2 uv:TEXCOORD0; float waterEdge:TEXCOORD1; half4 color:COLOR; };
            struct Varyings { float4 positionCS:SV_POSITION; float3 positionWS:TEXCOORD0; float3 normalWS:TEXCOORD1; float2 uv:TEXCOORD2; float waterEdge:TEXCOORD3; half4 color:COLOR; };
            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.uv = input.uv;
                output.color = input.color;
                output.waterEdge = input.waterEdge;
                return output;
            }
            float Hash(float2 p)
            {
                float3 seed = frac(p.xyx * .1031);
                seed += dot(seed, seed.yzx + 33.33);
                return frac((seed.x+seed.y)*seed.z);
            }
            float Noise(float2 p)
            {
                float2 cell = floor(p), f = frac(p);
                f = f*f*(3-2*f);
                return lerp(lerp(Hash(cell), Hash(cell+float2(1,0)), f.x),
                    lerp(Hash(cell+float2(0,1)), Hash(cell+1), f.x), f.y);
            }
            float3 BlendPalette(float4 weights,float4 first,float4 second,float4 third,float4 fourth)
            {
                return first.rgb*weights.x+second.rgb*weights.y+third.rgb*weights.z+fourth.rgb*weights.w;
            }
            float4 _PlayerCitySite, _FrontierSite, _RidgeSite;
            half4 Frag(Varyings input) : SV_Target
            {
                if (_UseVertexColor > .5) {
                    float2 fortress = input.positionWS.xz - _FrontierSite.xy;
                    float2 ridge = input.positionWS.xz - _RidgeSite.xy;
                    clip(min(dot(fortress,fortress)-_FrontierSite.z*_FrontierSite.z,
                             dot(ridge,ridge)-_RidgeSite.z*_RidgeSite.z));
                }
                if (_UseVertexColor > .5 && _PlayerCitySite.z > 0)
                {
                    float2 delta = abs(input.positionWS.xz - _PlayerCitySite.xy);
                    clip(delta.x + delta.y - _PlayerCitySite.z);
                }
                if (_UseVertexColor > 2.5)
                {
                    if (input.color.a < .5) return half4(input.color.rgb,1);
                    float3 normal = normalize(cross(ddy(input.positionWS),ddx(input.positionWS)));
                    normal *= dot(normal,GetWorldSpaceNormalizeViewDir(input.positionWS)) >= 0 ? 1 : -1;
                    float light = .59+.49*saturate(dot(normal,normalize(float3(-.65,.82,.38))));
                    return half4(input.color.rgb*light,1);
                }
                if (_UseVertexColor > 1.5)
                {
                    float3 pos=input.positionWS;
                    float2 stonePlane=float2(pos.x+pos.z*.55,pos.y+pos.z*.17);
                    float wash=Noise(stonePlane*float2(1.16,.76)+31)-.5;
                    float flecks=Noise(stonePlane*float2(9.7,8.8)+11)-.5;
                    float strata=frac(stonePlane.y*.74+stonePlane.x*.19+wash*.24);
                    float seam=(1-smoothstep(.025,.092,abs(strata-.46)))
                        *smoothstep(.42,.73,Noise(stonePlane*float2(1.31,.48)+19));
                    float pigment=1+wash*.17+flecks*.041-seam*.074;
                    return half4(input.color.rgb*pigment,1);
                }
                if (_UseVertexColor > .5) return half4(input.color.rgb,1);
                float2 controlUV = input.uv;
                float3 dryColor = _Dry.rgb, grassColor = _Grass.rgb, roadColor = _Road.rgb;
                float3 rockColor = _Rock.rgb, waterColor = _Water.rgb;
                float snow = _SnowBiome, paintStrength = _PaintedStrength;
                if (_MergedWorld > .5)
                {
                    // Shared edge texels are centered at the actual world-space seam.
                    controlUV = (input.uv*255+.5)/256;
                    float4 region = input.color;
                    dryColor = BlendPalette(region,_WorldDry0,_WorldDry1,_WorldDry2,_WorldDry3);
                    grassColor = BlendPalette(region,_WorldGrass0,_WorldGrass1,_WorldGrass2,_WorldGrass3);
                    roadColor = BlendPalette(region,_WorldRoad0,_WorldRoad1,_WorldRoad2,_WorldRoad3);
                    rockColor = BlendPalette(region,_WorldRock0,_WorldRock1,_WorldRock2,_WorldRock3);
                    waterColor = BlendPalette(region,_WorldWater0,_WorldWater1,_WorldWater2,_WorldWater3);
                    snow = region.a;
                    paintStrength = dot(region,_WorldPaintStrength);
                }
                float4 weights = SAMPLE_TEXTURE2D(_Control, sampler_Control, controlUV);
                float2 p = input.positionWS.xz;
                float3 n = normalize(input.normalWS);
                float2 diagonal = float2(dot(p,float2(.87,.49)),dot(p,float2(-.49,.87)));
                float islands = Noise(diagonal*.46+13)-.5;
                float grain = Noise(p*5.2+31)-.5;
                float brush = (Noise(diagonal*float2(.82,4.6)+7)-.5)*smoothstep(-.08,.29,islands);
                float dryClumps = smoothstep(.65,.91,Noise(p*float2(1.25,2.7)+19));
                float grass = smoothstep(.13,.86,weights.r + islands*.23 + grain*.025);
                if (_ReferenceGround > .5)
                    grass = smoothstep(.23,.74,weights.r + islands*.36 + brush*.21);
                float3 baseColor = lerp(dryColor,grassColor,grass);
                baseColor *= 1+islands*.11+grain*.028+brush*.081+dryClumps*.025;
                float3 painted = SAMPLE_TEXTURE2D(_PaintedDetail,sampler_PaintedDetail,diagonal*.125).rgb;
                float3 paintedAlt = SAMPLE_TEXTURE2D(_PaintedDetail,sampler_PaintedDetail,p*.109+float2(.39,.23)).rgb;
                float3 paintVariation = lerp(painted,paintedAlt,smoothstep(-.23,.28,islands))-.5;
                float paintCoverage = lerp(.51,1.15,saturate(grass*.89+smoothstep(-.18,.37,islands)*.44));
                baseColor *= 1+paintVariation*paintStrength*paintCoverage;
                float wear = weights.g + islands*.13*weights.g;
                float3 packed = roadColor * (1+islands*.075+brush*.06+grain*.033+paintVariation*paintStrength*.36);
                if (_ReferenceGround > .5)
                {
                    // Reuse the existing detail samples and breakup noise for large pigment marks.
                    float pigment = islands+brush*.58+paintVariation.r*.39;
                    float mark = smoothstep(.09,.29,pigment) - smoothstep(.11,.31,-pigment);
                    baseColor *= 1+mark*lerp(.077,.045,snow);
                    float shoulder = weights.g + (islands*.32+brush*.20)*min(1,weights.g*4);
                    wear = smoothstep(.09,.74,shoulder)*lerp(.95,.86,snow);
                    float wheelTrack = smoothstep(.73,.94,weights.g);
                    packed *= 1-wheelTrack*lerp(.11,.082,snow);
                }
                baseColor = lerp(baseColor,packed,saturate(wear));
                float4 dressing = SAMPLE_TEXTURE2D(_Dressing,sampler_Dressing,input.uv);
                float clearRoad = 1-smoothstep(.15,.43,weights.g);
                float darkFragments = smoothstep(.21,.53,dryClumps*.35+painted.r*.53+grain*.38+.1);
                float3 screeColor = lerp(dryColor*.71,rockColor*1.20,darkFragments);
                float3 litterColor = lerp(float3(.27,.16,.065),float3(.46,.30,.11),darkFragments);
                baseColor = lerp(baseColor,screeColor,dressing.r*clearRoad*lerp(.64,.39,snow));
                baseColor = lerp(baseColor,litterColor,dressing.g*clearRoad*lerp(.66,.17,snow));
                float pebbleFace = smoothstep(.07,.54,dressing.b);
                float pebbleShade = smoothstep(.04,.65,dressing.a);
                baseColor *= 1-pebbleShade*clearRoad*.56;
                baseColor = lerp(baseColor,lerp(float3(.48,.42,.32),float3(.56,.56,.58),snow),pebbleFace*clearRoad*.86);
                float strata = Noise(float2(p.x*.36+p.y*.25,input.positionWS.y*1.54+p.y*.11));
                float slabs = Noise(p*float2(.63,.48));
                float warmVein = smoothstep(.40,.55,slabs+.09*strata);
                float3 rock = rockColor * (.69+strata*.16+warmVein*.26+grain*.065);
                rock *= lerp(float3(.9,.93,1.02),float3(1.1,1.025,.94),warmVein);
                float exposedRock = weights.b*lerp(.72,1.2,smoothstep(.16,.60,1-n.y));
                float brokenEdge = islands*.21+grain*.07;
                float rockBlend = smoothstep(.24,.74,exposedRock+brokenEdge);
                if (_ReferenceGround > .5)
                    rockBlend = max(rockBlend,smoothstep(.26,.62,1-n.y)*smoothstep(.04,.40,weights.b));
                baseColor = lerp(baseColor,rock,rockBlend);
                float3 faceNormal = normalize(cross(ddy(input.positionWS),ddx(input.positionWS)));
                faceNormal *= dot(faceNormal,n) >= 0 ? 1 : -1;
                n = normalize(lerp(n,faceNormal,rockBlend*.73));
                float light = .68 + .34*saturate(dot(n,normalize(float3(-.65,.82,.38))));
                float ripple = Noise(p*float2(4.2,1.3)+9);
                float3 water = waterColor*(.89+.20*ripple);
                water += smoothstep(.76,.94,ripple)*.04;
                float shade = min(weights.a,.46) * (1-smoothstep(.46,.5,weights.a));
                baseColor *= lerp(1,lerp(float3(.42,.55,.65),float3(.39,.47,.62),snow),shade*1.8);
                float waterCoverage=0;
                float2 waterP = p-_BiomeOrigin.xy;
                if (_MergedWorld>.5 || _WaterLayout>.5 ||
                    abs(waterP.x-_CreekAxis.x)<_CreekAxis.y+_CreekAxis.w+(_ReferenceGround>.5 ? 5 : 2))
                {
                    float center=_CreekAxis.x+sin(waterP.y*_CreekAxis.z)*_CreekAxis.y+sin(waterP.y*_CreekSmallFrequency)*_CreekAxis.w;
                    float distance=abs(waterP.x-center);
                    waterCoverage=1-smoothstep(1.33,1.74,distance);
                    if (_ReferenceGround>.5)
                    {
                        float width=1.86+.37*sin(waterP.y*.22)+.19*sin(waterP.y*.69+1.7);
                        float shore=distance-width;
                        if (_MergedWorld>.5)
                            shore=input.waterEdge;
                        else if (_WaterLayout>1.5)
                        {
                            float2 local=(waterP-_OasisPool.xy)/_OasisPool.zw;
                            float angle=atan2(local.y,local.x+.0001);
                            float edge=1+.081*sin(4*angle+.44)+.045*sin(7*angle-.52);
                            shore=(length(local)-edge)*_OasisPool.z;
                        }
                        else if (_WaterLayout>.5)
                        {
                            width=_RiceWidth.x+_RiceWidth.y*sin(waterP.y*_RiceWidth.z)+_RiceWidth.w*sin(waterP.y*.41);
                            float branch=center+_RiverBranch.x+7.4*sin(waterP.y*_RiverBranch.y);
                            float branchWidth=_RiverBranch.z+_RiverBranch.w*sin(waterP.y*.11);
                            shore=min(distance-width,abs(waterP.x-branch)-branchWidth);
                        }
                        shore+=islands*.39+grain*.08;
                        waterCoverage=1-smoothstep(-.10,.17,shore);
                        float wet=(1-smoothstep(.03,.89,shore));
                        float shallow=smoothstep(-.97,-.13,shore);
                        float sheets=smoothstep(.29,.71,ripple*.60+islands*.5+.11);
                        float fringe=smoothstep(-.43,-.22,shore)*(1-smoothstep(-.19,-.035,shore))
                            *smoothstep(.19,.69,ripple+islands*.52);
                        float3 damp=lerp(grassColor*.90,dryColor*.93,snow);
                        baseColor=lerp(baseColor,damp,wet*lerp(.56,.83,snow));
                        water=waterColor*(.86+.19*sheets+.10*shallow);
                        if (_WaterLayout>.5 || _MergedWorld>.5)
                            water=waterColor*(.91+.12*sheets+.14*shallow);
                        water+=lerp(float3(.12,.14,.086),float3(.33,.36,.40),snow)*fringe;
                    }
                }
                return half4(lerp(baseColor*light,water,waterCoverage),1);
            }
            ENDHLSL
        }
    }
}
