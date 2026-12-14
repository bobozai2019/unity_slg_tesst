#if UNITY_EDITOR_WIN
using System.Collections;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Sanguo.Data;
using Sanguo.Presentation;
using Sanguo.Simulation;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Sanguo.Tests
{
    public sealed partial class CityBaselineTests
    {
        [UnityTest, Explicit("P4 capacity")] public IEnumerator Locked20()=>Capacity(20,true);
        [UnityTest, Explicit("P4 capacity")] public IEnumerator Locked50()=>Capacity(50,true);
        [UnityTest, Explicit("P4 capacity")] public IEnumerator Battle20()=>Capacity(20,false);
        [UnityTest, Explicit("P4 capacity")] public IEnumerator Battle50()=>Capacity(50,false);

        private IEnumerator Capacity(int count,bool locked)
        {
            var folder=Output("pressure-"+count+(locked?"-locked":"-battle"));
            var game=EditorWindow.GetWindow(typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView"));
            game.Focus();
            bool Focused()=>Application.isFocused && EditorWindow.focusedWindow==game &&
                UnityEditorInternal.InternalEditorUtility.isApplicationActive;
            using var process=System.Diagnostics.Process.GetCurrentProcess();
            troops.enabled=false;
            var config=new LocalBattleConfig {load=LocalBattleConfig.Load.Full,redSquads=count/2,
                blueSquads=count/2,holdStrength=locked,size=42,route=LocalBattleConfig.Route.Contact};
            var arena=JsonUtility.FromJson<LocalBattleArena>(AssetDatabase.LoadAssetAtPath<TextAsset>(
                "Assets/Game/Content/Definitions/LocalBattle/Arena.json").text);
            using var field=new LocalBattleSession(config,arena);
            using var draw=new LocalBattleRenderer(view,arena,troops.atlas,troops.frames,troops.template.shader);
            field.nav.PrepareForQueries();
            world.FlyTo(config.Center,config.size,Sanguo.Streaming.BiomeWorldStreaming.FocusTarget.SystemCity);
            double limit=Now+15;
            while((!world.ViewReady || !Focused()) && Now<limit) yield return null;
            Assert.IsTrue(world.ViewReady && Focused());
            var trace=new List<string>(5000);
            trace.Add("time,ms,focus,tick,alive,moving,attacking,visible,drawn,flags,corpses,pairs,filtered,sweeps,replans,stepTicks,casualties,outcome,queries,bakes,lag,resident,allocated");
            double begin=Now,previous=begin,lag=0;
            int last=count*36,endTicks=0;
            long resident=0,allocated=0;
            while(previous-begin<75)
            {
                if(previous-begin>=15)
                {
                    lag+=Time.unscaledDeltaTime;
                    for(int i=0;lag>=.05 && i<8;i++)
                    {
                        if(field.Result==LocalBattleSession.Outcome.Running) field.Step();
                        else endTicks++;
                        lag-=.05;
                    }
                }
                draw.Draw(field,false,world.OverviewOnly,endTicks);
                yield return null;
                double now=Now;
                int alive=0,moving=0,replans=0;
                foreach(var u in field.units)
                {
                    alive+=u.count;
                    if(u.count>0 && u.action==1) moving++;
                    replans+=u.motor.AutomaticReplanAttempts;
                }
                if(trace.Count%60==1)
                {
                    resident=Resident(process.Handle);
                    allocated=UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong();
                }
                trace.Add(System.FormattableString.Invariant($"{now-begin:F6},{(now-previous)*1000:F4},{(Focused()?1:0)},{field.Tick},{alive},{moving},{field.Attacking},{draw.Visible},{draw.Drawn},{draw.Flags},{draw.Corpses},{field.ContactPairs},{field.FilteredPairs},{field.ContactSweeps},{replans},{field.StepTicks},{last-alive},{field.Result},{field.nav.TotalPathQueryCount},{field.nav.TopologyGraphBuildCount},{lag:F6},{resident},{allocated}"));
                last=alive;
                previous=now;
            }
            File.WriteAllLines(Path.Combine(folder,"pressure.csv"),trace);
            Assert.AreEqual(locked,last==count*36);
        }
    }
}
#endif
