using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Sanguo.Editor
{
    public static partial class AutumnFoothillsBuilder
    {
        private sealed partial class LookBake
        {
            private sealed class Batch
            {
                private readonly List<Vector3> vertices = new List<Vector3>();
                private readonly List<int> faces = new List<int>();
                private readonly List<Vector2> uv = new List<Vector2>();
                private readonly List<Color32> colors = new List<Color32>();

                public int Point(Vector3 position, Color color)
                {
                    vertices.Add(position);
                    colors.Add(color);
                    return vertices.Count - 1;
                }

                public void Triangle(int a, int b, int c)
                {
                    faces.Add(a);
                    faces.Add(b);
                    faces.Add(c);
                }

                public int Count => vertices.Count;
                public Vector3 Position(int i) => vertices[i];
                public Color32 Tint(int i) => colors[i];
                public IReadOnlyList<int> Indices => faces;

                // Zero alpha marks a whole tree whose foot already cleared every
                // grade at bake time. Older groves and the standalone lab retain A.
                public void MarkPlantedTree(int first)
                {
                    for (int i = first; i < colors.Count; i++)
                    {
                        var color = colors[i];
                        color.a = 0;
                        colors[i] = color;
                    }
                }

                public void Append(Batch other)
                {
                    int first = vertices.Count;
                    vertices.AddRange(other.vertices);
                    colors.AddRange(other.colors);
                    uv.AddRange(other.uv);
                    foreach (int index in other.faces) faces.Add(first + index);
                }

                public void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d,Color bottom,Color top,int icon = -1)
                {
                    int start = vertices.Count;
                    vertices.Add(a); vertices.Add(b); vertices.Add(c); vertices.Add(d);
                    colors.Add(bottom); colors.Add(bottom); colors.Add(top); colors.Add(top);
                    faces.Add(start); faces.Add(start+1); faces.Add(start+2);
                    if (c!=d) { faces.Add(start); faces.Add(start+2); faces.Add(start+3); }
                    if (icon<0) return;
                    float left = (icon*256+6f)/1024f, low = 6f/256f;
                    const float span = 244f/1024f;
                    uv.Add(new Vector2(left,low)); uv.Add(new Vector2(left+span,low));
                    uv.Add(new Vector2(left+span,1-low)); uv.Add(new Vector2(left,1-low));
                }

                public Mesh Build(string name)
                {
                    var mesh = new Mesh { name = name };
                    if (vertices.Count>65534) mesh.indexFormat = IndexFormat.UInt32;
                    mesh.SetVertices(vertices);
                    mesh.SetColors(colors);
                    if (uv.Count>0) mesh.SetUVs(0,uv);
                    mesh.SetTriangles(faces,0);
                    return mesh;
                }
            }

            private void Mark(int k,int id,float amount)
            {
                Color value = occlusion[k];
                value[id] = Mathf.Max(value[id],amount);
                occlusion[k] = value;
            }

            private void Contact(float x,float z,float radius,int channel,float scale)
            {
                for (int j = Iz(z-radius); j <= Iz(z+radius); j++)
                for (int i = Ix(x-radius); i <= Ix(x+radius); i++)
                {
                    float u = (X(i)-x)/radius, v = (Z(j)-z)/radius;
                    Mark(j*W+i,channel,scale*(1-Curve(.08f,1f,u*u+v*v)));
                }
            }

            private void Plant(int layer,int icon,float x,float z,float height,float width)
            {
                var foot = new Vector3(x,Y(x,z)-height*.025f,z);
                Vector3 side = (world == null ? Vector3.right : new Vector3(.835f,0,.55f))*width*.5f;
                Vector3 up = Vector3.up*height*1.4142f;
                float light = R(.76f,1.02f);
                var tint = new Color(light,light*R(.97f,1.03f),light*R(.90f,1.06f),1);
                layers[layer].Quad(foot-side,foot+side,foot+side+up,foot-side+up,tint*.68f,tint,icon);
            }

            private void Boulder(int group,float x,float z,float width,float depth,float bottom,float top,
                float turn,Color wall,Color cap)
            {
                Vector3 root = new Vector3(x,bottom,z);
                Vector3 summit = new Vector3(x,top,z);
                float taper = R(.49f,.88f);
                int sides = width>1f ? 7 : 5;
                Vector3 tangent = new Vector3(Mathf.Cos(turn),0,Mathf.Sin(turn));
                Vector3 axis = new Vector3(-tangent.z,0,tangent.x);
                if (group==0)
                {
                    // Project the cap into the upper shelf and fan the foot out over the lower slope.
                    root += axis*R(.22f,.82f);
                    summit -= axis*R(.33f,.93f);
                }
                Vector3 first = default, last = default, firstTop = default, lastTop = default;
                for (int i = 0; i <= sides; i++)
                {
                    float angle = i*(2*Mathf.PI/sides);
                    Vector3 delta = (Mathf.Cos(angle)*width*tangent+Mathf.Sin(angle)*depth*axis)*R(.84f,1.18f);
                    Vector3 low = root+delta, high = summit+delta*taper+Vector3.up*R(-.065f,.055f)*(top-bottom);
                    if (group==0)
                    {
                        float back = Mathf.Clamp01(-Vector3.Dot(delta,axis)/depth);
                        high -= axis*back*2.05f;
                        high.y = Mathf.Lerp(high.y,Y(high.x,high.z)-.22f,back);
                        low.y = Mathf.Min(low.y,Y(low.x,low.z)-.23f);
                    }
                    if (i==0)
                    {
                        first = last = low;
                        firstTop = lastTop = high;
                        continue;
                    }
                    if (i==sides) { low = first; high = firstTop; }
                    Vector3 n = ((low+last)*.5f-root).normalized;
                    float brightness = .74f+.34f*n.x+.12f*n.z;
                    Color tint = wall*(brightness*R(.84f,1.19f));
                    if (footprints != null && group==0 && IsSnow)
                    {
                        // Keep a cool reveal below the sunlit cap. Let the rim
                        // project a little beyond the face on tall sections.
                        Vector3 eave=Vector3.Lerp(high,low,.12f)+n*.09f;
                        Vector3 previous=Vector3.Lerp(lastTop,last,.12f)+n*.09f;
                        layers[group].Quad(last,low,eave,previous,tint*.53f,tint);
                        layers[group].Quad(previous,eave,high,lastTop,cap*.62f,cap*.89f);
                    }
                    else layers[group].Quad(last,low,high,lastTop,tint*(footprints==null ? .66f : .53f),tint*1.2f);
                    layers[group].Quad(lastTop,high,summit,summit,cap*R(.83f,1.1f),cap);
                    last = low;
                    lastTop = high;
                }
            }

            private void Stone(int group,float x,float z,float w)
            {
                float h = Y(x,z);
                Color rock = Palette(IsSnow?"888593":IsOasis?"b78962":"94846b").linear*R(.82f,1.13f);
                Boulder(group,x,z,w,w*.85f,h-w*.36f,h+R(.44f,1.1f)*w,R(0,6.28f),rock,IsSnow?Palette("ede3dd").linear:rock*1.46f);
            }

            private void MakeCliffs()
            {
                Color wall = Palette(IsSnow?"a0908a":IsOasis?"c0784c":IsRiceCountry?"a17957":"9a8161").linear;
                Color cap = Palette(IsSnow?"e8dddc":IsOasis?"e1a568":IsRiceCountry?"b9a160":"b49d55").linear;
                foreach (float level in new[] { 2.4f,5.7f,8.5f })
                {
                    var used = new List<Vector2>();
                    for (int j = 8; j < H-8; j+=2)
                    for (int i = 9; i < W-9; i+=2)
                    {
                        float x = X(i), z = Z(j);
                        if (Mathf.Abs(Y(x,z)-level)>.52f || ShoreAt(x,z)<1.6f) continue;
                        var uphill = new Vector2(Y(x+1,z)-Y(x-1,z),Y(x,z+1)-Y(x,z-1));
                        if (uphill.magnitude < 1.05f) continue;
                        uphill.Normalize();
                        var p = new Vector2(x,z);
                        if (used.Exists(q=>(p-q).sqrMagnitude<3.1f)) continue;
                        if (world != null && (ControlAt(x,z).g>.26f || Reserved(p+worldOffset,.85f))) continue;
                        used.Add(p);
                        float top = Y(x+uphill.x*1.7f,z+uphill.y*1.7f);
                        float foot = Y(x-uphill.x*1.85f,z-uphill.y*1.85f);
                        if (top-foot < 1.15f) continue;
                        float turn = Mathf.Atan2(uphill.y,uphill.x)+Mathf.PI*.5f+R(-.17f,.17f);
                        Vector2 basePoint = p-uphill*.32f;
                        Boulder(0,basePoint.x,basePoint.y,R(1.73f,3.12f),R(1.28f,2.15f),
                            foot-.66f,top+R(-.17f,.27f),turn,wall*R(.84f,1.19f),cap*R(.95f,1.05f));
                        Vector2 toe = p-uphill*1.94f;
                        if (Reserved(toe+worldOffset,1.4f)) continue;
                        Contact(toe.x,toe.y,2.2f,3,.65f);
                        if (R(0,1)>.63f) continue;
                        int shelf = (i/2+j/2)%3 == 0 ? 2 : 1;
                        Boulder(shelf,toe.x,toe.y,R(.64f,1.35f),R(.56f,1.14f),(footprints==null?foot:Y(toe.x,toe.y))-.82f,foot+R(.38f,1.48f),turn,wall,cap);
                        for (int k = 0; k < 4; k++)
                        {
                            Vector2 q = toe-uphill*R(.31f,1.6f)+new Vector2(R(-1,1),R(-1,1));
                            GravelPatch(q.x,q.y,R(.65f,1.65f));
                        }
                    }
                }
            }

            private void MakeRiver()
            {
                Color soil = Palette(IsSnow?"887e81":IsOasis?"b07e52":"94724b").linear;
                Color top = Palette(IsSnow?"e4d9d4":IsOasis?"d7a164":"a7a055").linear;
                for (int path = 0; path < (IsOasis?1:IsRiceCountry?4:2); path++)
                {
                    Vector3 last = default, rim = default;
                    int count = IsOasis ? 44 : 165;
                    for (int i = 0; i <= count; i++)
                    {
                        float z = origin-95f+190f*i/count;
                        float x = (path>=2?RiceSecondChannel(z):CreekAxisAt(z))+
                            (path%2==0?-1:1)*(IsRiceCountry?(path<2?RiceChannelWidth(z):RiceSecondary.z+RiceSecondary.w*Mathf.Sin(z*.11f)):BiomeCreekHalfWidth(z));
                        Vector2 outward = new Vector2(path%2==0?-1:1,0);
                        if (IsOasis)
                        {
                            float angle = i*Mathf.PI*2/count;
                            outward = new Vector2(Mathf.Cos(angle),Mathf.Sin(angle));
                            float radius = 1+.081f*Mathf.Sin(angle*4+.44f)+.045f*Mathf.Sin(angle*7-.52f);
                            x = OasisPool.x+radius*OasisPool.z*outward.x;
                            z = OasisPool.y+radius*OasisPool.w*outward.y;
                        }
                        var basePoint = new Vector3(x,Y(x,z),z)+new Vector3(outward.x,0,outward.y)*R(-.39f,.11f);
                        float elevation = R(.24f,.53f)+(IsRiceCountry?.27f:0f);
                        Vector3 edge = basePoint+Vector3.up*elevation;
                        Vector3 outer = edge+new Vector3(outward.x,0,outward.y)*R(.62f,1.45f);
                        outer.y = Y(outer.x,outer.z)-.08f;
                        if (i>0)
                        {
                            Color wall = soil*R(.59f,1.12f);
                            layers[6].Quad(last-Vector3.up,edge-Vector3.up,edge,last,wall*.35f,wall);
                            layers[6].Quad(last,edge,outer,rim,top*R(.88f,1.16f),top);
                        }
                        last = edge;
                        rim = outer;
                        if (R(0,1)<(IsRiceCountry?.17f:.38f))
                        {
                            float width = R(.42f,1.09f);
                            Stone(7,x,z,width);
                            if (width>.86f) Stone(7,x+outward.x*.43f,z+.71f,width*.56f);
                            GravelPatch(x+outward.x,z+outward.y,1.4f);
                            if (IsSnow && R(0,1)<.57f)
                            {
                                float xx = x-outward.x*R(.72f,1.36f);
                                float y = Y(xx,z);
                                Boulder(7,xx,z,.55f,.45f,y-.27f,y+.12f,0,soil,top);
                            }
                        }
                        if (R(0,1)<.15f)
                        {
                            float h = IsSnow?.56f:R(.99f,1.83f);
                            Plant(8,IsSnow?3:IsRiceCountry || IsOasis?2:0,x+outward.x*1.2f,z+outward.y*1.2f,h,h*1.16f);
                        }
                    }
                }
            }

            private bool CanPlant(float x,float z,float distance)
            {
                if (Mathf.Abs(x-centerX)>64 || Mathf.Abs(z-origin)>93 || ShoreAt(x,z)<distance) return false;
                if (world != null && centerX == 0 && origin == 0 &&
                    (new Vector2(x,z)-FortLocation).sqrMagnitude < 144f) return false;
                if (ControlAt(x,z).g>.22f) return false;
                if (Reserved(new Vector2(x,z)+worldOffset,distance>=1.5f ? 2.7f : distance)) return false;
                return Mathf.Abs(Y(x-.8f,z)-Y(x+.8f,z))+Mathf.Abs(Y(x,z-.8f)-Y(x,z+.8f)) < .88f;
            }

            private void MakeVegetation()
            {
                var positions = new List<Vector2>();
                for (int level = 0; level < (world == null ? 3 : 2); level++)
                {
                    for (int n = 0; n < (IsSnow?68:IsOasis?48:IsRiceCountry?82:95); n++)
                    {
                        float x = centerX+R(-63,63), z = origin+R(-92,92);
                        if (IsOasis && n<24 && centerX == 0 && origin == 0)
                        {
                            x = OasisPool.x+R(-13,13);
                            z = OasisPool.y+R(-13,13);
                        }
                        if (IsOasis && ShoreAt(x,z)>7 && R(0,1)<.72f) continue;
                        if (Noise(x*.04f,z*.04f)<.39f && ShoreAt(x,z)>5) continue;
                        int count = IsOasis?2:IsSnow || IsRiceCountry?4:8;
                        for (int j = 0; j < count; j++)
                        {
                            float a = x+R(-5.3f,5.3f), b = z+R(-5,5);
                            var p = new Vector2(a,b);
                            if (!CanPlant(a,b,1.5f) || positions.Exists(q=>(p-q).sqrMagnitude<5.4f)) continue;
                            if (footprints!=null && !IsOasis && ShoreAt(a,b)>6 &&
                                Noise((a+worldOffset.x)/24,(b+worldOffset.y)/19)<.36f) continue;
                            positions.Add(p);
                            bool wet = ShoreAt(a,b)<5;
                            float roll = R(0,1);
                            int species = IsSnow ? (roll<.60f?8:9) : IsOasis ? (wet?10:11) :
                                IsRiceCountry ? (wet?7:roll<.24f?4:roll<.60f?5:6) :
                                (wet && roll<.35f?3:roll<.43f?0:roll<.82f?1:2);
                            float h = R(3.35f,6.67f)*(1-level*.115f);
                            if (species==11) h*=.41f;
                            if (species==9) h*=.84f;
                            MakeTree(level,species,a,b,h);
                        }
                    }
                    // Keep entire patches together when a tier is switched.
                    for (int k = 0; k < 415; k++)
                    {
                        float x = centerX+R(-64,64), z = origin+R(-92,92);
                        if (!CanPlant(x,z,.91f)) continue;
                        bool wet = ShoreAt(x,z)<3.8f;
                        if ((IsOasis || IsSnow) && !wet && R(0,1)<.42f) continue;
                        if (k%4==0)
                        {
                            GravelPatch(x,z,1.68f);
                            if (level==0 && R(0,1)<.64f && (footprints==null || !IsRiceCountry && !IsSnow))
                                Stone(1,x,z,R(.57f,.92f));
                        }
                        int type = IsSnow?3:wet?2:IsOasis?3:IsRiceCountry?1:(k%3==0?1:0);
                        int count = IsSnow?2:4;
                        for (int j = 0; j < count; j++)
                        {
                            float xx = x+R(-.78f,.78f), zz = z+R(-.58f,.58f);
                            if (!CanPlant(xx,zz,.51f)) continue;
                            float h = R(.51f,1.37f)*(IsSnow?.80f:wet?1.46f:1);
                            Plant(9+level,type,xx,zz,h,h*R(1.1f,1.6f));
                        }
                    }
                }
            }
        }
    }
}
