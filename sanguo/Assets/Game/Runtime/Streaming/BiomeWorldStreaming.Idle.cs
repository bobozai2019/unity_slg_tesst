#if UNITY_WEBGL && !UNITY_EDITOR
using UnityEngine;

namespace Sanguo.Streaming
{
    public sealed partial class BiomeWorldStreaming
    {
        [System.Runtime.InteropServices.DllImport("__Internal")]
        private static extern int WorldIdleTransfer(string url);

        private float nextIdle;
        private Vector2 idleCenter;
        private Vector2 panDirection;
        private int idleAtStop, idleTotal;
        private bool idleActive;

        private void SuspendIdle(float now)
        {
            nextIdle = now + 2;
            if (!idleActive) return;
            WorldIdleTransfer(null);
            idleActive = false;
        }

        private void OnDisable() => SuspendIdle(Time.unscaledTime);

        private void TickIdle(float now, Rect visible, int pending, float delta)
        {
            if (!CityZoom || FixedPreloadMargin || decorations == null || decorations.Length == 0 ||
                PauseIdleDownloads || HoldingMap || !visibleReady || flying || pendingZoom ||
                Mathf.Abs(delta) > .01f || pending != 0 || !Application.isFocused)
            {
                SuspendIdle(now);
                return;
            }
            if (now < nextIdle) return;
            nextIdle = now + .4f;
            if (idleTotal >= 8) return;
            Vector2 center = visible.center;
            if (idleTotal == 0 || (center - idleCenter).sqrMagnitude >= 64 * 64)
            {
                panDirection = idleTotal == 0 ? Vector2.zero : (center - idleCenter).normalized;
                idleAtStop = 0;
                idleCenter = center;
            }
            if (idleAtStop >= 2) return;
            Entry best = null;
            float score = float.PositiveInfinity;
            foreach (Entry e in entries)
            {
                Rect tile = e.tile.bounds;
                if (e.loading || e.detail.loading || (tile.Overlaps(visible) &&
                    (e.detail.lease == null || e.detail.prepared)))
                {
                    SuspendIdle(now);
                    return;
                }
                if (e.idleAttempted || e.visited || e.view || e.prepared || e.attempts != 0) continue;
                float dx = Mathf.Max(0, Mathf.Abs(center.x - tile.center.x) - (visible.width + tile.width) * .5f);
                float dz = Mathf.Max(0, Mathf.Abs(center.y - tile.center.y) - (visible.height + tile.height) * .5f);
                if (dx > tile.width || dz > tile.height) continue;
                // Measure screen travel, not metres. A portrait view reaches the
                // top and bottom rows sooner than an equally distant side column.
                dx /= Mathf.Max(1, visible.width);
                dz /= Mathf.Max(1, visible.height);
                Vector2 split = worldBounds.center;
                bool sameRegion = (tile.center.x < split.x) == (center.x < split.x) &&
                    (tile.center.y < split.y) == (center.y < split.y);
                float alignment = Vector2.Dot(panDirection, (tile.center - center).normalized);
                float distance = (dx * dx + dz * dz) * (1 - .65f * alignment) + (sameRegion ? 0 : .01f);
                if (distance >= score) continue;
                best = e;
                score = distance;
            }
            if (best == null) return;
            var file = best.tile.resource;
            string url = Application.streamingAssetsPath.TrimEnd('/') + "/BiomeWorld/" + file.relativeFile + "?v=" + file.sha256;
            if (WorldIdleTransfer(url) != 1) return;
            idleActive = true;
            best.idleAttempted = true;
            idleTotal++;
            idleAtStop++;
        }
    }
}
#endif
