#if UNITY_EDITOR_WIN
using System.Collections;
using System.Linq;
using System.IO;
using NUnit.Framework;
using Sanguo.Presentation;
using UnityEngine;
using UnityEngine.TestTools;

namespace Sanguo.Tests
{
    public sealed class GroundStudyTests : LoadedCityFixture
    {
        [UnityTest, Explicit("G1")]
        public IEnumerator Sand() => Study("sand",653,382);

        [UnityTest, Explicit("G1 after sand review")]
        public IEnumerator Regions()
        {
            yield return Study("snow",662,598);
            yield return Study("creek",-16,-18);
            yield return Study("rice",0,960);
            yield return Study("edge",660,480);
            yield return Study("join",330,480);
            yield return Study("rock",493,9);
            yield return Study("paddy",-37,988);
        }

        private IEnumerator Study(string name, int x, int z)
        {
            string root = Output("ground");
            var center = new Vector3(x,0,z);
            world.FlyTo(center,43);
            for (int i=0; i<200; i++)
            {
                yield return null;
                if (i>10 && world.ViewReady && Vector3.Distance(world.Focus,center)<.1f) break;
            }
            // Redeploy only this isolated test army. Keep the actual city and its clear zone in place.
            const System.Reflection.BindingFlags flags=System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.NonPublic;
            var relocate=typeof(WorldTroops).GetMethod("Relocate",flags);
            Assert.IsTrue((bool)relocate.Invoke(troops,new object[]{center,new System.Func<bool>(()=>true)}),
                troops.LastDeploymentError);
            typeof(WorldTroops).GetField("site",flags).SetValue(troops,city.Position);
            var session = troops.Session;
            var origin = session.units[0].position;
            for (int k=0;k<8;k++)
            {
                var d = Quaternion.Euler(0,0,k*45)*Vector3.up*12;
                if (session.Order(0,origin+d)) break;
            }
            for(int i=0;i<8;i++) session.Step();
            File.AppendAllText(Path.Combine(root,"log.txt"),$"{name} {Screen.width}x{Screen.height} {QualitySettings.names[QualitySettings.GetQualityLevel()]} {origin} -> {session.units[0].position}\n");
            if(name=="sand") Assert.AreNotEqual(origin,session.units[0].position);
            var builder=System.AppDomain.CurrentDomain.GetAssemblies().Select(a=>a.GetType("Sanguo.Editor.AutumnFoothillsBuilder")).First(t=>t!=null);
            var bake=(System.Func<string,int,Texture2D>)builder.GetMethod("GroundStudy").Invoke(null,null);
            var maps=new System.Collections.Generic.Dictionary<(string,int),Texture2D>();
            float speed = Time.timeScale;
            try
            {
                Time.timeScale=0;
                foreach(int h in new[]{43,28,60})
                {
                    view.orthographicSize=h;
                    world.Interrupt();
                    view.transform.rotation=Quaternion.Euler(45,0,0);
                    view.transform.position=center-view.transform.forward*220;
                    for(int i=0;i<120;i++)
                    {
                        yield return null;
                        if(i>4 && world.ViewReady) break;
                    }
                    var renderers=Object.FindObjectsByType<MeshRenderer>();
                    var planes=GeometryUtility.CalculateFrustumPlanes(view);
                    var ground=renderers.Where(r=>GeometryUtility.TestPlanesAABB(planes,r.bounds) && r.sharedMaterial && r.sharedMaterial.shader.name=="Sanguo/TerrainLab/Baked").ToArray();
                    Assert.IsNotEmpty(ground);
                    string key=$"{name}-{h}";
                    File.AppendAllText(Path.Combine(root,"log.txt"),$"{key} {world.Focus} {view.transform.eulerAngles} {view.orthographicSize} {ground.Length} {troops.DrawnFlags}\n");
                    var original=ground.Select(r=>r.sharedMaterial).ToArray();
                    var samples=original.Select(m=>new Material(m)).ToArray();
                    try
                    {
                        foreach(int mode in h==43 || name=="sand" ? new[]{0,1,2,-1,4,7} : new[]{0,7})
                        {
                            string label=key+"-"+(mode switch {0=>"V0",1=>"V1",2=>"V2",-1=>"off",4=>"V3",_=>"G1"});
                            for(int i=0;i<ground.Length;i++)
                            {
                                var m=samples[i];
                                var finish=original[i].GetVector("_Finish");
                                if(mode==-1 || (mode&4)!=0) finish.x=0;
                                m.SetVector("_Finish",finish);
                                var map=original[i].GetTexture("_Map");
                                if(mode>0)
                                {
                                    string tile=Path.GetFileName(Path.GetDirectoryName(UnityEditor.AssetDatabase.GetAssetPath(original[i])));
                                    if(!maps.TryGetValue((tile,mode),out var land))
                                    {
                                        land=bake(tile,mode);
                                        maps.Add((tile,mode),land);
                                    }
                                    map=land;
                                }
                                m.SetTexture("_Map",map);
                                ground[i].sharedMaterial=mode==0 ? original[i] : m;
                            }
                            yield return null;
                            if(h==43 && (mode==0 || mode==7))
                            {
                                var times=new double[30];
                                for(int f=0;f<times.Length;f++)
                                {
                                    double start=Now;
                                    yield return null;
                                    times[f]=(Now-start)*1000;
                                }
                                System.Array.Sort(times);
                                File.AppendAllText(Path.Combine(root,"log.txt"),$"{label} frameMs p50={times[14]} p95={times[28]}\n");
                            }
                            Assert.Less(Quaternion.Angle(view.transform.rotation,Quaternion.Euler(45,0,0)),.1f);
                            Assert.AreEqual(540,Screen.width);
                            Assert.AreEqual(960,Screen.height);
                            Assert.Less(Vector3.Distance(world.Focus,center),.1f);
                            Assert.AreEqual(h,view.orthographicSize,.01f);
                            yield return CaptureGameView("ground",label);
                            SaveBare(root,label,ground,renderers);
                            if(name=="sand" && h==60 && (mode==0 || mode==7))
                                yield return CheckStability(root,label,ground,renderers);
                        }
                    }
                    finally
                    {
                        for(int i=0;i<ground.Length;i++)
                        {
                            if(ground[i]) ground[i].sharedMaterial=original[i];
                            Object.Destroy(samples[i]);
                        }
                    }
                }
            }
            finally
            {
                Time.timeScale=speed;
                foreach(var t in maps.Values) Object.Destroy(t);
            }
        }

        // Compare the same visible terrain after six idle frames and integer-pixel pans.
        // Use a common interior crop, compensate translation and omit animated HUD/units.
        private IEnumerator CheckStability(string root,string label,MeshRenderer[] ground,MeshRenderer[] renderers)
        {
            Vector3 start=view.transform.position;
            Color32[] baseline=null;
            foreach(int shift in new[]{0,0,1,2,3,4,0})
            {
                if(shift==0 && baseline!=null)
                    for(int k=0;k<6;k++) yield return null;
                var other=renderers.Except(ground).Where(r=>r && r.enabled).ToArray();
                foreach(var r in other) r.enabled=false;
                Color32[] pixels;
                try
                {
                    view.transform.position=start+Vector3.right*(shift*120f/960);
                    var image=CameraEvidenceCapture.Capture(view,540,960);
                    pixels=image.GetPixels32();
                    Object.Destroy(image);
                }
                finally
                {
                    view.transform.position=start;
                    foreach(var r in other) r.enabled=true;
                }
                if(baseline==null)
                {
                    baseline=pixels;
                    continue;
                }
                long total=0;
                int count=0, large=0;
                for(int y=96;y<864;y++)
                for(int x=16;x<524;x++)
                {
                    Color32 a=baseline[540*y+x+shift], b=pixels[540*y+x];
                    int error=Mathf.Abs(a.r-b.r)+Mathf.Abs(a.g-b.g)+Mathf.Abs(a.b-b.b);
                    total+=error;
                    if(error>12) large++;
                    count++;
                }
                File.AppendAllText(Path.Combine(root,"stability.txt"),
                    $"{label} shift={shift} mae={total/(3.0*count):F5} over4={large}/{count}\n");
                if(shift==0) Assert.Zero(total);
                yield return null;
            }
        }

        private void SaveBare(string root,string key,MeshRenderer[] ground,MeshRenderer[] renderers)
        {
            var other=renderers.Except(ground).Where(r=>r.enabled).ToArray();
            foreach(var r in other) r.enabled=false;
            try { CameraEvidenceCapture.Save(view,Path.Combine(root,key+"-bare.png"),540,960); }
            finally { foreach(var r in other) r.enabled=true; }
        }
    }
}
#endif
