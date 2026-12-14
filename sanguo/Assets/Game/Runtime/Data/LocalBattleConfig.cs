using System;
using UnityEngine;

namespace Sanguo.Data
{
    [Serializable]
    public sealed class LocalBattleConfig
    {
        public enum Load { Map, Render, Sim, Full }
        public enum Route { Contact, March, Pan }

        public Load load;
        public Route route;
        public int seed = 42;
        public int redSquads = 1;
        public int blueSquads = 1;
        public int members = 36, attackTicks = 20, damage = 1, ordersPerTick = 2, targetFps = 60;
        public float speed = 2f, attackRange = 3.85f, timeScale = 1f, spacing = .64f;
        public int redArcherPercent, blueArcherPercent;
        public int duelAngle;
        public bool useDuelClearing;
        public float archerRange = 12f;
        public int flightTicks = 12, arrowsPerVolley = 5;
        // Zero selects a fixed count. A zero cap disables the visual effect in either mode.
        public int archersPerArrow;
        public float arcHeight = 1f, arrowSpread = 1f;
        [NonSerialized] public bool continuous;

        public static LocalBattleConfig Minimum() => new LocalBattleConfig
        {
            load = Load.Full, members = 1, size = 8, holdStrength = true, attackRange = 2f, useDuelClearing = true,
            redArcherPercent = 50, blueArcherPercent = 50, archersPerArrow = 3, arrowsPerVolley = 12
        };

        public bool lod;
        public bool holdStrength;
        public float warmup = 15;
        public float duration = 60;
        public Vector3 Center
        {
            get
            {
                if (useDuelClearing && redSquads == 1 && blueSquads == 1)
                    return new Vector3(267, .4f, 474);
                return redSquads <= 2 && blueSquads <= 2
                    ? new Vector3(267, .4f, 471)
                    : new Vector3(274, .4f, 460);
            }
        }
        public float size = 42;
    }
}
