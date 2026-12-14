#if UNITY_EDITOR_WIN
using System.Collections;
using System.Linq;
using NUnit.Framework;
using Sanguo.Data;
using Sanguo.Presentation;
using Sanguo.Simulation;
using Sanguo.Streaming;
using UnityEngine;
using UnityEngine.TestTools;

namespace Sanguo.Tests
{
    public sealed class HexWorldJourneyTests : LoadedCityFixture
    {
        private void March(float x,float z)
        {
            var session=troops.Session;
            var unit=session.units[0];
            var origin=troops.Arena.grid.Origin;
            var orders=new HexOrderPreview(session,origin);
            var target=new MarchTarget(HitKind.Surface,"ground",null,new Vector2(x,z),0,origin);
            var plan=orders.Plan(0,target);
            Assert.IsTrue(plan.accepted,$"{unit.position} -> {x},{z}: {plan.reason}");
            Assert.IsTrue(orders.Submit(0,plan));
            int start=session.Tick;
            for(int i=0;i<4000 && !unit.motor.Arrived;i++) session.Step();
            Debug.Log($"Journey {x},{z} actual={unit.position} steps={session.Tick-start} reason={unit.motor.LastReason}");
            Assert.Less(Vector3.Distance(unit.position,target.UVH),.05f);
            var worldPosition=troops.Arena.World(unit.position);
            Assert.AreEqual(x,worldPosition.x,.05f);
            Assert.AreEqual(z,worldPosition.z,.05f);
        }

        [UnityTest]
        public IEnumerator AcrossOldBoundaryAndFourTiles()
        {
            var field=troops.Session;
            Assert.NotNull(troops.Arena.grid);
            Assert.IsTrue(field.nav.RequestGateStatus("frontier:south",GateStatus.Closed));
            March(264,470);
            March(396,470);
            March(335,475);
            March(325,485);
            // The expanded west wall now puts the old NE sample inside the locked courtyard.
            Assert.IsFalse(field.Order(0, new Vector3(335 - troops.Arena.OriginX, 485 - troops.Arena.OriginZ), "ground"));
            March(365,485);
            March(325,475);
            int count=world.LoadedTiles;
            foreach(float x in new[]{66,594,327})
            {
                world.FlyTo(new Vector3(x,0,477),18,BiomeWorldStreaming.FocusTarget.SystemCity);
                double limit=Now+15;
                yield return null;
                while(world.InFlight && Now<limit) yield return null;
                Assert.IsFalse(world.InFlight);
                yield return new WaitForSecondsRealtime(1.5f);
                Assert.AreSame(field,troops.Session);
                Assert.AreEqual(7,field.traffic.RegisteredBodyCount);
                Assert.AreEqual(7,field.units.Select(u=>u.motor.State.squadId).Distinct().Count());
                Assert.AreEqual(GateStatus.Closed,field.nav.State.gates["frontier:south"].status);
                Debug.Log($"Journey focus={world.Focus} loaded={world.LoadedTiles} initial={count}");
            }
            March(264,470);
        }
    }
}
#endif
