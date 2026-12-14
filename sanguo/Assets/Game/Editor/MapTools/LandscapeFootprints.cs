using System.Collections.Generic;
using System.Linq;
using Sanguo.Data;
using UnityEditor;
using UnityEngine;

namespace Sanguo.Editor
{
    public static partial class AutumnFoothillsBuilder
    {
        // One immutable layout per bake. Coordinates of generated landmarks are
        // regional, while settlements and grade lines always use world XZ.
        private sealed class LandscapeFootprints
        {
            public readonly List<(Vector2 center,float radius)> Cities = new();
            public readonly List<Vector2[]> Walls = new();
            public readonly List<HillRoad> Grades;
            public readonly List<Rect> Fields = new();
            public readonly List<Rect> Crossings = new();
            public Rect Dock;

            public LandscapeFootprints()
            {
                var data=AssetDatabase.LoadAssetAtPath<TextAsset>("Assets/Game/Content/Definitions/SystemCity/Frontier.json");
                foreach(var plan in SystemCityRoster.Read(data.text))
                {
                    var city=new SystemCityGeometry(plan);
                    float radius=city.Parts.SelectMany(part=>part.Polygon).Max(p=>Vector2.Distance(p,city.Center));
                    Walls.AddRange(city.Parts.Where(p=>p.Kind==RegionKind.Wall).Select(p=>p.Polygon));
                    Cities.Add((city.Center,radius+2));
                }
                Grades=AssetDatabase.LoadAssetAtPath<Sanguo.Navigation.PrebakedNavigationCatalog>(
                    BiomeRegionBuilder.Catalog).hillRoads.ToList();
                var previous=activeSample;
                try
                {
                    activeSample=Bamboo;
                    float z=-5, x=CreekAxisAt(z);
                    for(int i=0;i<4;i++) { z=BridgeZ(x); x=CreekAxisAt(z); }
                    Span(x,z,3.70f,1.41f);
                    activeSample=RiceCountry;
                    foreach(var plot in RicePaddies)
                        if(HasRicePlot(plot))
                            Fields.Add(new Rect(plot.x-plot.z/2-.15f,960+plot.y-plot.w/2-.14f,plot.z+.30f,plot.w+.28f));
                    Span(CreekAxisAt(StoneCrossing),960+StoneCrossing,RiceChannelWidth(StoneCrossing)+1.35f,1.69f);
                    Span(RiceSecondChannel(TimberCrossing),960+TimberCrossing,
                        RiceSecondary.z+RiceSecondary.w*Mathf.Sin(TimberCrossing*.11f)+1.25f,1.43f);
                    float dock=RiceSecondChannel(3)-RiceSecondary.z-RiceSecondary.w*Mathf.Sin(.33f)-.15f;
                    Dock=new Rect(dock-1.14f,961.79f,3.64f,2.42f);
                }
                finally { activeSample=previous; }
            }

            private void Span(float x,float z,float halfX,float halfZ)
            {
                Crossings.Add(new Rect(x-halfX,z-halfZ,2*halfX,2*halfZ));
            }
        }

        private sealed partial class LookBake
        {
            private readonly List<HillRoad> slopes = new();
            private LandscapeFootprints footprints;

            private void PrepareFootprints()
            {
                footprints = world.Footprints;
                var center = new Vector2(centerX,origin) + worldOffset;
                foreach (var road in footprints.Grades)
                {
                    Vector2 d = road.Foot-center;
                    if (Mathf.Abs(d.x)<MapSize/2+44 && Mathf.Abs(d.y)<MapDepth/2+44) slopes.Add(road);
                }
            }

            private static float DistanceSquared(Vector2 p,Vector2 a,Vector2 b)
            {
                Vector2 v=b-a;
                float t=Mathf.Clamp01(Vector2.Dot(p-a,v)/Mathf.Max(.001f,v.sqrMagnitude));
                return (p-a-v*t).sqrMagnitude;
            }

            private static bool Within(Rect r,Vector2 p,float margin)
            {
                return p.x>=r.xMin-margin && p.x<=r.xMax+margin &&
                    p.y>=r.yMin-margin && p.y<=r.yMax+margin;
            }

            private bool Reserved(Vector2 point,float margin)
            {
                if (footprints==null) return false;
                foreach (var site in footprints.Cities)
                    if ((point-site.center).sqrMagnitude<Mathf.Pow(site.radius+margin,2)) return true;
                foreach (var field in footprints.Fields)
                    if (Within(field,point,margin)) return true;
                foreach (var deck in footprints.Crossings)
                    if (Within(deck,point,margin+1.1f)) return true;
                if (Within(footprints.Dock,point,margin+.5f)) return true;
                foreach (var road in slopes)
                    if (DistanceSquared(point,road.Foot,road.Crest)<(margin+3)*(margin+3)) return true;
                return false;
            }

            // Stamp wall contact after Land. The gravel calculation also reads
            // occlusion A and must not pick up the wall or bridge footprints.
            private void WallContact()
            {
                foreach (var polygon in footprints.Walls)
                for (int k=0;k<polygon.Length;k++)
                {
                    Vector2 a=polygon[k]-worldOffset, b=polygon[(k+1)%polygon.Length]-worldOffset;
                    for (int j=Iz(Mathf.Min(a.y,b.y)-1.6f); j<=Iz(Mathf.Max(a.y,b.y)+1.6f);j++)
                    for (int i=Ix(Mathf.Min(a.x,b.x)-1.6f); i<=Ix(Mathf.Max(a.x,b.x)+1.6f);i++)
                    {
                        float d=DistanceSquared(new Vector2(X(i),Z(j)),a,b);
                        Mark(j*W+i,3,.48f*(1-Curve(.04f,2.5f,d)));
                    }
                }
            }

            // Verify the exported layer selection before making mesh data non-readable.
            // Use the original placement and each card's bottom edge. A cropped
            // far crown may have neither a visible stem nor a fixed vertex count.
            private void CheckPlanting(Batch grass, Batch shore, string folder)
            {
                int trees=treeRoots.Count;
                int patches=(grass.Count+shore.Count)/4;
                int blocked=0;
                for (int i=0;i<trees;i++)
                {
                    Vector3 p=treeRoots[i];
                    if (Reserved(new Vector2(p.x,p.z)+worldOffset,2.69f)) blocked++;
                }
                foreach (var batch in new[] { grass,shore })
                for (int i=0;i<batch.Count/4;i++)
                {
                    Vector3 p=(batch.Position(i*4)+batch.Position(i*4+1))*.5f;
                    if (Reserved(new Vector2(p.x,p.z)+worldOffset,.34f)) blocked++;
                }
                if (blocked>0) throw new System.IO.InvalidDataException($"{folder} blocked vegetation roots: {blocked}");
                string report=System.Environment.GetEnvironmentVariable("SANGUO_LANDSCAPE_REPORT");
                if (folder==null || string.IsNullOrEmpty(report)) return;
                System.IO.Directory.CreateDirectory(report);
                string path=System.IO.Path.Combine(report,"density.csv");
                if (!System.IO.File.Exists(path))
                    System.IO.File.WriteAllText(path,"tile,trees,groundQuads,bankVertices,blockedRoots,shoreQuads\n");
                System.IO.File.AppendAllText(path,$"{System.IO.Path.GetFileName(folder)},{trees},{patches},{layers[7].Count},{blocked},{shore.Count/4}\n");
            }

            private float DeckShade(Vector2 point)
            {
                float shade=0;
                foreach (var deck in footprints.Crossings)
                {
                    Vector2 d=point-deck.center+new Vector2(.52f,.38f);
                    float x=1-Curve(deck.width*.5f-.25f,deck.width*.5f+1,Mathf.Abs(d.x));
                    float y=1-Curve(deck.height*.5f-.25f,deck.height*.5f+1,Mathf.Abs(d.y));
                    shade=Mathf.Max(shade,x*y);
                }
                return shade;
            }
        }
    }
}
