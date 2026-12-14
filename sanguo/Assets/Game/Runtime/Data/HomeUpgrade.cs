using System;
using System.Collections.Generic;
using System.Linq;

namespace Sanguo.Data
{
    public sealed class HomeUpgrade
    {
        public CityLayoutV2 Layout { get; }
        public HexCoord[] Added { get; }
        public HexCoord[] RetainedWall { get; }
        public HexCoord[] Reserved { get; }
        public string Operation { get; } = Guid.NewGuid().ToString("N");

        private static HashSet<HexCoord> Wall(CityLayoutV2 layout) =>
            new(new HexCoord().Disk(layout.innerRadius + layout.wallRings)
                .Where(c => c.Radius > layout.innerRadius));

        public static bool Available(CityLayoutV2 current, bool widen) =>
            widen ? current.wallRings < 3 : current.level < 3;

        public HomeUpgrade(HexHomeLayout rules, CityLayoutV2 current, bool widen)
        {
            if (!rules.Valid(current) || !Available(current, widen))
                throw new ArgumentException("Invalid upgrade");
            Layout = UnityEngine.JsonUtility.FromJson<CityLayoutV2>(UnityEngine.JsonUtility.ToJson(current));
            Layout.layoutRevision++;
            if (widen) Layout.wallRings++;
            else
            {
                Layout.level++;
                Layout.innerRadius += 2;
            }
            var inner = new HexCoord().Disk(Layout.innerRadius).ToArray();
            Added = inner.Where(c => c.Radius > current.innerRadius).ToArray();
            Reserved = inner.Where(rules.Reserved).ToArray();
            var wall = Wall(current);
            wall.IntersectWith(Wall(Layout));
            RetainedWall = wall.OrderBy(c => c.q).ThenBy(c => c.r).ToArray();
        }
    }
}
