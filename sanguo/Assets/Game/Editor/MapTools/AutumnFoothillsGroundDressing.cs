using System;
using System.Collections.Generic;
using UnityEngine;

namespace Sanguo.Editor
{
    public static partial class AutumnFoothillsBuilder
    {
        private enum GroundCover { Scree, Litter }

        private readonly struct GroundPatch
        {
            public readonly Vector2 Center;
            public readonly float Radius;
            public readonly float Density;
            public readonly GroundCover Cover;

            public GroundPatch(Vector2 center,float radius,float density,GroundCover cover)
            {
                Center = center;
                Radius = radius;
                Density = density;
                Cover = cover;
            }
        }

        private static List<GroundPatch> PlanGroundDressing(List<TreePlacement> trees)
        {
            var random = new System.Random(8064);
            var patches = new List<GroundPatch>();
            foreach (TreePlacement tree in trees)
            {
                Vector2 point = tree.Point;
                Color weights = Weights(point.x,point.y);
                if (weights.b>.38f || weights.g>.13f || weights.a>.49f) continue;
                if (IsSnow && random.NextDouble()>.14) continue;
                bool deciduous = tree.ColorIndex>=2;
                if (!deciduous && random.NextDouble()>.36) continue;
                float radius = Range(random,.75f,1.55f)+tree.Height*.15f;
                patches.Add(new GroundPatch(point+new Vector2(.24f,-.16f),radius,
                    deciduous ? Range(random,.41f,.71f) : Range(random,.27f,.43f),GroundCover.Litter));
                if (deciduous && random.NextDouble()>.66)
                {
                    float angle = Range(random,0,Mathf.PI*2);
                    Vector2 offset = new Vector2(Mathf.Cos(angle),Mathf.Sin(angle))*Range(random,1.3f,2.4f);
                    patches.Add(new GroundPatch(point+offset,radius*.56f,Range(random,.25f,.47f),GroundCover.Litter));
                }
            }

            if (activeSample!=null)
            {
                foreach (Vector4 ridge in activeSample.Ridges)
                    AddTalus(patches,random,new Vector2(ridge.x,ridge.y),new Vector2(ridge.z,ridge.w),19,false);
                return patches;
            }
            AddTalus(patches,random,new Vector2(-9,6),new Vector2(10,14),29,true);
            AddTalus(patches,random,new Vector2(-34,38),new Vector2(13,18),24,false);
            AddTalus(patches,random,new Vector2(14,59),new Vector2(13,12),20,false);
            AddTalus(patches,random,new Vector2(24,-54),new Vector2(12,16),20,false);
            return patches;
        }

        private static void AddTalus(List<GroundPatch> patches,System.Random random,Vector2 center,Vector2 radii,
            int sections,bool main)
        {
            for (int section = 0; section < sections; section++)
            {
                float angle = (section+Range(random,-.36f,.36f))*2*Mathf.PI/sections;
                var radial = new Vector2(Mathf.Cos(angle)*radii.x,Mathf.Sin(angle)*radii.y);
                radial.x -= radial.y*.22f;
                Vector2 point = PointOnRidge(center,radial,Range(random,.97f,1.11f),main);
                Color weights = Weights(point.x,point.y);
                if (weights.g>.20f || weights.a>.49f) continue;
                float radius = Range(random,.71f,2.05f);
                patches.Add(new GroundPatch(point,radius,Range(random,.44f,.76f),GroundCover.Scree));
                if (random.NextDouble()>.58)
                {
                    Vector2 drift = point+radial.normalized*Range(random,1.18f,2.56f);
                    patches.Add(new GroundPatch(drift,radius*.66f,Range(random,.24f,.43f),GroundCover.Scree));
                }
            }
        }

        private static Texture2D MakeDressingMask(List<GroundPatch> patches,List<BakedPebble> pebbles)
        {
            const int size=1024;
            var texture = new Texture2D(size,size,TextureFormat.RGBA32,false,true)
            {
                name = "GroundDressing",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            var pixels=new Color32[size*size];
            foreach (GroundPatch patch in patches)
            {
                Vector2 center=patch.Center;
                float extent=patch.Radius*1.24f;
                int minX=Mathf.Max(0,Mathf.FloorToInt(((center.x-extent)/MapSize+.5f)*size));
                int maxX=Mathf.Min(size-1,Mathf.CeilToInt(((center.x+extent)/MapSize+.5f)*size));
                int minZ=Mathf.Max(0,Mathf.FloorToInt(((center.y-extent)/MapDepth+.5f)*size));
                int maxZ=Mathf.Min(size-1,Mathf.CeilToInt(((center.y+extent)/MapDepth+.5f)*size));
                for (int z=minZ;z<=maxZ;z++)
                    for (int x=minX;x<=maxX;x++)
                    {
                        var point=new Vector2(((x+.5f)/size-.5f)*MapSize,((z+.5f)/size-.5f)*MapDepth);
                        float brokenEdge=(Noise(point.x*2.21f,point.y*1.90f)-.5f)*.42f;
                        float distance=(point-center).magnitude/patch.Radius+brokenEdge;
                        byte density=(byte)Mathf.RoundToInt(255*patch.Density*(1-Curve(.20f,1.02f,distance)));
                        int index=z*size+x;
                        if (patch.Cover==GroundCover.Scree)
                            pixels[index].r=Math.Max(pixels[index].r,density);
                        else
                            pixels[index].g=Math.Max(pixels[index].g,density);
                    }
            }
            BakePebbles(pebbles,pixels,size);
            texture.SetPixels32(pixels);
            texture.Apply();
            return texture;
        }

        private static Mesh MakeLowCover(List<GroundPatch> patches,List<BakedPebble> pebbles)
        {
            var random=new System.Random(277);
            var shape=new FacetedMesh();
            var shale=new Color(.62f,.53f,.43f).linear;
            var ochreLeaf=new Color(.74f,.53f,.25f).linear;
            var rustLeaf=new Color(.60f,.34f,.18f).linear;
            var groundPlant=new Color(.38f,.49f,.30f).linear;
            foreach (GroundPatch patch in patches)
            {
                int count=patch.Cover==GroundCover.Scree ? random.Next(7,15) : random.Next(7,17);
                for (int item=0;item<count;item++)
                {
                    float angle=Range(random,0,2*Mathf.PI);
                    float radius=Mathf.Sqrt(Range(random,0,1))*patch.Radius;
                    var radial=new Vector2(Mathf.Cos(angle),Mathf.Sin(angle));
                    Vector2 point=patch.Center+radial*radius;
                    Color weights=Weights(point.x,point.y);
                    if (weights.g>.20f || weights.a>.49f || weights.b>.20f) continue;
                    var root=new Vector3(point.x,Height(point.x,point.y),point.y);

                    if (patch.Cover==GroundCover.Scree)
                    {
                        float size=Range(random,.065f,.30f)*Mathf.Lerp(.71f,1.22f,patch.Density);
                        AddPebble(shape,pebbles,root-Vector3.up*(size*.18f),size,size*Range(random,.32f,.63f),
                            size*Range(random,.37f,.91f),angle,shale*Range(random,.73f,1.19f));
                    }
                    else if (item==0 && patch.Density>.51f)
                    {
                        AddGroundPlant(shape,random,root,groundPlant*Range(random,.75f,1.13f));
                    }
                    else
                    {
                        var direction=new Vector3(radial.x,0,radial.y);
                        var across=new Vector3(radial.y,0,-radial.x);
                        float length=Range(random,.15f,.31f);
                        float width=length*Range(random,.24f,.43f);
                        var center=root+Vector3.up*Range(random,.035f,.062f);
                        var sides=center+direction*length*.25f;
                        Color tint=Color.Lerp(ochreLeaf,rustLeaf,Range(random,0,.96f))*Range(random,.77f,1.13f);
                        shape.Ribbon(tint,center-direction*length*.62f,sides+across*width,
                            center+direction*length*.61f+Vector3.up*.021f,sides-across*width);
                    }
                }
            }
            return shape.ToMesh("AutumnLowCover");
        }

        private static void AddGroundPlant(FacetedMesh shape,System.Random random,Vector3 root,Color tint)
        {
            float start=Range(random,0,2*Mathf.PI);
            int blades=random.Next(5,9);
            for (int i=0;i<blades;i++)
            {
                float angle=start+i*2*Mathf.PI/blades;
                var along=new Vector3(Mathf.Cos(angle),0,Mathf.Sin(angle));
                var across=new Vector3(-along.z,0,along.x);
                float length=Range(random,.34f,.68f);
                float height=length*Range(random,.31f,.53f);
                var shoulder=root+along*length*.42f+Vector3.up*height*.71f;
                var tip=root+along*length+Vector3.up*height;
                var breakPoint=Vector3.Lerp(shoulder,tip,.49f);
                shape.Ribbon(tint*Range(random,.79f,1.14f),root-across*.025f,shoulder-across*.082f,
                    breakPoint-across*.078f,tip,breakPoint+across*.055f,shoulder+across*.077f);
            }
        }
    }
}
