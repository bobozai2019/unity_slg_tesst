using System.Collections.Generic;
using UnityEngine;

namespace Sanguo.Editor
{
    public static partial class AutumnFoothillsBuilder
    {
        private static Color Pigment(float r,float g,float b) => new Color(r,g,b).linear;

        private static Mesh MakeBiomeScenery(List<TreePlacement> trees,List<BakedPebble> pebbles)
        {
            var shape=new FacetedMesh(sharedFacets:true);
            var random=new System.Random(IsSnow ? 4059 : 3198);
            Color stone=IsSnow ? Pigment(.57f,.55f,.55f) : Pigment(.59f,.54f,.45f);
            foreach (TreePlacement tree in trees)
                AddBiomeTree(shape,random,tree,Height(tree.Point.x,tree.Point.y));

            for (int i=0;i<260;i++)
            {
                float x=Range(random,-59,59),z=Range(random,-90,90);
                Color weights=Weights(x,z);
                if (weights.g>.21f || weights.a>.49f || (new Vector2(x,z)-FortLocation).sqrMagnitude<35f) continue;
                if ((IsRiceCountry || IsOasis ? BiomeShore(x,z)>2.8f : Creek(x,z)>4.7f)
                    && (Ridge(x,z)>1.16f || random.NextDouble()<.35)) continue;
                float size=Range(random,.16f,.92f),angle=Range(random,0,6.28f);
                var pos=new Vector3(x,Height(x,z)-.09f,z);
                AddPebble(shape,pebbles,pos,size,size*.49f,size*.78f,angle,stone*Range(random,.8f,1.2f));
                if (IsSnow && size>.33f)
                    shape.Ring(pos+Vector3.up*(size*.69f),size*.58f,size*.46f,size*.13f,5,angle,Pigment(.94f,.92f,.93f));
            }
            AddBiomeBankAndFieldClusters(shape,pebbles,stone);
            if (IsRiceCountry || IsOasis) AddSeasonalReedBeds(shape);
            else if (IsSnow) AddCreekIce(shape);
            else AddBambooStands(shape);
            return shape.ToMesh("AutumnGroves");
        }

        private static void AddBiomeTree(FacetedMesh shape,System.Random random,TreePlacement tree,float height)
        {
            if (IsRiceCountry || IsOasis)
            {
                AddSeasonalTree(shape,tree,height,false);
                return;
            }
            float h = tree.Height;
            var root = new Vector3(tree.Point.x,height-.10f,tree.Point.y);
            Color bark = Pigment(.36f,.25f,.17f);
            shape.Ring(root,h*.061f,h*.027f,h*.67f,6,tree.Rotation,bark);
            if (IsSnow)
            {
                Color needles=Pigment(.29f,.38f,.35f)*Range(random,.85f,1.2f);
                Color snow=Pigment(.93f,.91f,.93f);
                for (int level=0;level<4;level++)
                {
                    float radius=h*(.26f-.052f*level);
                    float y=h*(.19f+.17f*level);
                    var bottom=root+Vector3.up*y;
                    float angle=tree.Rotation+level*.18f;
                    shape.Ring(bottom,radius,radius*.09f,h*.36f,7,angle,needles*(1+level*.06f));
                    for (int face=0;face<7;face++)
                    {
                        if (level<3 && (face+level+tree.ColorIndex)%5==0) continue;
                        int next=(face+1)%7;
                        float a=angle+face*2*Mathf.PI/7,b=angle+next*2*Mathf.PI/7;
                        var d0=new Vector3(Mathf.Cos(a),0,Mathf.Sin(a));
                        var d1=new Vector3(Mathf.Cos(b),0,Mathf.Sin(b));
                        float edge0=.23f+.087f*((face+level*2+tree.ColorIndex)%5);
                        float edge1=.23f+.087f*((next+level*2+tree.ColorIndex)%5);
                        float crown=level==3 ? .99f : .88f;
                        Vector3 OnCone(Vector3 dir,float t) => bottom+dir*(radius*(1-.91f*t)+.016f)
                            + Vector3.up*(h*.36f*t+.015f);
                        shape.SharedFacet(snow,OnCone(d0,edge0),OnCone(d0,crown),OnCone(d1,crown),OnCone(d1,edge1));
                    }
                }
            }
            else
            {
                Color leaf=tree.ColorIndex==4 ? Pigment(.64f,.48f,.22f) :
                    Color.Lerp(Pigment(.25f,.42f,.29f),Pigment(.56f,.59f,.24f),tree.ColorIndex/3f);
                leaf*=Range(random,.89f,1.11f);
                for (int lobe=0;lobe<6;lobe++)
                {
                    float a=tree.Rotation+lobe*1.26f;
                    var offset=new Vector3(Mathf.Cos(a),0,Mathf.Sin(a))*h*Range(random,.10f,.30f);
                    var basePoint=root+offset+Vector3.up*(h*Range(random,.52f,.73f));
                    float spread=h*Range(random,.16f,.28f);
                    shape.Ring(basePoint,spread*.57f,spread,h*.095f,6,a,leaf*.84f,cap:false);
                    var crown=basePoint+Vector3.up*(h*.095f);
                    shape.Ring(crown,spread,spread*.61f,h*.115f,6,a,leaf*Range(random,.98f,1.23f),cap:false);
                    shape.Ring(crown+Vector3.up*(h*.115f),spread*.61f,spread*.14f,h*.055f,6,a,leaf*1.14f);
                }
            }
        }

        private static void AddDistantBiomeTree(FacetedMesh shape,TreePlacement tree,float height)
        {
            if (IsRiceCountry || IsOasis)
            {
                AddSeasonalTree(shape,tree,height,true);
                return;
            }
            float h = tree.Height;
            float angle = tree.Rotation;
            var root = new Vector3(tree.Point.x,height-.10f,tree.Point.y);
            shape.Ring(root,h*.061f,h*.028f,h*.67f,4,angle,Pigment(.36f,.25f,.17f),cap:false);
            if (IsSnow)
            {
                Color needles = Pigment(.29f,.38f,.35f)*(1f+tree.ColorIndex*.035f);
                Color snow = Pigment(.93f,.91f,.93f);
                for (int level=0;level<3;level++)
                {
                    var basePoint = root+Vector3.up*(h*(.20f+.215f*level));
                    float radius = h*(.264f-.065f*level);
                    float section = h*(level==2 ? .38f : .34f);
                    shape.Ring(basePoint,radius,radius*.46f,section*.56f,5,angle,needles,cap:false);
                    shape.Ring(basePoint+Vector3.up*(section*.56f),radius*.46f,radius*.06f,section*.44f,5,angle,snow);
                }
                return;
            }

            Color leaf = tree.ColorIndex==4 ? Pigment(.64f,.48f,.22f) :
                Color.Lerp(Pigment(.25f,.42f,.29f),Pigment(.56f,.59f,.24f),tree.ColorIndex/3f);
            for (int lobe=0;lobe<3;lobe++)
            {
                float a = angle+lobe*Mathf.PI*2f/3f;
                var point = root+new Vector3(Mathf.Cos(a)*.19f,.57f+.035f*lobe,Mathf.Sin(a)*.19f)*h;
                float width = h*(.235f+.02f*(lobe%2));
                shape.Ring(point,width*.69f,width,h*.11f,5,a,leaf*.91f,cap:false);
                shape.Ring(point+Vector3.up*h*.11f,width,width*.19f,h*.13f,5,a,leaf*1.14f);
            }
        }

        private static void AddBiomeBankAndFieldClusters(FacetedMesh shape,List<BakedPebble> pebbles,Color stone)
        {
            var random = new System.Random(IsSnow ? 28741 : 15947);
            var centers = new List<Vector2>();
            var foliage = Pigment(.43f,.52f,.27f);
            for (int i=0;i<220;i++)
            {
                bool bank = i<148 && !IsOasis;
                float z = Range(random,-91f,91f);
                float x = bank
                    ? (IsRiceCountry && i%4>=2 ? RiceSecondChannel(z) : CreekAxisAt(z))+
                        (i%2==0 ? -1f : 1f)*((IsRiceCountry ? RiceChannelWidth(z) : BiomeCreekHalfWidth(z))+Range(random,.26f,1.56f))
                    : Range(random,-62f,62f);
                var point = new Vector2(x,z);
                if (!CanPlaceBiomeDressing(point) || centers.Exists(center=>(center-point).sqrMagnitude<(bank ? 7.2f : 44f)))
                    continue;
                centers.Add(point);
                float mainSize = bank ? Range(random,.51f,1.15f) : Range(random,.63f,1.39f);
                int count = random.Next(3,7);
                for (int item=0;item<count;item++)
                {
                    float angle = Range(random,0f,2f*Mathf.PI);
                    float radius = item==0 ? 0f : Range(random,.59f,1.87f);
                    Vector2 position = point+new Vector2(Mathf.Cos(angle),Mathf.Sin(angle))*radius;
                    if (!CanPlaceBiomeDressing(position)) continue;
                    float size = item==0 ? mainSize : mainSize*Range(random,.13f,.53f);
                    var root = new Vector3(position.x,Height(position.x,position.y)-size*.12f,position.y);
                    AddPebble(shape,pebbles,root,size,size*.56f,size*.81f,angle,stone*Range(random,.83f,1.16f));
                    if (IsSnow && size>.36f)
                        shape.Ring(root+Vector3.up*(size*.68f),size*.66f,size*.51f,size*.16f,5,angle,Pigment(.93f,.89f,.875f));
                    if (!IsSnow && item==0 && random.NextDouble()<.64)
                        AddGroundPlant(shape,random,root+Vector3.up*(size*.12f),foliage);
                }
            }
        }

        private static bool CanPlaceBiomeDressing(Vector2 point)
        {
            Color weights = Weights(point.x,point.y);
            return weights.g<.14f && weights.b<.35f && weights.a<.49f
                && (!IsRiceCountry || !InRicePaddy(point))
                && (point-FortLocation).sqrMagnitude>68f;
        }

        private static void AddBambooStands(FacetedMesh shape)
        {
            var random=new System.Random(561);
            Color stem=Pigment(.49f,.57f,.24f), leaf=Pigment(.56f,.66f,.29f);
            foreach (float z in new[] {-37f,-22f,6f,19f,32f,57f,-61f})
            {
                float x=CreekAxisAt(z)+(z>0 ? 4.45f : -4.2f);
                for (int i=0;i<14;i++)
                {
                    float px=x+Range(random,-1.3f,1.3f),pz=z+Range(random,-1.52f,1.52f);
                    if (BiomeRoadDistance(px,pz)<1.8f || Creek(px,pz)<2.45f) continue;
                    var root=new Vector3(px,Height(px,pz)-.03f,pz);
                    float h=Range(random,1.6f,3.9f);
                    shape.Ring(root,.051f,.026f,h,5,i*.54f,stem*Range(random,.79f,1.22f));
                    for (int l=0;l<4;l++)
                    {
                        float a=i*2.4f+l*1.58f;
                        var dir=new Vector3(Mathf.Cos(a),0,Mathf.Sin(a));
                        var across=new Vector3(-dir.z,0,dir.x);
                        var origin=root+Vector3.up*(h*(.63f+.10f*l));
                        float spread=Range(random,.44f,.93f);
                        shape.Ribbon(leaf*Range(random,.76f,1.2f),origin,origin+dir*spread*.52f+across*.13f,
                            origin+dir*spread-Vector3.up*.12f,origin+dir*spread*.43f-across*.10f);
                    }
                }
            }
        }

        private static void AddCreekIce(FacetedMesh shape)
        {
            var random=new System.Random(9731);
            for (int i=0;i<91;i++)
            {
                float z=Range(random,-89,88);
                float side=i%2==0 ? 1f : -1f;
                float width=BiomeCreekHalfWidth(z);
                float x=CreekAxisAt(z)+side*width*Range(random,.23f,.92f);
                float radius=Range(random,.20f,.57f);
                shape.Ring(new Vector3(x,Height(x,z)+.025f,z),radius,radius*.89f,.077f,6,i*.4f,
                    Pigment(.72f,.82f,.88f)*Range(random,.84f,1.18f));
            }
        }

        private static Mesh MakeBiomeLandmarks()
        {
            var shape=new FacetedMesh();
            if (IsRiceCountry || IsOasis)
            {
                AddSeasonalLandmarks(shape);
                return shape.ToMesh("BiomeLandmarks");
            }
            if (IsSnow)
            {
                AddWatchtower(shape,BiomeRoadCenter(24)-3.4f,24);
                AddWatchtower(shape,BiomeRoadCenter(24)+3.4f,24);
            }
            else AddCreekBridge(shape);
            AddSoldiers(shape,new Vector2(IsSnow ? -11 : -24, -6),3,2);
            AddSoldiers(shape,new Vector2(13,-23),3,2);
            AddSoldiers(shape,new Vector2(IsSnow ? 28 : 11, 13),3,2);
            return shape.ToMesh("BiomeLandmarks");
        }

        private static void AddCreekBridge(FacetedMesh shape)
        {
            float z=-5f;
            float x=CreekAxisAt(z);
            for (int i=0;i<4;i++) { z=BridgeZ(x); x=CreekAxisAt(z); }
            Color timber=Pigment(.60f,.43f,.27f), rail=Pigment(.39f,.26f,.16f);
            float endY=Mathf.Max(Height(x-3.4f,z),Height(x+3.4f,z))+.09f;
            for (int i=-9;i<=9;i++)
            {
                float along=i*.39f;
                float y=endY+.52f*(1-Mathf.Pow(along/3.55f,2));
                shape.Box(new Vector3(x+along,y,z),new Vector3(.38f,.16f,2.65f),timber*(.91f+(i+9)%4*.055f));
                if (i%3!=0) continue;
                foreach (float side in new[] {-1f,1f})
                    shape.Box(new Vector3(x+along,y,z+side*1.27f),new Vector3(.15f,.86f,.15f),rail);
            }
            foreach (float side in new[] {-1f,1f})
            {
                shape.Box(new Vector3(x,endY+.61f,z+side*1.27f),new Vector3(7.2f,.13f,.13f),rail);
                shape.Box(new Vector3(x+side*2.76f,endY-.43f,z),new Vector3(.72f,.52f,2.82f),Pigment(.54f,.48f,.39f));
            }
        }

        private static void AddWatchtower(FacetedMesh shape,float x,float z)
        {
            var basePoint=new Vector3(x,Height(x,z),z);
            Color wood=Pigment(.47f,.34f,.25f), snow=Pigment(.91f,.88f,.89f);
            foreach (float dx in new[] {-.78f,.78f})
                foreach (float dz in new[] {-.72f,.72f})
                    shape.Box(basePoint+new Vector3(dx,-.1f,dz),new Vector3(.20f,2.9f,.20f),wood);
            shape.Box(basePoint+Vector3.up*2.66f,new Vector3(2f,.21f,1.92f),wood);
            shape.Roof(basePoint+Vector3.up*3.18f,2.52f,2.1f,.85f,snow,wood);
            shape.Box(basePoint+Vector3.up*3.9f,new Vector3(.072f,1.02f,.072f),wood);
            Vector3 flag=basePoint+Vector3.up*4.72f;
            shape.Ribbon(Pigment(.64f,.31f,.23f),flag,flag+new Vector3(.92f,-.12f,0),flag+new Vector3(.08f,-.44f,0));
            float direction=x<BiomeRoadCenter(z) ? -1f : 1f;
            for(int i=1;i<7;i++)
            {
                float px=x+direction*(.88f+i*.37f);
                shape.Ring(new Vector3(px,Height(px,z)-.06f,z),.14f,.024f,1.35f,5,i*.64f,wood);
            }
        }

        private static void AddSoldiers(FacetedMesh shape,Vector2 center,int columns,int rows)
        {
            Color cloth=IsSnow ? Pigment(.38f,.32f,.30f) : Pigment(.50f,.25f,.19f);
            Color armor=Pigment(.28f,.29f,.28f),wood=Pigment(.50f,.39f,.27f);
            Color spearTip=Pigment(.78f,.79f,.73f),face=Pigment(.72f,.53f,.38f);
            for (int row=0;row<rows;row++)
                for (int col=0;col<columns;col++)
                {
                    float x=center.x+(col-(columns-1)*.5f)*.92f,z=center.y+row*1.01f+col*.16f;
                    var p=new Vector3(x,Height(x,z),z);
                    shape.Box(p+Vector3.left*.11f,new Vector3(.14f,.54f,.17f),armor);
                    shape.Box(p+Vector3.right*.11f,new Vector3(.14f,.51f,.17f),armor);
                    shape.Ring(p+Vector3.up*.49f,.27f,.19f,.51f,6,.2f,cloth);
                    shape.Ring(p+Vector3.up*.78f,.235f,.20f,.27f,6,.2f,armor);
                    shape.Ring(p+Vector3.up*1.02f,.13f,.10f,.25f,6,.2f,face);
                    shape.Ring(p+Vector3.up*1.17f,.145f,.055f,.18f,6,.2f,spearTip);
                    var pole=p+new Vector3(.32f,.14f,-.10f);
                    shape.Ring(pole,.026f,.021f,1.75f,4,0,wood);
                    shape.Ring(pole+Vector3.up*1.73f,.054f,.003f,.23f,4,0,spearTip);
                }
        }
    }
}
