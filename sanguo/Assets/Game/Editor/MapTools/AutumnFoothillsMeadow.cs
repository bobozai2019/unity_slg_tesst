using System;
using System.Collections.Generic;
using UnityEngine;

namespace Sanguo.Editor
{
    public static partial class AutumnFoothillsBuilder
    {
        private static readonly Vector4[] MeadowPaint =
        {
            new(-2f,-20f,4.8f,7.9f), new(13f,-25f,7.3f,3.7f),
            new(-13f,-17f,6.0f,5.4f), new(11f,-5f,6f,5f),
            new(-3f,15f,8.5f,5.2f), new(2f,21f,16f,4.7f),
            new(-22f,27f,10.0f,7.9f), new(20f,30f,8.7f,11.1f),
            new(-11f,-38f,11f,7.3f), new(29f,-28f,9.4f,8.8f),
            new(27f,58f,10.0f,11.7f), new(-26f,52f,10f,7f),
            new(38f,-55f,11f,7f), new(-38f,-52f,10f,14f)
        };

        private readonly struct GrassPatch
        {
            public readonly Vector2 Point;
            public readonly float Radius;
            public readonly float Height;
            public readonly Color Tint;
            public readonly bool Flowers;

            public GrassPatch(Vector2 point, float radius, float height, Color tint, bool flowers)
            {
                Point = point;
                Radius = radius;
                Height = height;
                Tint = tint;
                Flowers = flowers;
            }
        }

        private static List<GrassPatch> PlanGrass()
        {
            var random = new System.Random(5428);
            var patches = new List<GrassPatch>();
            for (int i = 0; i < 1550; i++)
            {
                var point = new Vector2(Range(random,-65,65),Range(random,-94,94));
                AddGrassPatch(patches,point,random,false);
            }
            foreach (Vector4 area in activeSample?.Meadows ?? MeadowPaint)
            {
                for (int i = 0; i < 14; i++)
                {
                    var point = new Vector2(area.x+Range(random,-.66f,.66f)*area.z,
                        area.y+Range(random,-.68f,.68f)*area.w);
                    AddGrassPatch(patches,point,random,!IsSnow && i%5==0);
                }
            }
            if (activeSample==null)
                foreach (Vector2 point in GroundAccents)
                    AddGrassPatch(patches,point,random,true);
            return patches;
        }

        private static readonly Vector2[] GroundAccents =
        {
            new(-4,-21),new(-6,-20),new(-12,-14),new(12,-26),new(13,-25),
            new(10,-6),new(11,-4),new(2,5),new(3,6),new(13,10),new(-1,14),
            new(17,20),new(18,19),new(-15,-37),new(31,-24),new(20,45),new(-34,55)
        };

        private static void AddGrassPatch(List<GrassPatch> patches, Vector2 point, System.Random random, bool flowers)
        {
            Color weights = Weights(point.x,point.y);
            if (weights.g > .22f || weights.b > .18f || weights.a > .01f) return;
            if (IsSnow && random.NextDouble()>.31) return;
            float habitat = Noise(point.x*.37f,point.y*.31f);
            if (!flowers && random.NextDouble() > .045f + weights.r*.63f*Curve(.28f,.68f,habitat)) return;
            var dry = new Color(.72f,.62f,.36f).linear;
            var green = new Color(.48f,.53f,.30f).linear;
            Color tint = Color.Lerp(dry,IsSnow ? Pigment(.62f,.51f,.37f) : green,Curve(.17f,.78f,weights.r))
                *Range(random,.79f,1.13f);
            float size = flowers ? Range(random,1.17f,1.65f) : Range(random,.67f,1.10f);
            patches.Add(new GrassPatch(point,size*Range(random,.56f,1.25f),size*Range(random,.30f,.67f),tint,flowers));
        }

        private static void BakeGrassFeet(List<GrassPatch> patches,Color32[] pixels,int size)
        {
            foreach (GrassPatch patch in patches)
                StampShadow(pixels,size,patch.Point,patch.Radius*1.17f,patch.Radius*.77f,.13f,false);
        }

        private static Mesh MakeGrass(List<GrassPatch> patches,List<BakedPebble> pebbles)
        {
            var random = new System.Random(841);
            var shape = new FacetedMesh();
            var flower = new Color(.62f,.72f,.67f).linear;
            foreach (GrassPatch patch in patches)
            {
                int count = patch.Flowers ? 30 : random.Next(12,23);
                for (int i = 0; i < count; i++)
                {
                    float angle = Range(random,0,Mathf.PI*2);
                    float radius = Mathf.Sqrt(Range(random,0,1))*patch.Radius;
                    float x = patch.Point.x + Mathf.Cos(angle)*radius;
                    float z = patch.Point.y + Mathf.Sin(angle)*radius*.70f;
                    Color weights = Weights(x,z);
                    if (weights.g > .27f || weights.b > .22f || weights.a > .01f) continue;
                    var root = new Vector3(x,Height(x,z)-.025f,z);
                    var across = new Vector3(-Mathf.Sin(angle),0,Mathf.Cos(angle));
                    var bend = new Vector3(Mathf.Cos(angle),0,Mathf.Sin(angle))*.72f + Vector3.right*.32f;
                    float length = patch.Height*Range(random,.57f,1.34f);
                    float width = length*Range(random,.086f,.16f);
                    var middle = root + Vector3.up*(length*.67f) + bend*(length*.17f);
                    var tip = root + Vector3.up*length + bend*(length*.52f);
                    Color tint = patch.Tint*Range(random,.66f,1.24f);
                    shape.Ribbon(tint,root-across*width,root+across*width,middle+across*width*.61f,
                        tip,middle-across*width*.61f);
                    if (patch.Flowers && i%6==0)
                        shape.Ribbon(flower*Range(random,.78f,1.14f),tip-across*.071f,tip-Vector3.up*.04f,
                            tip+across*.069f,tip+Vector3.up*.119f);
                }
            }
            AddSlopeDebris(shape,random,pebbles);
            AddRoadsideDetails(shape,random,pebbles);
            return shape.ToMesh("MeadowDetails");
        }

        private static void AddRoadsideDetails(FacetedMesh shape,System.Random random,List<BakedPebble> pebbles)
        {
            var pebble = new Color(.68f,.59f,.45f).linear;
            var straw = new Color(.74f,.64f,.40f).linear;
            for (int i = 0; i < 115; i++)
            {
                float z = Range(random,-89f,88f);
                float side = random.Next(2)==0 ? -1 : 1;
                if (Noise(z*.43f,side*6f)<.48f) continue;
                float x = RoadCenter(z)+side*Range(random,1.05f,2.35f);
                Color weights = Weights(x,z);
                if (weights.g>.26f || weights.b>.15f || weights.a>.01f) continue;

                int count = random.Next(4,10);
                for (int bit = 0; bit < count; bit++)
                {
                    float px=x+Range(random,-.31f,.31f), pz=z+Range(random,-.73f,.73f);
                    float height=Height(px,pz);
                    float size=Range(random,.043f,.15f);
                    var point = new Vector3(px,height+.012f,pz);
                    var outward = new Vector3(Range(random,-.7f,.7f),0,1).normalized;
                    var across = new Vector3(outward.z,0,-outward.x);
                    if (bit%3==0)
                    {
                        AddPebble(shape,pebbles,point-Vector3.up*(size*.16f),size,size*.50f,size*.33f,
                            Range(random,0,Mathf.PI*2),pebble*Range(random,.77f,1.14f));
                    }
                    else
                    {
                        shape.Ribbon(straw*Range(random,.84f,1.12f),point-across*.021f,point+across*.023f,
                            point+outward*(size*2.4f)+Vector3.up*.055f);
                    }
                }
            }
        }

        private static void AddSlopeDebris(FacetedMesh shape,System.Random random,List<BakedPebble> pebbles)
        {
            var gravel = new Color(.63f,.55f,.42f).linear;
            var shrub = new Color(.34f,.45f,.30f).linear;
            for (int i = 0; i < 670; i++)
            {
                float x = Range(random,-47,46);
                float z = Range(random,-61,77);
                float ridge = Ridge(x,z);
                Color weight = Weights(x,z);
                if (ridge < .92f || ridge > 1.25f || weight.g > .22f || weight.a > .01f) continue;
                float scatter = Noise(x*.48f,z*.41f);
                if (scatter < .47f) continue;
                var point = new Vector3(x,Height(x,z)-.055f,z);
                int count = random.Next(2,7);
                for (int pebble = 0; pebble < count; pebble++)
                {
                    float dx = Range(random,-.70f,.70f), dz = Range(random,-.58f,.58f);
                    float radius = Range(random,.065f,.29f);
                    AddPebble(shape,pebbles,new Vector3(x+dx,Height(x+dx,z+dz)-.075f,z+dz),
                        radius,radius*.58f,radius*.62f,Range(random,0,6.28f),gravel*Range(random,.78f,1.20f));
                }
                if (scatter < .66f) continue;
                for (int leaf = 0; leaf < 7; leaf++)
                {
                    float angle = leaf*.91f;
                    var outwards = new Vector3(Mathf.Cos(angle),0,Mathf.Sin(angle));
                    var across = new Vector3(-outwards.z,0,outwards.x);
                    float length = Range(random,.43f,.81f);
                    var center = point+Vector3.up*(length*.41f)+outwards*(length*.45f);
                    var tip = point + outwards*length + Vector3.up*(length*.51f);
                    shape.Ribbon(shrub*Range(random,.76f,1.24f),point,center+across*.12f,tip,center-across*.11f);
                }
            }
        }
    }
}
