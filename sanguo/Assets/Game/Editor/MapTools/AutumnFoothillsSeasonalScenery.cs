using UnityEngine;

namespace Sanguo.Editor
{
    public static partial class AutumnFoothillsBuilder
    {
        private static void AddSeasonalTree(FacetedMesh shape,TreePlacement tree,float height,bool distant)
        {
            float h=tree.Height, angle=tree.Rotation;
            var root=new Vector3(tree.Point.x,height-.06f,tree.Point.y);
            float shore=BiomeShore(tree.Point.x,tree.Point.y);
            Color bark=Pigment(.40f,.28f,.17f);
            shape.Ring(root,h*.067f,h*.032f,h*.68f,distant?4:6,angle,bark,cap:false);
            if (IsOasis)
            {
                Color leaf=tree.ColorIndex%2==0 ? Pigment(.70f,.62f,.26f) : Pigment(.53f,.54f,.27f);
                int spires=distant?1:3;
                for (int i=0;i<spires;i++)
                {
                    float phase=angle+i*2.4f;
                    Vector3 offset=new Vector3(Mathf.Cos(phase)*.096f,.38f+i*.035f,Mathf.Sin(phase)*.096f)*h;
                    float width=h*(i==0 ? .156f : .098f);
                    shape.Ring(root+offset,width*.6f,width,h*.195f,5,phase,leaf*.89f,cap:false);
                    shape.Ring(root+offset+Vector3.up*h*.195f,width,width*.055f,h*(.39f-i*.066f),5,phase,leaf);
                }
                return;
            }
            if (shore<5.3f)
            {
                Color leaf=Pigment(.54f,.56f,.28f);
                int lobes=distant?3:6;
                for (int i=0;i<lobes;i++)
                {
                    float phase=angle+i*Mathf.PI*2f/lobes;
                    Vector3 radial=new Vector3(Mathf.Cos(phase),0,Mathf.Sin(phase));
                    Vector3 across=new Vector3(-radial.z,0,radial.x);
                    Vector3 center=root+Vector3.up*h*(.76f+i%2*.049f)+radial*h*.15f;
                    shape.Ring(center,h*.135f,h*.064f,h*.145f,5,phase,leaf*(.90f+i%3*.068f));
                    shape.Ribbon(leaf*.94f,center+radial*h*.09f-across*h*.055f,
                        center+radial*h*.09f+across*h*.063f,center+radial*h*.21f-Vector3.up*h*.30f);
                    if (!distant)
                        shape.Ribbon(leaf*.82f,center+across*h*.07f,
                            center+across*h*.13f+radial*h*.04f,center+radial*h*.13f+across*h*.11f-Vector3.up*h*.245f);
                }
                return;
            }

            Color needles=tree.ColorIndex switch
            {
                0 => Pigment(.29f,.42f,.31f),
                1 => Pigment(.35f,.48f,.33f),
                2 => Pigment(.77f,.58f,.24f),
                3 => Pigment(.67f,.43f,.26f),
                _ => Pigment(.42f,.50f,.30f)
            };
            int levelCount=distant?2:4;
            for (int i=0;i<levelCount;i++)
            {
                float p=i/(float)(levelCount-1);
                float radius=h*Mathf.Lerp(.273f,.089f,p);
                Vector3 section=root+Vector3.up*h*Mathf.Lerp(.20f,.72f,p);
                shape.Ring(section,radius,.026f,h*Mathf.Lerp(.51f,.29f,p),distant?5:7,angle+i*.27f,needles*(.89f+p*.23f));
            }
        }

        private static void AddSeasonalReedBeds(FacetedMesh shape)
        {
            var random=new System.Random(IsOasis ? 47082 : 89604);
            Color reed=Pigment(.48f,.53f,.29f);
            Color wheat=Pigment(.79f,.72f,.48f);
            for (int i=0;i<(IsOasis?34:136);i++)
            {
                float z=IsOasis ? OasisPool.y+Range(random,-9.3f,9.3f) : Range(random,-75f,75f);
                float x;
                if (IsOasis)
                {
                    float span=Mathf.Sqrt(Mathf.Clamp01(1f-Mathf.Pow((z-OasisPool.y)/OasisPool.w,2f)))*OasisPool.z;
                    x=OasisPool.x+(i%2==0 ? -1f : 1f)*(span+Range(random,.25f,1.5f));
                }
                else
                {
                    bool branch=i%4>=2;
                    float axis=branch?RiceSecondChannel(z):CreekAxisAt(z);
                    float width=branch?RiceSecondary.z+RiceSecondary.w*Mathf.Sin(z*.11f):RiceChannelWidth(z);
                    x=axis+(i%2==0 ? -1f : 1f)*(width+Range(random,.4f,1.55f));
                }
                if (BiomeShore(x,z)<.2f || BiomeShore(x,z)>2.9f || BiomeRoadDistance(x,z)<2.35f) continue;
                for (int reedIndex=0;reedIndex<9;reedIndex++)
                {
                    float xx=x+Range(random,-.52f,.52f), zz=z+Range(random,-.5f,.5f);
                    var pos=new Vector3(xx,Height(xx,zz),zz);
                    float h=Range(random,.39f,1.03f);
                    Vector3 tip=pos+new Vector3(Range(random,-.25f,.25f),h,Range(random,-.14f,.14f));
                    shape.Ribbon(reed,pos-Vector3.right*.053f,pos+Vector3.right*.053f,tip);
                    if (reedIndex%3==0)
                        shape.Ribbon(wheat,tip-Vector3.right*.083f,tip+Vector3.right*.075f,tip+Vector3.up*.25f);
                }
            }
        }

        private static void AddSeasonalLandmarks(FacetedMesh shape)
        {
            if (IsRiceCountry)
            {
                AddWaterCrossing(shape,CreekAxisAt(StoneCrossing),StoneCrossing,RiceChannelWidth(StoneCrossing)+1.35f,true);
                AddWaterCrossing(shape,RiceSecondChannel(TimberCrossing),TimberCrossing,
                    RiceSecondary.z+RiceSecondary.w*Mathf.Sin(TimberCrossing*.11f)+1.25f,false);
                foreach (Vector4 plot in RicePaddies) AddRicePlots(shape,plot);
                AddFarmHouse(shape,12.2f,9.6f);
                AddFarmHouse(shape,18f,5.2f);
                AddWaterDock(shape,3f);
                AddSoldiers(shape,new Vector2(-18f,15.3f),3,2);
                AddSoldiers(shape,new Vector2(25f,-19.5f),3,2);
                return;
            }
            AddTradeTent(shape,20f,-1.8f);
            AddTradeTent(shape,26f,1.2f);
            AddSoldiers(shape,new Vector2(5f,-15f),4,2);
            AddSoldiers(shape,new Vector2(-13f,9.4f),3,2);
            AddSoldiers(shape,new Vector2(26f,12f),3,2);
        }

        private static void AddWaterCrossing(FacetedMesh shape,float x,float z,float span,bool stone)
        {
            Color surface=stone?Pigment(.73f,.67f,.55f):Pigment(.59f,.43f,.26f);
            Color trim=stone?Pigment(.81f,.75f,.64f):Pigment(.40f,.28f,.17f);
            float deck=Mathf.Max(Height(x-span,z),Height(x+span,z))+.13f;
            const int segments=16;
            float width=stone?3.13f:2.62f;
            float Rise(float along) => (1-Mathf.Pow(along/span,2f))*(stone?1.75f:.37f);
            Vector3 P(float along,float y,float side) => new Vector3(x+along,y,z+side*width*.5f);
            for (int i=0;i<segments;i++)
            {
                float a=Mathf.Lerp(-span,span,i/(float)segments);
                float b=Mathf.Lerp(-span,span,(i+1)/(float)segments);
                float ya=deck+Rise(a),yb=deck+Rise(b);
                Color shade=surface*(.89f+(i%4)*.04f);
                shape.RockFace(shade,P(a,ya,-1),P(a,ya,1),P(b,yb,1),P(b,yb,-1));
                foreach (float side in new[] {-1f,1f})
                {
                    float lip=stone?.36f:.71f;
                    shape.RockFace(trim,P(a,ya+lip,side),P(a,ya+lip+.14f,side),P(b,yb+lip+.14f,side),P(b,yb+lip,side));
                    shape.RockFace(trim,P(b,yb+lip,side),P(b,yb+lip+.14f,side),P(a,ya+lip+.14f,side),P(a,ya+lip,side));
                    if (stone)
                    {
                        // Individual wedges frame the open arch instead of filling the channel.
                        float bottomA=-.27f+1.80f*Mathf.Sqrt(Mathf.Clamp01(1-Mathf.Pow(a/(span*.86f),2)));
                        float bottomB=-.27f+1.80f*Mathf.Sqrt(Mathf.Clamp01(1-Mathf.Pow(b/(span*.86f),2)));
                        Vector3 p0=P(a,bottomA,side),p1=P(a,ya+.20f,side);
                        Vector3 p2=P(b,yb+.20f,side),p3=P(b,bottomB,side);
                        if (side<0f) shape.RockFace(shade,p0,p1,p2,p3);
                        else shape.RockFace(shade,p3,p2,p1,p0);
                    }
                    if (i%4==0 || i==segments-1)
                    {
                        Vector3 p=P(a,ya-.10f,side);
                        shape.Box(p,new Vector3(.24f,stone?.76f:.97f,.24f),trim);
                        if (!stone)
                            shape.Box(P(a,-.37f,side),new Vector3(.25f,Mathf.Max(.49f,ya+.37f),.25f),trim*.84f);
                    }
                }
            }
        }

        private static bool HasRicePlot(Vector4 plot)
        {
            float sx=plot.z*.5f, sz=plot.w*.5f;
            foreach (float u in new[] {-sx,sx})
                foreach (float v in new[] {-sz,sz})
                    if (BiomeShore(plot.x+u,plot.y+v)<1f || BiomeCliff(plot.x+u,plot.y+v)>.22f) return false;
            return true;
        }

        private static void AddRicePlots(FacetedMesh shape,Vector4 plot)
        {
            if (!HasRicePlot(plot)) return;
            float sx=plot.z*.5f, sz=plot.w*.5f;
            float y=Mathf.Max(Height(plot.x-sx,plot.y-sz),Height(plot.x+sx,plot.y-sz),
                Height(plot.x-sx,plot.y+sz),Height(plot.x+sx,plot.y+sz),Height(plot.x,plot.y))+.045f;
            Color water=Pigment(.53f,.61f,.45f), earth=Pigment(.65f,.50f,.31f), rice=Pigment(.55f,.61f,.30f);
            Vector3 p=new Vector3(plot.x,y,plot.y);
            shape.Box(p-Vector3.up*.33f,new Vector3(plot.z,.37f,plot.w),water);
            foreach (float edge in new[] {-1f,1f})
            {
                shape.Box(p+new Vector3(edge*sx,-.31f,0),new Vector3(.29f,.47f,plot.w+.2f),earth);
                shape.Box(p+new Vector3(0,-.31f,edge*sz),new Vector3(plot.z,.47f,.27f),earth);
            }
            shape.Box(p-Vector3.up*.29f,new Vector3(.23f,.43f,plot.w),earth);
            for (int row=0;row<8;row++)
                for (int col=0;col<13;col++)
                {
                    float x=Mathf.Lerp(-sx+.35f,sx-.35f,col/12f);
                    if (Mathf.Abs(x)<.17f) continue;
                    float z=Mathf.Lerp(-sz+.42f,sz-.42f,row/7f);
                    Vector3 root=p+new Vector3(x,.045f,z);
                    shape.Ribbon(rice*(.88f+(col+row)%4*.07f),root-Vector3.right*.068f,root+Vector3.right*.075f,
                        root+new Vector3(.075f,.31f+(col+row)%3*.05f,.089f));
                }
        }

        private static void AddFarmHouse(FacetedMesh shape,float x,float z)
        {
            if (BiomeShore(x,z)<2.4f) return;
            var p=new Vector3(x,Height(x,z),z);
            Color lime=Pigment(.79f,.73f,.61f), roof=Pigment(.34f,.40f,.36f), beam=Pigment(.40f,.31f,.24f);
            shape.Box(p-Vector3.up*.09f,new Vector3(2.95f,1.55f,2.13f),lime);
            shape.Roof(p+Vector3.up*1.35f,3.32f,2.70f,1.01f,roof,roof*.79f);
            shape.Box(p+new Vector3(.27f,0,-1.075f),new Vector3(.49f,.90f,.10f),beam);
        }

        private static void AddWaterDock(FacetedMesh shape,float z)
        {
            float axis=RiceSecondChannel(z);
            float width=RiceSecondary.z+RiceSecondary.w*Mathf.Sin(z*.11f);
            float x=axis-width-.15f;
            Color timber=Pigment(.60f,.44f,.26f), rail=Pigment(.41f,.29f,.17f);
            for (int i=0;i<13;i++)
                shape.Box(new Vector3(x-1f+i*.28f,.57f,z),new Vector3(.27f,.16f,2.42f),timber*(.89f+i%4*.057f));
            foreach (float edge in new[] {-1f,1f})
                for (int i=0;i<3;i++)
                    shape.Box(new Vector3(x-.74f+i*1.31f,-.35f,z+edge*1.01f),new Vector3(.16f,1.62f,.15f),rail);
            for (int boat=0;boat<2;boat++)
            {
                Vector3 p=new Vector3(axis-.35f+boat*1.8f,-.14f,z+2.22f+boat*1.23f);
                shape.RockFace(rail,p+Vector3.forward*1.78f,p+new Vector3(.59f,.27f,.88f),
                    p+new Vector3(.65f,.24f,-.70f),p-Vector3.forward*1.6f);
                shape.RockFace(timber,p-Vector3.forward*1.6f,p+new Vector3(-.62f,.27f,-.68f),
                    p+new Vector3(-.61f,.26f,.81f),p+Vector3.forward*1.78f);
                shape.Roof(p+new Vector3(0,.30f,-.05f),1.2f,1.70f,.35f,timber,rail);
            }
        }

        private static void AddTradeTent(FacetedMesh shape,float x,float z)
        {
            var p=new Vector3(x,Height(x,z),z);
            Color cloth=Pigment(.79f,.65f,.46f), wood=Pigment(.47f,.33f,.22f);
            foreach(float side in new[] {-1f,1f})
                foreach(float end in new[] {-1f,1f})
                    shape.Box(p+new Vector3(side*1.0f,0,end*.76f),new Vector3(.08f,1.69f,.08f),wood);
            shape.Roof(p+Vector3.up*1.56f,2.29f,1.87f,.65f,cloth,cloth*.91f);
            shape.Box(p+new Vector3(-1.25f,0f,-.23f),new Vector3(.54f,.38f,.50f),wood);
        }
    }
}
