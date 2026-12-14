#if UNITY_EDITOR_WIN
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using Sanguo.Streaming;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;

namespace Sanguo.Tests
{
    public sealed partial class CityBaselineTests
    {
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(System.IntPtr window);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern void SwitchToThisWindow(System.IntPtr window,bool altTab);

        private InputSettings originalSettings;

        [TearDown]
        public void RestoreDragInput()
        {
            if (!originalSettings) return;
            var temporary = InputSystem.settings;
            InputSystem.settings = originalSettings;
            originalSettings = null;
            Object.Destroy(temporary);
        }

        private IEnumerator FocusReady(EditorWindow game,bool diagnostic)
        {
            if (diagnostic)
            {
                double timeout = Now+20;
                yield return null;
                while (!world.ViewReady && Now<timeout) yield return null;
                Assert.IsTrue(world.ViewReady);
                yield break;
            }
            using var editor = System.Diagnostics.Process.GetCurrentProcess();
            if (!SetForegroundWindow(editor.MainWindowHandle))
                SwitchToThisWindow(editor.MainWindowHandle,true);
            game.Focus();
            double deadline = Now+20;
            yield return null;
            while ((!game.hasFocus || !Application.isFocused ||
                    !UnityEditorInternal.InternalEditorUtility.isApplicationActive || !world.ViewReady) && Now<deadline)
            {
                if (!game.hasFocus && UnityEditorInternal.InternalEditorUtility.isApplicationActive) game.Focus();
                yield return null;
            }
            Assert.IsTrue(game.hasFocus && Application.isFocused &&
                UnityEditorInternal.InternalEditorUtility.isApplicationActive && world.ViewReady,
                $"game={game.hasFocus} app={Application.isFocused} active={UnityEditorInternal.InternalEditorUtility.isApplicationActive} ready={world.ViewReady} flight={world.InFlight} tiles={world.LoadedTiles}");
        }

        [UnityTest, Explicit("Foreground order replay"), Timeout(180000)]
        public IEnumerator WorldDragReplay() => ReplayOrders(false);

        [UnityTest, Explicit("Functional replay only"), Timeout(180000)]
        public IEnumerator DiagnosticDrag() => ReplayOrders(true);

        private IEnumerator ReplayOrders(bool diagnostic)
        {
            string root = Output(diagnostic ? "background-world-drag" : "world-drag");
            var game = EditorWindow.GetWindow(typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView"));
            game.Focus();
            bool Focused() => Application.isFocused && EditorWindow.focusedWindow == game &&
                UnityEditorInternal.InternalEditorUtility.isApplicationActive;
            var field = troops.Session;
            originalSettings = InputSystem.settings;
            var settings = Object.Instantiate(originalSettings);
            if (diagnostic) settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            InputSystem.settings = settings;
            world.FlyTo(troops.WorldPoint(new Vector3(40,36)),53,BiomeWorldStreaming.FocusTarget.SystemCity);
            yield return FocusReady(game,diagnostic);
            Assert.AreEqual(540,Screen.width);
            Assert.AreEqual(960,Screen.height);
            var names = new[] {"stable","fine","wall","gatehouse","ramp","crossing"};
            var trace = new List<string>(3610);
            trace.Add("group,index,scheduled,input,response,x,y,accepted,reason,focus,queries,displayed,frame,region");
            Vector3 Center(string id)
            {
                var s = field.nav.Map.surfaces.Single(item => item.surfaceId == id);
                Vector2 p = Vector2.zero;
                foreach (var vertex in s.walkPolygonUV) p += vertex/s.walkPolygonUV.Count;
                return new Vector3(p.x,p.y,s.heightModel.At(p));
            }
            Vector3 gate = Center("frontier:south:passage");
            gate.z = 5;
            var points = new[] {new Vector3(26,16),new Vector3(31,19),Center("frontier:wall-2"),
                gate,Center("ridge:south"),new Vector3(45,21)};
            foreach (var local in points)
                Assert.IsTrue(view.pixelRect.Contains((Vector2)view.WorldToScreenPoint(troops.WorldPoint(local))),local.ToString());
            mouse = InputSystem.AddDevice<Mouse>();
            mouse.MakeCurrent();
            float scale = Mathf.Min(Screen.safeArea.width/360f,Screen.height/530f);
            Vector2 card = new(Screen.safeArea.xMax-113*scale,Screen.safeArea.yMin+37*scale);
            void InputAt(Vector2 p,bool held)
            {
                InputSystem.QueueStateEvent(mouse,new MouseState { position=p }.WithButton(MouseButton.Left,held));
            }
            bool accepted = false, released = false;
            string reason = null;
            double measured = 0;
            Vector2 current = default;
            void Observe(Vector2 p,bool valid,string detail)
            {
                if (measured!=0 || (current-p).sqrMagnitude>.01f) return;
                measured = Now;
                accepted = valid;
                reason = detail;
            }
            troops.PreviewPainted = Observe;
            troops.OrderReleased = (p,valid,detail) => { released=true; Observe(p,valid,detail); };
            var frame = new WaitForEndOfFrame();
            var frames = new List<string>(4800) { "time,ms,focus,tick" };
            double start = Now, previous = start;
            void RecordFrame()
            {
                double t = Now;
                frames.Add(System.FormattableString.Invariant($"{t-start:F6},{(t-previous)*1000:F5},{(Focused()?1:0)},{field.Tick}"));
                previous = t;
            }
            do { yield return frame; RecordFrame(); } while (previous-start<15);
            var times = new double[600];
            var coords = new Vector2[600];
            int unfocused = 0, releases = 0;
            try
            {
                for (int group=0;group<points.Length;group++)
                {
                    InputAt(card,true);
                    yield return frame;
                    RecordFrame();
                    if (!troops.Dragging)
                    {
                        yield return frame;
                        RecordFrame();
                    }
                    Assert.IsTrue(troops.Dragging,names[group]);
                    double begin = Now;
                    bool forward = true;
                    for (int i=0;i<600;)
                    {
                        double due = i/60d;
                        while (Now < begin+due)
                        {
                            yield return frame;
                            RecordFrame();
                        }
                        // One HUD paint can correspond to several input events at low frame rates.
                        // Release is separate so the final preview cannot disappear unobserved.
                        bool release = i==599;
                        int last = release ? 599 : System.Math.Min(598,(int)((Now-begin)*60));
                        if (group==5 && (i==0 || field.units[1].motor.Arrived))
                        {
                            Assert.IsTrue(field.Order(1,new Vector3(38,forward ? 25 : 17),"ground"));
                            forward = !forward;
                        }
                        released = false;
                        measured = 0;
                        for (int k=i;k<=last;k++)
                        {
                            var p = points[group];
                            if (group==1) p.x += Mathf.Sin(k*.083f)*.4f;
                            coords[k] = current = view.WorldToScreenPoint(troops.WorldPoint(p));
                            times[k] = Now-begin;
                            InputAt(current,!release);
                        }
                        do { yield return frame; RecordFrame(); } while (measured==0 && Now-begin-due<1);
                        Assert.Positive(measured,$"{group},{i} no HUD or release, dragging={troops.Dragging}");
                        Assert.AreEqual(release,released);
                        if (group==2) Assert.AreEqual("frontier:wall-2",troops.LastHit);
                        if (group==3) Assert.AreEqual("Gatehouse",troops.LastHit);
                        if (group==4) Assert.AreEqual("ridge:south",troops.LastHit);
                        if (group!=5) Assert.AreEqual(group!=3,accepted,$"{names[group]} {i} {reason}");
                        if (!Focused()) unfocused++;
                        for (;i<=last;i++)
                            trace.Add(System.FormattableString.Invariant($"{names[group]},{i},{i/60d:F6},{times[i]:F6},{measured-begin:F6},{coords[i].x:F2},{coords[i].y:F2},{(accepted?1:0)},{reason},{(Focused()?1:0)},{field.nav.TotalPathQueryCount},{last},{Time.frameCount},{troops.LastHit}"));
                        if (release)
                        {
                            releases++;
                            if (accepted) field.Stop(0,field.Epoch);
                            Assert.IsFalse(troops.Dragging);
                        }
                    }
                }
            }
            finally
            {
                troops.PreviewPainted = null;
                troops.OrderReleased = null;
                File.WriteAllLines(Path.Combine(root,"inputs.csv"),trace);
                File.WriteAllLines(Path.Combine(root,"frames.csv"),frames);
            }
            if (!diagnostic) Assert.Zero(unfocused);
            Assert.AreEqual(6,releases);
        }
    }
}
#endif
