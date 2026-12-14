using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Sanguo.Editor
{
    public static partial class AutumnFoothillsBuilder
    {
        private sealed class CombinedLandscape
        {
            private const float HalfBand = 62f;
            private const int SplatSize = 256;
            private static float JoinX => WorldBounds.xMax;
            private static float JoinZ => WorldBounds.yMax;

            private readonly CombinedRegion[] regions;
            private readonly float[] axisX,axisZ;
            private LandscapeFootprints footprints;
            public LandscapeFootprints Footprints => footprints ??= new LandscapeFootprints();
            private GroundNoise groundNoise;
            public GroundNoise NoiseMaps => groundNoise ??= new GroundNoise();

            public CombinedLandscape(CombinedRegion[] regions)
            {
                this.regions = regions;
                // All transition tiles use matching world-space edge knots. Extra edge knots on
                // unmodified neighbors lie on their original line segments.
                var edgeTiles = regions.SelectMany(region=>region.tiles.Cast<CombinedTile>()
                    .Where(tile=>Mathf.Approximately(tile.bounds.xMin,JoinX) ||
                                 Mathf.Approximately(tile.bounds.xMax,JoinX) ||
                                 Mathf.Approximately(tile.bounds.yMin,JoinZ) ||
                                 Mathf.Approximately(tile.bounds.yMax,JoinZ))).ToArray();
                axisX = CommonAxis(edgeTiles,true);
                axisZ = CommonAxis(edgeTiles,false);
            }

            private static float[] CommonAxis(CombinedTile[] tiles,bool horizontal)
            {
                float size = horizontal ? MapSize : MapDepth;
                const int steps = AdaptiveCoarseSteps*2;
                // Source knots use a common single-tile subdivision lattice.
                var values = tiles.SelectMany(tile=>tile.Axis(horizontal))
                    .Select(offset=>Mathf.RoundToInt(offset/size*steps)).Distinct().OrderBy(offset=>offset);
                return values.Select(offset=>offset*size/steps).ToArray();
            }

            public static Vector4 Mix(Vector2 p)
            {
                float x=p.x-JoinX,z=p.y-JoinZ;
                float east=Curve(-HalfBand,HalfBand,x+(Noise(p.x*.019f,p.y*.031f)-.5f)*34f);
                float north=Curve(-HalfBand,HalfBand,z+(Noise(p.x*.029f+18f,p.y*.017f)-.5f)*38f);
                return new Vector4((1f-east)*(1f-north),east*(1f-north),(1f-east)*north,east*north);
            }

            public void SetPalette(Material target)
            {
                var strengths = Vector4.zero;
                for (int region=0;region<regions.Length;region++)
                {
                    Material source = regions[region].ground;
                    foreach (string layer in PaletteLayers)
                    {
                        Color color = source.GetColor("_"+layer);
                        if (QualitySettings.activeColorSpace==ColorSpace.Linear) color = color.linear;
                        target.SetVector("_World"+layer+region,color);
                    }
                    strengths[region] = source.GetFloat("_PaintedStrength");
                }
                target.SetVector("_WorldPaintStrength",strengths);
            }

            private float Height(Vector2 point,Vector4 mix)
            {
                float y = 0f;
                for (int i=0;i<regions.Length;i++)
                    if (mix[i]>.00001f)
                        y += regions[i].TileAt(point).Height(point)*mix[i];
                // Where a watercourse changes course the new bank geometry follows the same
                // signed edge function that is sent to the ground shader.
                if (Mathf.Abs(point.y-JoinZ)<80f)
                {
                    float shore = Shore(point);
                    float enable = 1f-Curve(58f,80f,Mathf.Abs(point.y-JoinZ));
                    y = Mathf.Lerp(y,Mathf.Lerp(-.34f,y,Curve(-.46f,2.65f,shore)),enable);
                }
                return y;
            }

            public Mesh ComposeTerrain(CombinedTile tile)
            {
                int width = axisX.Length;
                int depth = axisZ.Length;
                var vertices = new Vector3[width*depth];
                var normals = new Vector3[vertices.Length];
                var terrainUV = new Vector2[vertices.Length];
                var water = new List<Vector2>(vertices.Length);
                var weights = new Color[vertices.Length];
                var triangles = new List<int>((width-1)*(depth-1)*6);
                for (int z=0;z<depth;z++)
                    for (int x=0;x<width;x++)
                    {
                        var point = tile.bounds.min+new Vector2(axisX[x],axisZ[z]);
                        Vector4 regionWeights = Mix(point);
                        Vector2 local = point-tile.offset;
                        int i = z*width+x;
                        vertices[i] = new Vector3(local.x,Height(point,regionWeights),local.y);
                        terrainUV[i] = new Vector2(axisX[x]/MapSize,axisZ[z]/MapDepth);
                        weights[i] = regionWeights;
                        water.Add(new Vector2(Mathf.Clamp(Shore(point),-12f,24f),0f));
                        var right=point+Vector2.right*.39f; var left=point-Vector2.right*.39f;
                        var far=point+Vector2.up*.39f; var near=point-Vector2.up*.39f;
                        normals[i] = new Vector3((Height(left,Mix(left))-Height(right,Mix(right)))/.78f,1f,
                            (Height(near,Mix(near))-Height(far,Mix(far)))/.78f).normalized;
                        if (x==width-1 || z==depth-1) continue;
                        triangles.Add(i); triangles.Add(i+width); triangles.Add(i+1);
                        triangles.Add(i+1); triangles.Add(i+width); triangles.Add(i+width+1);
                    }
                var mesh = new Mesh { name="Transition terrain",vertices=vertices,normals=normals,
                    uv=terrainUV,colors=weights,triangles=triangles.ToArray() };
                mesh.SetUVs(1,water);
                return mesh;
            }

            public Mesh FollowGround(Mesh original,CombinedTile tile)
            {
                var copy = UnityEngine.Object.Instantiate(original);
                copy.name = original.name;
                Vector3[] vertices = copy.vertices;
                var flooded = new bool[vertices.Length];
                for (int i=0;i<vertices.Length;i++)
                {
                    Vector3 position = vertices[i];
                    Vector2 point = new Vector2(position.x,position.z)+tile.offset;
                    vertices[i].y += Height(point,Mix(point))-tile.Height(point);
                    flooded[i] = Mathf.Abs(point.y-JoinZ)<80f && Shore(point)<-.32f;
                }
                copy.vertices = vertices;
                for (int sub=0;sub<copy.subMeshCount;sub++)
                {
                    int[] source = copy.GetTriangles(sub);
                    var dry = new List<int>(source.Length);
                    for (int i=0;i<source.Length;i+=3)
                    {
                        int a=source[i],b=source[i+1],c=source[i+2];
                        if ((flooded[a] && (flooded[b] || flooded[c])) || (flooded[b] && flooded[c]))
                            continue;
                        dry.Add(a); dry.Add(b); dry.Add(c);
                    }
                    if (dry.Count<source.Length) copy.SetTriangles(dry,sub);
                }
                copy.RecalculateBounds();
                return copy;
            }

            public Color SurfaceControl(Vector2 point)
            {
                Vector4 mix = Mix(point);
                Color result = Color.clear;
                for (int i = 0; i < regions.Length; i++)
                {
                    if (mix[i] <= .00001f) continue;
                    var source = regions[i].TileAt(point);
                    var uv = source.UV(point);
                    result += source.control.GetPixelBilinear(uv.x, uv.y) * mix[i];
                }
                result.g = Mathf.Max(result.g, JoinRoad(point));
                return result;
            }

            public void ComposeSplats(Rect tile,out Texture2D control,out Texture2D dressing)
            {
                var controls = new Color32[SplatSize*SplatSize];
                var details = new Color32[controls.Length];
                for (int z=0;z<SplatSize;z++)
                    for (int x=0;x<SplatSize;x++)
                    {
                        var point = new Vector2(tile.xMin+x*tile.width/(SplatSize-1),
                            tile.yMin+z*tile.height/(SplatSize-1));
                        Vector4 mix = Mix(point);
                        Color main = Color.clear, cover = Color.clear;
                        for (int i=0;i<regions.Length;i++)
                        {
                            float amount = mix[i];
                            if (amount<=.00001f) continue;
                            CombinedTile source = regions[i].TileAt(point);
                            Vector2 uv = source.UV(point);
                            main += source.control.GetPixelBilinear(uv.x,uv.y)*amount;
                            cover += source.dressing.GetPixelBilinear(uv.x,uv.y)*amount;
                        }
                        main.g = Mathf.Max(main.g,JoinRoad(point));
                        controls[z*SplatSize+x] = main;
                        details[z*SplatSize+x] = cover;
                    }
                control = NewSplat("Transition weights",controls);
                dressing = NewSplat("Transition dressing",details);
            }

            private static Texture2D NewSplat(string name,Color32[] texels)
            {
                var texture = new Texture2D(SplatSize,SplatSize,TextureFormat.RGBA32,false,true)
                {
                    name=name,wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Bilinear
                };
                texture.SetPixels32(texels);
                texture.Apply(false,true);
                return texture;
            }

            private static float JoinRoad(Vector2 point)
            {
                float deltaX = point.x-JoinX, deltaZ = point.y-JoinZ;
                float eastFade = 1f-Curve(37f,65f,Mathf.Abs(deltaX));
                float northFade = 1f-Curve(37f,65f,Mathf.Abs(deltaZ));
                float distance = 100f;
                if (eastFade>0)
                {
                    float row = point.y>=JoinZ ? WorldBounds.height : 0f;
                    float phase = point.x-WorldBounds.width*Curve(-57f,57f,deltaX);
                    distance = Mathf.Min(Mathf.Abs(point.y-(row+170f+11f*Mathf.Sin(phase*.025f))),
                        Mathf.Abs(point.y-(row-173f+12f*Mathf.Sin(phase*.022f))));
                }
                float link = .88f*eastFade*(1f-Curve(1.15f,2.72f,distance));
                if (northFade>0)
                {
                    float col = point.x>=JoinX ? WorldBounds.width : 0f;
                    float phase = point.y-WorldBounds.height*Curve(-57f,57f,deltaZ);
                    distance = Mathf.Min(Mathf.Abs(point.x-(col+132f+9f*Mathf.Sin(phase*.019f))),
                        Mathf.Abs(point.x-(col+262f+10f*Mathf.Sin(phase*.015f))));
                    distance = Mathf.Min(distance,Mathf.Abs(point.x-(col-130f-10f*Mathf.Sin(phase*.018f))));
                    link = Mathf.Max(link,.88f*northFade*(1f-Curve(1.15f,2.72f,distance)));
                }
                return link;
            }

            public float Shore(Vector2 point)
            {
                float dz=point.y-JoinZ;
                int column = point.x>=JoinX ? 1 : 0;
                if (Mathf.Abs(dz)>80f) return SourceShore(regions[column+(dz>=0f ? 2 : 0)],point);
                if (column==0)
                {
                    CombinedRegion south=regions[0],north=regions[2];
                    float zSouth=point.y-south.offset.y, zNorth=point.y-north.offset.y;
                    float blend=Curve(-65f,65f,dz);
                    float first=Mathf.Lerp(Channel(south.sample,zSouth),Channel(north.sample,zNorth),blend);
                    float width=Mathf.Lerp(BiomeCreekHalfWidth(zSouth),RiceChannelWidth(zNorth),blend);
                    float fork=Curve(-10f,64f,dz);
                    float second=first+fork*(RiceSecondary.x+7.4f*Mathf.Sin(zNorth*RiceSecondary.y));
                    float secondWidth=Mathf.Lerp(width,RiceSecondary.z+RiceSecondary.w*Mathf.Sin(zNorth*.11f),fork);
                    return Mathf.Min(Mathf.Abs(point.x-first)-width,Mathf.Abs(point.x-second)-secondWidth);
                }
                if (dz<5f) return 24f;
                CombinedRegion snow=regions[3];
                const float pondZ=31f;
                float pondX=snow.offset.x+Channel(snow.sample,JoinZ+pondZ-snow.offset.y);
                var pond = new Vector2((point.x-pondX)/5.6f,(dz-pondZ)/13.8f);
                float pondEdge=(pond.magnitude-1f)*5.6f;
                float creekEdge=Mathf.Max(SourceShore(snow,point),pondZ-dz);
                return Mathf.Min(creekEdge,pondEdge);
            }

            private static float Channel(BiomeSample sample,float z)
            {
                Vector4 c=sample.Creek;
                return c.x+Mathf.Sin(z*c.z)*c.y+Mathf.Sin(z*sample.CreekMinorFrequency)*c.w;
            }

            private static float SourceShore(CombinedRegion region,Vector2 p)
            {
                Vector2 local = p-region.offset;
                BiomeSample sample = region.sample;
                if (sample.WaterLayout==2)
                {
                    float u=(local.x-OasisPool.x)/OasisPool.z;
                    float v=(local.y-OasisPool.y)/OasisPool.w;
                    float angle=Mathf.Atan2(v,u+.0001f);
                    float edge=1f+.081f*Mathf.Sin(4f*angle+.44f)+.045f*Mathf.Sin(7f*angle-.52f);
                    return (Mathf.Sqrt(u*u+v*v)-edge)*OasisPool.z;
                }
                float center=Channel(sample,local.y);
                if (sample.WaterLayout==0) return Mathf.Abs(local.x-center)-BiomeCreekHalfWidth(local.y);
                float branch=center+RiceSecondary.x+7.4f*Mathf.Sin(local.y*RiceSecondary.y);
                float width=RiceSecondary.z+RiceSecondary.w*Mathf.Sin(local.y*.11f);
                return Mathf.Min(Mathf.Abs(local.x-center)-RiceChannelWidth(local.y),Mathf.Abs(local.x-branch)-width);
            }
        }
    }
}
