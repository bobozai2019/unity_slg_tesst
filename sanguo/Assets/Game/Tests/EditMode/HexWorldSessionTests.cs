using System;
using System.Linq;
using NUnit.Framework;
using Sanguo.Data;
using Sanguo.Simulation;
using UnityEngine;

namespace Sanguo.Tests
{
    public sealed class HexWorldSessionTests
    {
        private WorldSessionState world;
        private const string Gate="frontier:south";

        internal static LocalBattleArena Field(bool city=true)
        {
            var sites=new byte[528*960];
            Array.Fill(sites,(byte)20);
            var arena=LocalBattleArena.FromTerrain(city ? 295 : 95,445,sites);
            if(city)
            {
                arena.systemCities=new[] { new SystemCityGeometry(new SystemCityPlan()) };
                arena.terrace=new TerraceGeometry(new TerracePlan());
            }
            return arena;
        }

        [SetUp]
        public void Open()
        {
            world=new WorldSessionState();
            Assert.IsTrue(world.Switch(()=>Field(),true,()=>true,0),world.LastError);
        }

        [TearDown]
        public void Close() => world.Dispose();

        [Test]
        public void GuardsRemainAtHomeAndEmptyRegionStillAdvances()
        {
            var first=world.Active;
            var enemy=first.units[2];
            var point=enemy.position;
            Assert.IsTrue(first.Order(0,new Vector3(21,13)));
            for(int i=0;i<140 && enemy.count==18;i++) first.Step();
            Assert.That(enemy.count,Is.InRange(1,17));
            int count=enemy.count, blue=first.units[0].count;
            int tick=first.Tick;
            int died=enemy.deaths[17];
            var frozen=enemy.motor.State.members[17].positionUVH;
            Assert.IsTrue(first.nav.RequestGateStatus(Gate,GateStatus.Destroyed));
            Assert.IsTrue(world.Switch(()=>Field(false),false,()=>true,first.Epoch),world.LastError);
            var second=world.Active;
            Assert.AreEqual(2,second.units.Length);
            Assert.IsFalse(second.Stop(0,first.Epoch));
            second.Step();
            second.Step();
            Assert.AreEqual(tick+2,second.Tick);
            Assert.AreEqual(LocalBattleSession.Outcome.Running,second.Result);
            Assert.IsTrue(second.Order(0,new Vector3(26,17)));
            for(int i=0;i<60;i++) second.Step();
            Assert.That(Vector3.Distance(new Vector3(26,17),second.units[0].position),Is.LessThan(.05f));
            Assert.IsTrue(world.Switch(()=>Field(),true,()=>true,second.Epoch),world.LastError);
            var back=world.Active;
            Assert.AreEqual(second.Tick,back.Tick);
            Assert.AreEqual(blue,back.units[0].count);
            var restored=back.units.Single(u=>u.motor.State.squadId==enemy.motor.State.squadId);
            Assert.AreEqual(count,restored.count);
            Assert.AreEqual(point,restored.position);
            Assert.AreEqual(died,restored.deaths[17]);
            Assert.AreEqual(frozen,restored.motor.State.members[17].positionUVH);
            Assert.AreEqual(GateStatus.Destroyed,back.nav.State.gates[Gate].status);
            Assert.AreEqual(7,back.traffic.RegisteredBodyCount);
            world.Dispose();
            Open();
            Assert.AreEqual(GateStatus.Open,world.Active.nav.State.gates[Gate].status);
            Assert.AreEqual(18,world.Active.units[2].count);
        }

        [Test]
        public void CandidateFailuresLeaveOriginalSessionUsable()
        {
            var field=world.Active;
            int saves=0;
            bool Commit() { saves++;return false; }
            Assert.IsFalse(world.Switch(()=>throw new InvalidOperationException("load"),true,Commit,field.Epoch));
            Assert.IsFalse(world.Switch(()=>{ var bad=Field();Array.Fill(bad.blocked,true);return bad; },true,Commit,field.Epoch));
            Assert.IsFalse(world.Switch(()=>{ field.Step();return Field(false); },false,Commit,field.Epoch));
            Assert.IsFalse(world.Switch(()=>Field(),true,Commit,field.Epoch-1));
            Assert.Zero(saves);
            Assert.IsFalse(world.Switch(()=>Field(false),false,Commit,field.Epoch));
            Assert.AreEqual(1,saves);
            Assert.AreSame(field,world.Active);
            Assert.IsTrue(field.Order(0,new Vector3(27,18)));
            field.Step();
            Assert.Less(field.units[0].position.y,21);
        }

        [Test]
        public void OccupiedGateAndLiveReservationPreventRelocation()
        {
            var field=world.Active;
            var links=field.nav.Map.connectors.Where(c=>c.gateId==Gate).ToArray();
            var door=(links[0].entryUVH+links[1].entryUVH)*.5f;
            var motor=field.units[5].motor;
            Assert.IsTrue(motor.Move(door,Gate+":passage"),motor.LastReason);
            Assert.IsTrue(field.traffic.TryAcquire(Gate,motor.State.squadId));
            Assert.IsFalse(field.CanRelocate);
            field.traffic.CancelOwner(motor.State.squadId);
            for(int i=0;i<140 && !motor.Arrived;i++) field.Step();
            Assert.IsTrue(motor.Stop());
            Assert.AreEqual(Gate+":passage",motor.State.anchorSurfaceId);
            Assert.IsFalse(field.nav.RequestGateStatus(Gate,GateStatus.Closed));
            Assert.IsFalse(world.Switch(()=>Field(false),false,()=>true,field.Epoch));
            Assert.IsTrue(motor.Move(new Vector3(48,47),"ground"),motor.LastReason);
            for(int i=0;i<160 && !motor.Arrived;i++) field.Step();
            Assert.AreEqual(GateStatus.Closed,field.nav.State.gates[Gate].status);
            Assert.IsTrue(field.CanRelocate);
        }
    }
    public sealed class HexContactTests
    {
        private static WorldSessionState.Regiment At(int id,Vector3 p,string surface="ground")
        {
            return new WorldSessionState.Regiment
            {
                id=WorldSessionState.Snapshot.Identity(id),surface=surface,
                sourceOrigin=new Vector3(295,445,0),anchor=p,heading=Vector2.up,count=36,
                deaths=new int[36],frozen=new Vector3[36],deathSurfaces=new string[36]
            };
        }

        [Test]
        public void PendingAndReopenedGateInvalidateContactCache()
        {
            var arena=HexWorldSessionTests.Field();
            var snapshot=new WorldSessionState.Snapshot();
            using var geometry=LocalBattleSession.Deploy(arena);
            var parts=geometry.nav.Map.connectors.Where(c=>c.gateId=="frontier:south").ToArray();
            Vector3 center=(parts[0].entryUVH+parts[1].entryUVH)*.5f;
            var outside=parts.OrderBy(c=>c.entryUVH.y).First().entryUVH+Vector3.down;
            var blue=At(0,outside);
            var red=At(2,center,"frontier:south:passage");
            snapshot.roster.Add(blue.id,blue);
            snapshot.roster.Add(red.id,red);
            using var field=LocalBattleSession.Resume(arena,snapshot,true,false);
            field.Step();
            Assert.AreEqual(2,field.Attacking);
            long sweeps=field.ContactSweeps;
            field.Step();
            Assert.AreEqual(sweeps,field.ContactSweeps);
            Assert.IsFalse(field.nav.RequestGateStatus("frontier:south",GateStatus.Closed));
            field.Step();
            Assert.Greater(field.ContactSweeps,sweeps);
            Assert.IsTrue(field.nav.RequestGateStatus("frontier:south",GateStatus.Open));
            field.Step();
            Assert.AreEqual(2,field.Attacking);
            Assert.Positive(field.FilteredPairs);
            Assert.Positive(field.StepTicks);
        }

        [Test]
        public void NaturalHillCountsGroundHeightForContact()
        {
            const string assets = "Assets/Game/Content/";
            const string city = assets+"Definitions/SystemCity/";
            var heights = UnityEditor.AssetDatabase.LoadAssetAtPath<TextAsset>(assets+"Shared/PlayerCity/Sites.bytes").bytes;
            var plan = UnityEditor.AssetDatabase.LoadAssetAtPath<TextAsset>(city+"Frontier.json").text;
            var arena = LocalBattleArena.FromTerrain(295,445,heights);
            arena.navigation = UnityEditor.AssetDatabase.LoadAssetAtPath<Sanguo.Navigation.PrebakedNavigationCatalog>(
                city+"FourBiomesNavigation.asset");
            arena.systemCities = System.Array.ConvertAll(SystemCityRoster.Read(plan), p => new SystemCityGeometry(p));
            arena.terrace = new TerraceGeometry(new TerracePlan());
            arena.grid = new FourBiomesGrid(heights,arena.systemCities,arena.terrace,arena.navigation.hillRoads);
            foreach (float x in new[] {520.8f,520f})
            {
                var snapshot = new WorldSessionState.Snapshot();
                var a = At(0,new Vector2(517,28)-arena.grid.Origin);
                var b = At(2,new Vector2(x,28)-arena.grid.Origin);
                snapshot.roster.Add(a.id,a);
                snapshot.roster.Add(b.id,b);
                using var field = LocalBattleSession.Resume(arena,snapshot,true,false);
                Assert.IsTrue(field.nav.CanSweep("ground",a.anchor,b.anchor));
                Assert.Less(Vector2.Distance(a.anchor,b.anchor),3.85f);
                bool close = Vector3.Distance(arena.World(a.anchor),arena.World(b.anchor)) <= 3.85f;
                Assert.AreEqual(x==520f,close);
                field.Step();
                Assert.AreEqual(close ? 2 : 0,field.Attacking);
            }
        }

        [Test]
        public void CliffPreventsContactAcrossHeightDiscontinuity()
        {
            var arena=HexWorldSessionTests.Field();
            using var geometry=LocalBattleSession.Deploy(arena);
            var nav=geometry.nav;
            var top=nav.Map.surfaces.Single(s=>s.surfaceId=="ridge:top");
            var snapshot=new WorldSessionState.Snapshot();
            Vector3 high=default, low=default;
            bool found=false;
            foreach(var p in top.walkPolygonUV)
            {
                Vector2 direction=(p-new Vector2(15,32)).normalized;
                var inner=p-direction*1.16f;
                var outer=p+direction*1.16f;
                high=new Vector3(inner.x,inner.y,3);
                low=outer;
                if(!nav.IsWalkable(high,"ridge:top") || !nav.IsWalkable(low,"ground")) continue;
                found=true;
                break;
            }
            Assert.IsTrue(found);
            Assert.Less(Vector3.Distance(low,high),3.85f);
            var a=At(0,high,"ridge:top");
            var b=At(2,low);
            snapshot.roster.Add(a.id,a);
            snapshot.roster.Add(b.id,b);
            using var field=LocalBattleSession.Resume(arena,snapshot,true,false);
            for(int i=0;i<40;i++) field.Step();
            Assert.Zero(field.Attacking);
            Assert.AreEqual(36,field.units[0].count);
            Assert.AreEqual(36,field.units[2].count);
        }
    }

    public sealed class HexRegimentTests
    {
        [Test]
        public void WholeFormationClimbsAndStopsOnPlateau()
        {
            using var field=LocalBattleSession.Deploy(HexWorldSessionTests.Field());
            var goal=new Vector3(15,32,3);
            Assert.IsTrue(field.Order(0,goal,"ridge:top"),field.units[0].motor.LastReason);
            var motor=field.units[0].motor;
            bool ramp=false;
            for(int i=0;i<500 && !motor.Arrived;i++)
            {
                field.Step();
                var state=motor.State;
                ramp|=state.anchorSurfaceId=="ridge:south" || state.anchorSurfaceId=="ridge:north";
                foreach(var member in state.members)
                {
                    if(member.localState==SquadStatus.Dead) continue;
                    Assert.AreEqual(state.anchorSurfaceId,member.surfaceId);
                    var expected=state.anchorUVH+(Vector3)motor.Layout.Offset(member.slotIndex,state.headingUV);
                    Assert.Less(Vector3.Distance(expected,member.positionUVH),.001f);
                }
            }
            Assert.IsTrue(ramp);
            Assert.Less(Vector3.Distance(goal,motor.State.anchorUVH),.05f);
            Assert.IsTrue(field.Stop(0,field.Epoch));
        }
    }
}
