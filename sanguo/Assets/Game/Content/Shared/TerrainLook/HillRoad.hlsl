#ifndef SANGUO_HILL_ROAD_INCLUDED
#define SANGUO_HILL_ROAD_INCLUDED
TEXTURE2D(_HillRoadMap);
SAMPLER(sampler_HillRoadMap);
float _HillRoadActive;

// Sites are centred at odd world coordinates. Texel centres line up with
// FourBiomesGrid.Elevation, including the two sides of a streaming seam.
float4 HillSample(float2 xz)
{
    if (_HillRoadActive < .5) return 0;
    float2 uv = (xz + float2(198,480)) / float2(1056,1920);
    return SAMPLE_TEXTURE2D_LOD(_HillRoadMap, sampler_HillRoadMap, uv, 0);
}

float2 HillGrade(float2 xz) { return HillSample(xz).rg; }

// The static grove meshes have no per-tree pivot. Taper the outer canopy and
// grass into the graded verge instead of leaving a clipped crown in mid-air.
float3 HillVegetation(float3 ws)
{
    float2 grade = HillSample(ws.xz).bg;
    float ground = grade.y * 25.5 - 2;
    ws.y = lerp(ws.y, min(ws.y, ground - .6), smoothstep(.025,.6,grade.x));
    return ws;
}
#endif
