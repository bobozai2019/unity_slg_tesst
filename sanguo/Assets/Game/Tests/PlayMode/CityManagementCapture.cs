#if UNITY_EDITOR_WIN
using System.Collections;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Sanguo.Data;
using UnityEngine;
using UnityEngine.TestTools;

namespace Sanguo.Tests
{
    public sealed partial class CityBaselineTests
    {
        [UnityTest, Explicit("P1 foreground")]
        public IEnumerator Manage() => Sample("manage");

        [UnityTest, Explicit("P1 control")]
        public IEnumerator CameraOnly() => Sample("camera");

        [UnityTest, Explicit("P1 diagnostic")]
        public IEnumerator MemoryManage() => Sample("manage", true);

        private sealed class Cycle
        {
            private readonly CityBaselineTests test;
            private readonly bool manage;
            private readonly Transform root;
            private readonly int children, deployments, revision;
            private readonly Sanguo.Navigation.NavMeshBakeReport report;
            private readonly List<string> events = new(120);
            private int index = -1, stage, closed;
            private double started;

            public Cycle(CityBaselineTests test, bool manage)
            {
                this.test = test;
                this.manage = manage;
                root = GameObject.Find("Player City 1").transform;
                children = root.childCount;
                deployments = test.troops.DeploymentCount;
                revision = test.troops.Session.nav.NavRevision;
                report = test.troops.Session.nav.LastBakeReport;
                events.Add("cycle,event,seconds,tick,children,mask,deployDelta,revisionDelta,ms");
            }

            private void Record(string action, double time, double ms)
            {
                var field = test.troops;
                float mask = Shader.GetGlobalVector("_PlayerCitySite").z;
                events.Add(System.FormattableString.Invariant($"{index-4},{action},{time},{field.Session.Tick},{root.childCount},{mask},{field.DeploymentCount-deployments},{field.Session.nav.NavRevision-revision},{ms}"));
                Assert.AreSame(report, field.Session.nav.LastBakeReport);
                Assert.AreEqual(revision, field.Session.nav.NavRevision);
                Assert.AreEqual(deployments, field.DeploymentCount);
                Assert.AreEqual(children, root.childCount);
                Assert.AreEqual(test.city.Inside, mask > 0);
            }

            public void Advance(double elapsed)
            {
                var city = test.city;
                var world = test.world;
                int next = (int)(elapsed / 3);
                double t = elapsed - 3 * next;
                if (next != index)
                {
                    if (index >= 0) Assert.AreEqual(4, stage);
                    index = next;
                    stage = 0;
                    started = elapsed;
                    city.ReturnHome();
                }
                else if (stage == 0 && city.Inside && !world.InFlight)
                {
                    Record("opened", elapsed, (elapsed - started) * 1000);
                    stage++;
                }
                else if (stage == 1 && t >= .9)
                {
                    int n = index - 4;
                    if (manage && (n == 2 || n == 5 || n == 10 || n == 15))
                    {
                        double before = Now;
                        if (n == 2)
                        {
                            Vector2 ScreenPoint(Vector3 local) => test.view.WorldToScreenPoint(root.TransformPoint(local));
                            Vector2 start = ScreenPoint(city.LayoutSnapshot.buildings[7].Center);
                            city.Tap(start);
                            Assert.IsTrue(city.Drag(start, ScreenPoint(HexHomeLayout.Center(new LocalHex(new HexCoord(4, -4))))));
                            city.EndDrag();
                            Assert.IsTrue(city.Valid);
                        }
                        else Assert.IsTrue(city.PreviewUpgrade(n == 10));
                        Record("preview", elapsed, (Now-before)*1000);
                        before = Now;
                        if (n == 15) city.Cancel();
                        else city.Confirm();
                        Record(n == 15 ? "cancel" : "confirm", elapsed, (Now-before)*1000);
                    }
                    stage++;
                }
                else if (stage == 2 && t >= 1.6)
                {
                    started = elapsed;
                    world.FlyCity(city.Position, false);
                    stage++;
                }
                else if (stage == 3 && !city.Inside && !world.InFlight)
                {
                    Record("closed", elapsed, (elapsed-started)*1000);
                    Assert.IsFalse(root.Find("Fortifications").gameObject.activeInHierarchy);
                    if (index >= 5) closed++;
                    stage++;
                }
            }

            public void Finish(string folder)
            {
                File.WriteAllLines(Path.Combine(folder, "events.csv"), events);
                Assert.AreEqual(20, closed);
                Assert.AreEqual(manage ? 3 : 0, test.city.LayoutSnapshot.layoutRevision);
                Assert.IsEmpty(root.GetComponentsInChildren<Collider>(true));
            }
        }
    }
}
#endif
