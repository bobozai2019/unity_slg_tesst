#if UNITY_EDITOR_WIN
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using Sanguo.Presentation;
using Sanguo.Streaming;
using UnityEngine;
using UnityEngine.TestTools;

namespace Sanguo.Tests
{
    public sealed class LandscapeReviewTests : LoadedCityFixture
    {
        [UnityTest, Explicit("Before landscape build"), Timeout(600000)]
        public IEnumerator Original() => Review("original");

        [UnityTest, Explicit("After landscape build"), Timeout(600000)]
        public IEnumerator Release() => Review("release");

        private static readonly (string key,int x,int z)[] Points =
        {
            ("sand",653,382), ("snow",662,598), ("edge",660,480), ("join",330,480),
            ("creek",-16,-18), ("rice",0,960), ("paddy",-37,988), ("rock",493,9),
            ("wall",150,69), ("slope",510,232), ("oasis",509,-9), 
            ("dock",24,963), ("timber",5,943), ("gate",540,224)
        };

        [UnityTest, Explicit("North/south snow-sand road round trip")]
        public IEnumerator CrossPaintedSeam()
        {
            string root=Output("seam-road");
            var center=new Vector3(660,0,480);
            world.FlyTo(center,43);
            for(int i=0;i<240;i++)
            {
                yield return null;
                if(i>10 && world.ViewReady && Vector3.Distance(world.Focus,center)<.1f) break;
            }
            Assert.IsTrue(world.ViewReady);
            const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
            var relocate=typeof(WorldTroops).GetMethod("Relocate",flags);
            Assert.IsTrue((bool)relocate.Invoke(troops,new object[]{new Vector3(671,0,449),new System.Func<bool>(()=>true)}),troops.LastDeploymentError);
            typeof(WorldTroops).GetField("site",flags).SetValue(troops,city.Position);
            var grid=troops.Arena.grid;
            var session=troops.Session;
            var u=session.units[0];
            foreach(int z in new[]{438,450,462,474,480,486,498,510,522,510,498,486,480,474,462,450,438})
            {
                float t=Mathf.SmoothStep(0,1,Mathf.InverseLerp(444,516,z));
                float x=660+9*Mathf.Lerp(Mathf.Sin(z*.019f),Mathf.Sin((z-960)*.019f),t);
                var point=new Vector2(x,z)-grid.Origin;
                Assert.IsTrue(session.nav.IsWalkable(point,"ground"),$"Unwalkable road ({x},{z})");
                Assert.IsTrue(session.Order(0,point,"ground"),u.motor.LastReason);
                for(int j=0;j<520 && !u.motor.Arrived;j++) session.Step();
                var arrived=(Vector2)u.position+grid.Origin;
                File.AppendAllText(Path.Combine(root,"route.txt"),$"target=({x:F2},{z}) actual={arrived} tick={session.Tick}\n");
                Assert.Less(Vector2.Distance(u.position,point),.05f);
                if(z==480)
                {
                    Assert.IsTrue(session.Stop(0,session.Epoch));
                    var hold=u.position;
                    for(int j=0;j<8;j++) session.Step();
                    Assert.AreEqual(hold,u.position);
                    yield return null;
                    yield return CaptureGameView("seam-road","stop-"+session.Tick);
                }
            }
        }

        [UnityTest, Explicit("Check bridge approaches without changing the water mask")]
        public IEnumerator ShoreOrders()
        {
            string path=Path.Combine(Output("banks"),"orders.txt");
            var grid=troops.Arena.grid;
            foreach(var bridge in new[]{new Vector3(-18.554f,-7.403f,3.7f),
                new Vector3(-4.548f,974,8),new Vector3(4.756f,943,6)})
            {
                Vector2 center=new Vector2(bridge.x,bridge.y)-grid.Origin;
                var probes=new Vector2[2];
                for(int side=0;side<2;side++)
                {
                    int sign=side*2-1;
                    Vector2 target=center+Vector2.right*(sign*bridge.z);
                    Vector2 site=target+grid.Origin+new Vector2(sign*8,10);
                    const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
                    var relocate=typeof(WorldTroops).GetMethod("Relocate",flags);
                    Assert.IsTrue((bool)relocate.Invoke(troops,new object[]{
                        new Vector3(site.x,0,site.y),new System.Func<bool>(()=>true)}),troops.LastDeploymentError);
                    typeof(WorldTroops).GetField("site",flags).SetValue(troops,city.Position);
                    var session=troops.Session;
                    bool arrived=false;
                    for(int i=0;i<=12 && !arrived;i++)
                    {
                        Vector2 end=target+Vector2.right*(sign*i*.5f);
                        if (!session.nav.IsWalkable(end,"ground") || !session.Order(0,end,"ground")) continue;
                        var unit=session.units[0];
                        for(int j=0;j<450 && !unit.motor.Arrived;j++) session.Step();
                        arrived=Vector2.Distance(unit.position,end)<.05f;
                        if(arrived) probes[side]=end;
                    }
                    File.AppendAllText(path,$"{bridge} side={sign} arrived={arrived} end={probes[side]+grid.Origin}\n");
                    Assert.IsTrue(arrived,bridge.ToString());
                }
                var nav=troops.Session.nav;
                File.AppendAllText(path,$"deckWalkable={nav.IsWalkable(center,"ground")} directSweep={nav.CanSweep("ground",probes[0],probes[1])}\n");
                yield return null;
            }
        }

        [UnityTest, Explicit("Transient G2 samples"), Timeout(900000)]
        public IEnumerator Samples() => Review("sample");

        private System.Func<string,GameObject> build;
        private readonly System.Collections.Generic.Dictionary<string,GameObject> cache = new();
        private readonly System.Collections.Generic.List<GameObject> hidden = new();
        private BiomeWorldStreaming pausedStreamer;

        private void Preview(MeshRenderer[] all, int h)
        {
            // LateUpdate reactivates any wanted tile, including a source hidden
            // here. Pause just for the sample frames, after streaming has settled.
            Assert.IsTrue(world.ViewReady && world.enabled);
            pausedStreamer = world;
            pausedStreamer.enabled = false;
            var planes=GeometryUtility.CalculateFrustumPlanes(view);
            foreach(var r in all)
            {
                if(!r.sharedMaterial || r.sharedMaterial.shader.name!="Sanguo/TerrainLab/Baked" ||
                    !GeometryUtility.TestPlanesAABB(planes,r.bounds)) continue;
                var source=r.GetComponentInParent<BiomeTileLod>();
                Assert.NotNull(source);
                var folder=Path.GetDirectoryName(UnityEditor.AssetDatabase.GetAssetPath(r.sharedMaterial));
                string tile=Path.GetFileName(folder);
                if(!cache.TryGetValue(tile,out var temp))
                {
                    temp=build(tile);
                    cache.Add(tile,temp);
                }
                temp.SetActive(true);
                temp.GetComponent<BiomeTileLod>().Apply(h<38 ? 0 : h<51 ? 1 : 2);
                var block=new MaterialPropertyBlock();
                r.GetPropertyBlock(block);
                foreach(var part in temp.GetComponentsInChildren<MeshRenderer>(true))
                    part.SetPropertyBlock(block);
                source.gameObject.SetActive(false);
                hidden.Add(source.gameObject);
            }
        }

        private void EndPreview()
        {
            foreach(var obj in hidden) if(obj) obj.SetActive(true);
            hidden.Clear();
            foreach(var temp in cache.Values) temp.SetActive(false);
            if (pausedStreamer) pausedStreamer.enabled = true;
            pausedStreamer = null;
        }

        [TearDown]
        public void ReleasePreview()
        {
            EndPreview();
            foreach(var temp in cache.Values)
            {
                foreach(var filter in temp.GetComponentsInChildren<MeshFilter>(true))
                    if(!UnityEditor.EditorUtility.IsPersistent(filter.sharedMesh)) Object.Destroy(filter.sharedMesh);
                foreach(var renderer in temp.GetComponentsInChildren<MeshRenderer>(true))
                {
                    var material=renderer.sharedMaterial;
                    if(UnityEditor.EditorUtility.IsPersistent(material)) continue;
                    Object.Destroy(material.GetTexture("_Map"));
                    Object.Destroy(material.GetTexture("_Shade"));
                    Object.Destroy(material);
                }
                Object.Destroy(temp);
            }
            cache.Clear();
            build=null;
        }

        private IEnumerator Review(string version)
        {
            string root=Output(version);
            if(version=="sample")
            {
                var builder=System.AppDomain.CurrentDomain.GetAssemblies()
                    .Select(a=>a.GetType("Sanguo.Editor.AutumnFoothillsBuilder")).First(t=>t!=null);
                build=(System.Func<string,GameObject>)builder.GetMethod("LandscapeSample")
                    .Invoke(null,new object[]{Path.Combine(root,"areas.txt")});
            }
            foreach(var point in Points)
            {
                var center=new Vector3(point.x,0,point.z);
                world.FlyTo(center,43);
                for(int i=0;i<200;i++)
                {
                    yield return null;
                    if(i>8 && world.ViewReady && Vector3.Distance(world.Focus,center)<.1f) break;
                }
                const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
                var relocate=typeof(WorldTroops).GetMethod("Relocate",flags);
                Assert.IsTrue((bool)relocate.Invoke(troops,new object[]{center,new System.Func<bool>(()=>true)}),troops.LastDeploymentError);
                typeof(WorldTroops).GetField("site",flags).SetValue(troops,city.Position);
                var session=troops.Session;
                var origin=session.units[0].position;
                for(int k=0;k<8;k++)
                    if(session.Order(0,origin+Quaternion.Euler(0,0,k*45)*Vector3.up*12)) break;
                for(int i=0;i<8;i++) session.Step();
                float speed=Time.timeScale;
                try
                {
                    Time.timeScale=0;
                    int[] lenses=point.key is "creek" or "snow" or "rice" or "sand" ?
                        new[]{28,43,60,130,28,48,50,60,50,48} : new[]{28,43,60};
                    for(int index=0;index<(build==null ? lenses.Length : 3);index++)
                    {
                        int h=lenses[index];
                        view.orthographicSize=h;
                        world.Interrupt();
                        view.transform.rotation=Quaternion.Euler(45,0,0);
                        view.transform.position=center-view.transform.forward*220;
                        for(int i=0;i<180;i++)
                        {
                            yield return null;
                            if(i>5 && (h>104 ? world.OverviewOnly && world.LoadedTiles==0 : world.ViewReady)) break;
                        }
                        var all=Object.FindObjectsByType<MeshRenderer>();
                        if(build!=null)
                        {
                            Preview(all,h);
                            yield return null;
                            Assert.IsTrue(hidden.Count > 0 && hidden.All(source => source && !source.activeSelf),
                                "A production tile overlaps the preview");
                            all=Object.FindObjectsByType<MeshRenderer>();
                        }
                        var visible=all.Where(r=>r.enabled && r.sharedMaterial).ToArray();
                        string key=$"{point.key}-{index}-{h}";
                        var tag=string.Join(",",visible.GroupBy(r=>r.name).Select(g=>g.Key+"="+g.Count()));
                        File.AppendAllText(Path.Combine(root,"log.txt"),$"{key} {world.Focus} {view.transform.eulerAngles} {view.orthographicSize} tiles={world.LoadedTiles} overview={world.OverviewOnly} {tag}\n");
                        Assert.AreEqual(h,view.orthographicSize,.1f,key);
                        Assert.AreEqual(h>104,world.OverviewOnly,key);
                        if(h>104) Assert.Zero(world.LoadedTiles);
                        else
                        {
                            Assert.IsTrue(world.ViewReady,key);
                            Assert.Less(Vector3.Distance(world.Focus,center),.1f,key);
                        }
                        Assert.AreEqual(540,Screen.width);
                        Assert.AreEqual(960,Screen.height);
                        yield return CaptureGameView(version,key);
                        if(index>=3) continue;
                        // Streamer may have retired offscreen neighbours during the screenshot.
                        visible=Object.FindObjectsByType<MeshRenderer>().Where(r=>r.enabled && r.sharedMaterial).ToArray();
                        var land=visible.Where(r=>r.sharedMaterial.shader.name=="Sanguo/TerrainLab/Baked").ToArray();
                        Assert.IsNotEmpty(land);
                        foreach(var r in visible.Except(land)) r.enabled=false;
                        try
                        {
                            CameraEvidenceCapture.Save(view,Path.Combine(root,key+"-bare.png"),540,960);
                            if(point.key=="wall" && h==28)
                            {
                                var originals=land.Select(r=>r.sharedMaterial).ToArray();
                                var clones=originals.Select(m=>new Material(m)).ToArray();
                                try
                                {
                                    for(int i=0;i<land.Length;i++)
                                    {
                                        clones[i].SetVector("_Canopy",new Vector4(0,0,0,1));
                                        land[i].sharedMaterial=clones[i];
                                    }
                                    CameraEvidenceCapture.Save(view,Path.Combine(root,"no-tree.png"),540,960);
                                    foreach(var m in clones) m.SetVector("_Canopy",Vector4.zero);
                                    CameraEvidenceCapture.Save(view,Path.Combine(root,"no-contact.png"),540,960);
                                }
                                finally
                                {
                                    for(int i=0;i<land.Length;i++)
                                    {
                                        land[i].sharedMaterial=originals[i];
                                        Object.Destroy(clones[i]);
                                    }
                                }
                            }
                        }
                        finally
                        {
                            foreach(var r in visible) r.enabled=true;
                            EndPreview();
                        }
                    }
                }
                finally { Time.timeScale=speed; }
            }
        }
    }
}
#endif
