using System;
using System.Linq;
using NUnit.Framework;
using Sanguo.Data;
using UnityEngine;

namespace Sanguo.Tests
{
    public sealed class HexContractTests
    {
        private sealed class Snapshot : IWorldSiteQuery
        {
            public SiteResult Check(Vector2 xz, int revision)
            {
                if (revision != 3) return new SiteResult(3, CityError.Stale);
                return xz.x < 0 ? new SiteResult(3, CityError.Occupied, "west") : new SiteResult(3, CityError.None);
            }
        }

        [Test]
        public void SiteAndMigrationFailClosed()
        {
            var point = new PlayerWorldPoint { cityId = "one", anchorXZ = new Vector2(327, 477) };
            Assert.IsTrue(point.Valid);
            IWorldSiteQuery query = new Snapshot();
            Assert.IsFalse(default(SiteResult).Allowed);
            Assert.IsTrue(query.Check(point.anchorXZ, 3).Allowed);
            Assert.AreEqual(CityError.Stale, query.Check(point.anchorXZ, 2).Reason);
            Assert.AreEqual("west", query.Check(Vector2.left, 3).ConflictCityId);
            point.anchorXZ = new Vector2(float.NaN, 0);
            Assert.IsFalse(point.Valid);
            Assert.AreEqual(SaveSource.Legacy, CitySavePolicy.Select(false, false, false, false, true));
            Assert.AreEqual(SaveSource.Initial, CitySavePolicy.Select(false, false, false, false, false));
            Assert.AreEqual(SaveSource.Committed, CitySavePolicy.Select(true, true, false, false, true));
            Assert.AreEqual(SaveSource.Recover, CitySavePolicy.Select(false, false, true, false, true));
            Assert.AreEqual(SaveSource.Recover, CitySavePolicy.Select(false, true, false, false, true));
            Assert.AreEqual(SaveSource.Recover, CitySavePolicy.Select(false, false, false, true, true));
        }

        [Test]
        public void TwoCitiesCanHaveSouthGateButNeverSharePassage()
        {
            var gate = new SystemGate { localId = "south", fraction = .5f, clearWidth = 2.4f };
            Assert.IsTrue(gate.Valid);
            Assert.AreEqual("west:south:passage", gate.Id("west") + ":passage");
            Assert.AreNotEqual(gate.Id("east"), gate.Id("west"));
            gate.clearWidth = .99f;
            Assert.IsFalse(gate.Valid);
            gate.clearWidth = 2.4f;
            gate.side = 6;
            Assert.IsFalse(gate.Valid);
            gate.localId = "a:b";
            Assert.Throws<ArgumentException>(() => gate.Id("west"));
        }

        [Test]
        public void FineTargetsAndPermissionChangesInvalidateReuse()
        {
            MarchTarget Target(float x) => new(HitKind.Surface, "ground", null, new Vector2(x, 0), 4, Vector2.zero);
            var a = Target(-.2f);
            var b = Target(.2f);
            Assert.AreEqual(a.Hex, b.Hex);
            Assert.AreNotEqual(a.FineKey, b.FineKey);
            Assert.AreEqual(new Vector3(-.2f, 0, 4), a.UVH);
            Assert.Throws<ArgumentException>(() => new MarchTarget(HitKind.Gatehouse, "gate", null, Vector2.zero, 0, Vector2.zero));
            var token = new MarchVersion(1, 2, 3, 4, 5, 6);
            Assert.AreEqual(token, new MarchVersion(1, 2, 3, 4, 5, 6));
            Assert.AreNotEqual(token, new MarchVersion(1, 2, 3, 5, 5, 6));
            Assert.AreNotEqual(token, new MarchVersion(1, 2, 3, 4, 5, 7));
            Assert.Throws<ArgumentOutOfRangeException>(() => new MarchVersion(1, 2, 3, -1, 5, 6));
        }

        [Test]
        public void PendingOccupantMayExitAndInputHasOneOwner()
        {
            var pending = MarchRules.Request(PassageState.Open, false, true);
            Assert.AreEqual(PassageState.PendingClose, pending);
            Assert.IsFalse(MarchRules.CanEnter(pending, false));
            Assert.IsTrue(MarchRules.CanEnter(pending, true));
            Assert.AreEqual(PassageState.Open, MarchRules.Request(pending, true, true));
            Assert.AreEqual(PassageState.Closed, MarchRules.Request(pending, false, false));
            Assert.AreEqual(PassageState.Destroyed, MarchRules.Request(PassageState.Destroyed, false, false));
            Assert.AreEqual(InputOwner.None, MarchRules.Receiver(true, true, true));
            Assert.AreEqual(InputOwner.Management, MarchRules.Receiver(false, true, true));
            Assert.AreEqual(InputOwner.Order, MarchRules.Receiver(false, false, true));
            Assert.AreEqual(InputOwner.Map, MarchRules.Receiver(false, false, false));
        }
    }
}
