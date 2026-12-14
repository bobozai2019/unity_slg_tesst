using System.Collections.Generic;
using UnityEngine;

namespace Sanguo.Editor
{
    public static partial class AutumnFoothillsBuilder
    {
        private const float BakedPebbleRadius = .20f;

        private readonly struct BakedPebble
        {
            public readonly Vector2 Center;
            public readonly float Radius;
            public readonly float Angle;
            public readonly float Height;
            public readonly float Tone;

            public BakedPebble(Vector2 center,float radius,float angle,float height,float tone)
            {
                Center=center;
                Radius=radius;
                Angle=angle;
                Height=height;
                Tone=tone;
            }
        }

        private static void AddPebble(FacetedMesh shape,List<BakedPebble> pebbles,Vector3 foot,
            float radius,float top,float height,float angle,Color tint)
        {
            if (radius>BakedPebbleRadius)
            {
                shape.Ring(foot,radius,top,height,5,angle,tint);
                return;
            }
            Color weights=Weights(foot.x,foot.z);
            if (weights.g>.32f || weights.b>.47f || weights.a>.49f) return;
            pebbles.Add(new BakedPebble(new Vector2(foot.x,foot.z),radius,angle,height,
                Mathf.Clamp(tint.grayscale/.28f,.65f,1.1f)));
        }

        private static void BakePebbles(List<BakedPebble> stones,Color32[] pixels,int size)
        {
            float stepX=MapSize/size;
            float stepZ=MapDepth/size;
            foreach (BakedPebble stone in stones)
            {
                float radius=stone.Radius;
                Vector2 shadowOffset=new Vector2(-SunDirection.x,-SunDirection.z)*stone.Height/SunDirection.y;
                float extent=radius+shadowOffset.magnitude+.028f;
                int minX=Mathf.Max(0,Mathf.FloorToInt((stone.Center.x-extent)/stepX+size*.5f));
                int maxX=Mathf.Min(size-1,Mathf.CeilToInt((stone.Center.x+extent)/stepX+size*.5f));
                int minZ=Mathf.Max(0,Mathf.FloorToInt((stone.Center.y-extent)/stepZ+size*.5f));
                int maxZ=Mathf.Min(size-1,Mathf.CeilToInt((stone.Center.y+extent)/stepZ+size*.5f));

                for (int z=minZ;z<=maxZ;z++)
                    for (int x=minX;x<=maxX;x++)
                    {
                        float face=0;
                        float shade=0;
                        for (int sampleZ=0;sampleZ<3;sampleZ++)
                            for (int sampleX=0;sampleX<3;sampleX++)
                            {
                                var offset=new Vector2((x+(sampleX+.5f)/3-size*.5f)*stepX,
                                    (z+(sampleZ+.5f)/3-size*.5f)*stepZ)-stone.Center;
                                EvaluatePebble(stone,offset,shadowOffset,out float sampleFace,out float sampleShade);
                                face+=sampleFace;
                                shade+=sampleShade;
                            }
                        int index=z*size+x;
                        pixels[index].b=(byte)Mathf.Max(pixels[index].b,Mathf.RoundToInt(255*Mathf.Clamp01(face/9)));
                        pixels[index].a=(byte)Mathf.Max(pixels[index].a,Mathf.RoundToInt(255*Mathf.Clamp01(shade/9)));
                    }
            }
        }

        private static void EvaluatePebble(BakedPebble stone,Vector2 offset,Vector2 shadowOffset,
            out float face,out float shade)
        {
            float outline=Pentagon(offset,stone.Angle)/stone.Radius;
            float contact=(offset-shadowOffset*.61f).magnitude/(stone.Radius*.90f);
            shade=(1-Curve(.52f,1.18f,contact))*.76f;
            if (outline>=1)
            {
                face=0;
                return;
            }
            float incoming=Vector2.Dot(offset,new Vector2(SunDirection.x,SunDirection.z))/stone.Radius;
            float cap=1-Curve(.46f,.89f,outline);
            float facing=Curve(-.39f,.24f,incoming);
            face=(.29f+cap*.45f+facing*.23f)*stone.Tone;
            shade=Mathf.Max(shade,(1-facing)*.56f);
        }

        private static float Pentagon(Vector2 offset,float angle)
        {
            float max=float.NegativeInfinity;
            for (int side=0;side<5;side++)
            {
                float direction=angle+(side+.5f)*(2*Mathf.PI/5);
                max=Mathf.Max(max,offset.x*Mathf.Cos(direction)+offset.y*Mathf.Sin(direction));
            }
            return max*1.236068f;
        }
    }
}
