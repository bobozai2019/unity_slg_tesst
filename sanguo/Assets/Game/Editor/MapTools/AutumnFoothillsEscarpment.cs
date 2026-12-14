using System;
using UnityEngine;

namespace Sanguo.Editor
{
    public static partial class AutumnFoothillsBuilder
    {
        private static Mesh MakeEscarpmentRocks()
        {
            var shape = new FacetedMesh();
            var random = new System.Random(4516);
            AddEscarpment(shape,random,new Vector2(-9,6),new Vector2(10,14),21,true);
            AddEscarpment(shape,random,new Vector2(-34,38),new Vector2(13,18),22,false);
            AddEscarpment(shape,random,new Vector2(14,59),new Vector2(13,12),17,false);
            AddEscarpment(shape,random,new Vector2(24,-54),new Vector2(12,16),16,false);
            return shape.ToMesh("AutumnEscarpments");
        }

        private static void AddEscarpment(FacetedMesh shape,System.Random random,Vector2 center,Vector2 radii,
            int count,bool main)
        {
            var sandstone = IsSnow ? Pigment(.62f,.57f,.56f) : new Color(.64f,.48f,.34f).linear;
            var greyRock = IsSnow ? Pigment(.52f,.52f,.55f) : new Color(.59f,.53f,.44f).linear;
            if (IsOasis)
            {
                sandstone = Pigment(.73f,.49f,.33f);
                greyRock = Pigment(.65f,.47f,.36f);
            }
            for (int section = 0; section < count; section++)
            {
                float angle = (section+Range(random,-.26f,.26f))*2*Mathf.PI/count;
                var radial = new Vector2(Mathf.Cos(angle)*radii.x,Mathf.Sin(angle)*radii.y);
                radial.x -= radial.y*.22f;
                Vector2 outward = radial.normalized;
                Vector2 tangent = new Vector2(-outward.y,outward.x);
                Vector2 basePoint = PointOnRidge(center,radial,Range(random,.92f,.99f),main);
                Vector2 topPoint = PointOnRidge(center,radial,Range(random,.63f,.77f),main);
                if ((activeSample==null && (Ramp(topPoint.x,topPoint.y)>.09f || Ramp(basePoint.x,basePoint.y)>.04f)) ||
                    Weights(basePoint.x,basePoint.y).g > .24f ||
                    (activeSample!=null && (BiomeShore(basePoint.x,basePoint.y)<.77f ||
                    BiomeShore(topPoint.x,topPoint.y)<.48f)))
                    continue;

                float bottom = Height(basePoint.x,basePoint.y)-Range(random,.28f,.57f);
                float top = Height(topPoint.x,topPoint.y)+Range(random,.08f,.40f);
                if (activeSample!=null)
                    top = Mathf.Min(top, bottom+3.4f);
                if (top-bottom < .82f) continue;
                float width = Range(random,.90f,1.65f);
                float depth = Range(random,.74f,1.31f);
                Color tint = Color.Lerp(sandstone,greyRock,Range(random,.02f,.38f))*Range(random,.84f,1.12f);
                AddRockPrism(shape,random,basePoint,bottom,topPoint,top,tangent,outward,width,depth,tint);

                if (random.NextDouble() > .68f) continue;
                Vector2 toe = basePoint+outward*Range(random,.72f,1.36f)+tangent*Range(random,-.65f,.65f);
                if (Weights(toe.x,toe.y).g > .18f) continue;
                float toeHeight = Height(toe.x,toe.y);
                float topHeight = toeHeight+Range(random,.42f,1.10f);
                AddRockPrism(shape,random,toe,toeHeight-.16f,toe-outward*.21f,topHeight,tangent,outward,
                    width*.49f,depth*.74f,tint*Range(random,.92f,1.07f));
            }
        }

        private static Vector2 PointOnRidge(Vector2 center,Vector2 radial,float distance,bool main)
        {
            float lower = .18f, upper = 1.4f;
            for (int sample = 0; sample < 11; sample++)
            {
                float mid = (lower+upper)*.5f;
                Vector2 point = center+radial*mid;
                float actual = main ? MainEscarpmentDistance(point.x,point.y) : Ridge(point.x,point.y);
                if (actual < distance) lower = mid;
                else upper = mid;
            }
            return center+radial*((lower+upper)*.5f);
        }

        private static void AddRockPrism(FacetedMesh shape,System.Random random,Vector2 basePoint,float baseHeight,
            Vector2 topPoint,float topHeight,Vector2 tangent,Vector2 outward,float width,float depth,Color tint)
        {
            var contour = new[]
            {
                new Vector2(-.85f,.48f), new Vector2(-.99f,-.29f), new Vector2(-.37f,-.73f),
                new Vector2(.62f,-.65f), new Vector2(1f,-.06f), new Vector2(.57f,.55f)
            };
            var lower = new Vector3[contour.Length];
            var shoulder = new Vector3[contour.Length];
            var upper = new Vector3[contour.Length];
            for (int i = 0; i < contour.Length; i++)
            {
                Vector2 offset = tangent*(contour[i].x*width)+outward*(contour[i].y*depth);
                Vector2 foot = basePoint+offset;
                Vector2 mid = Vector2.Lerp(basePoint,topPoint,.59f)+offset*Range(random,.76f,.96f);
                Vector2 cap = topPoint+offset*Range(random,.56f,.83f);
                lower[i] = new Vector3(foot.x,baseHeight+Range(random,-.21f,.12f),foot.y);
                shoulder[i] = new Vector3(mid.x,Mathf.Lerp(baseHeight,topHeight,Range(random,.57f,.79f)),mid.y);
                upper[i] = new Vector3(cap.x,topHeight+Range(random,-.26f,.23f),cap.y);
            }
            for (int i = 0; i < contour.Length; i++)
            {
                int next = (i+1)%contour.Length;
                Color face = tint*Range(random,.84f,1.16f);
                shape.RockFace(face*.90f,lower[next],shoulder[next],shoulder[i],lower[i]);
                shape.RockFace(face,shoulder[next],upper[next],upper[i],shoulder[i]);
                shape.RockFace((IsSnow ? Pigment(.95f,.91f,.92f) : tint)*Range(random,1.01f,1.10f),
                    new Vector3(topPoint.x,topHeight-.10f,topPoint.y),upper[i],upper[next]);
            }
        }
    }
}
