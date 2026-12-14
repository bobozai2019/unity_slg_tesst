using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Sanguo.Streaming
{
    [RequireComponent(typeof(Camera))]
    public sealed partial class BiomeWorldStreaming : MonoBehaviour
    {
        [Serializable]
        public sealed class Tile
        {
            public Rect bounds;
            public string prefabPath;
            public BundleResourceDefinition resource;
        }

        [SerializeField] private Rect worldBounds;
        [SerializeField] private Tile[] tiles;
        [SerializeField] private BundleResourceDefinition palette;
        [SerializeField] private BundleResourceDefinition[] decorations;
        [SerializeField] private Vector3[] surfacePositions;
        [SerializeField, Min(1f)] private float minimumZoomSize = 16f;
        [SerializeField, Min(1f)] private float maximumZoomSize = 64f;
        [SerializeField, Min(1f)] private float simplifiedDetailSize = 38f;
        [SerializeField, Min(1f)] private float reducedCanopySize = 51f;
        [SerializeField] private Renderer overview;
        [SerializeField, Min(1f)] private float overviewSize = 104f;

        private const float PreloadPadding = 29f;
        private const float OverviewHysteresis = 12f;
        private const float RetentionSeconds = 4f;
        private const int ConcurrentLoads = 3;
        private const int RetainedLimit = 4;
        private const float ApproachSize = 140f;
        private readonly List<Entry> inactive = new();
        private float previousSize;
        private float approachUntil;
        private bool revisitOnly;
        private Vector3 overviewOrigin;
        private Vector3 lastPan;
        private float panIdleSince;
        private bool panPending;
        // Leave time for a second sample before a short swipe ends. Older
        // single-layer downloads still need a longer head start.
        private const float LayeredHeadStart = .42f;
        private const float PanProtection = 1.8f;
        private float nextPanHint;
        private float lastPanHint;
        private int panHintRequests;
        private Vector3 lastHintFocus;
        private float protectPanUntil;
        private float inwardUntil;
        private bool memoryPressure;

        private sealed class Entry
        {
            public Tile tile;
            public GameObject view;
            public BiomeTileLod lod;
            public Vector4 clearing;
            public object lease;
            public UnityEngine.Object prepared;
            public Decoration detail;
            public Vector3 surfacePosition;
            public object preparedLease;
            public bool loading;
            public bool visited;
            public bool idleAttempted;
            public bool reportedVisible;
            public float priority;
            public float lastWanted = float.NegativeInfinity;
            public float retryAt, started;
            public int ticket, attempts;
        }

        private sealed class Decoration
        {
            public BundleResourceDefinition resource;
            public bool loading;
            public int attempts;
            public float retryAt;
            public GameObject prepared;
            public object lease;
        }

        private Camera view;
        private Entry[] entries;
        private LocalAssetBundleSource source;
        private object paletteLease;
        private bool closed;
        private bool paletteLoading;
        private float paletteRetry;
        private int loads, releases, failures;
        private bool diagnostics;
        private bool reportFootprint;
        private bool visibleReady;
        private float desiredSize;
        private Vector2 zoomAnchor;
        private bool pendingZoom;
        private bool flying;
        private Vector3 flightTarget, flightPoint, flightOrigin;
        private float flightElapsed, flightStartDxf, flightEndDxf;
        private float lensSize, lensDxf;
        public bool HoldingMap { get; set; }
        public bool PauseIdleDownloads { get; set; }
        public bool FixedPreloadMargin { get; set; }
        public bool HomeDetail { get; set; }
        private const float CityMapMinimum = 2.2f;
        private bool cityLensEnabled;
        private bool CityZoom => cityLensEnabled && overview && minimumZoomSize == CityMapMinimum;
        public float CurrentDxf
        {
            get
            {
                if (lensSize != view.orthographicSize)
                {
                    lensSize = view.orthographicSize;
                    lensDxf = CityZoomLens.FromSize(lensSize);
                }
                return lensDxf;
            }
        }
        private bool cityFlight, enteringCity;
        private float anchorHeight;
        public void EnableCityZoom()
        {
            minimumZoomSize = CityMapMinimum;
            cityLensEnabled = true;
        }
        public bool HasOverview => overview;
        public bool OverviewOnly => overviewOnly;
        public bool ShowingOverview => overview && overview.enabled;
        public float MinimumSize { get => minimumZoomSize; set => minimumZoomSize = value; }
        public int LoadedTiles
        {
            get
            {
                int count = 0;
                foreach (var entry in entries)
                    if (entry.view && entry.view.activeSelf) count++;
                return count;
            }
        }
        public int CachedTiles => entries.Count(e => e.view && !e.view.activeSelf);
        public bool InFlight => flying;
        public const float KeepSeconds=RetentionSeconds;
        public int Requests => entries.Count(e=>e.loading || e.detail?.loading == true)+(paletteLoading?1:0);
        public int Prepared => entries.Count(e=>e.prepared || e.detail?.prepared);
        public int Leases => entries.Sum(e=>(e.lease!=null?1:0)+(e.preparedLease!=null?1:0)+(e.detail?.lease!=null?1:0))+(paletteLease!=null?1:0);
        public int Retrying => entries.Count(e=>e.attempts>0 && e.attempts<3 && !e.loading);
        public int Failures => failures;
        public int Installed => loads;
        public int Released => releases;
        public bool HasFailedTiles => failures>0 && entries.Any(e=>e.attempts>0 && Time.unscaledTime-e.lastWanted<=RetentionSeconds);
        public bool ViewReady => visibleReady && !ShowingOverview && !InFlight;
        public void RetryFailed()
        {
            foreach(var e in entries)
            {
                if(!e.loading) { e.attempts=0; e.retryAt=0; }
                if (e.detail != null) { e.detail.attempts = 0; e.detail.retryAt = 0; }
            }
            paletteAttempts=0;
            paletteRetry=0;
        }
        private int paletteAttempts;
#if UNITY_EDITOR
        public Action<string,Action<GameObject,string>> TileLoaderForTests;
#endif
        public Vector3 Focus => GroundPoint(new Vector2(.5f,.5f), 0);

        public void Interrupt()
        {
            flying = pendingZoom = false;
            desiredSize = view.orthographicSize;
        }

        public enum FocusTarget { Automatic, Player, SystemCity, Empty }
        public FocusTarget Target { get; private set; }
        public void ResumeMapFocus() => Target = FocusTarget.Automatic;

        public void FlyTo(Vector3 target, float size, FocusTarget focus = FocusTarget.Automatic)
        {
            Target = focus;
            zoomAnchor = new Vector2(.5f,.5f);
            anchorHeight = target.y;
            cityFlight = false;
            flightPoint = GroundPoint(zoomAnchor, anchorHeight);
            flightTarget = target;
            float min = CityZoom && HomeDetail && focus == FocusTarget.Player
                ? CityZoomLens.Size(CityZoomLens.DetailHard) : minimumZoomSize;
            desiredSize = Mathf.Clamp(size, min, WorldFitSize());
            flying = pendingZoom = true;
        }

        public void FlyCity(Vector3 target, bool entering)
        {
            flightEndDxf = entering ? CityZoomLens.Home : CityZoomLens.Tactical;
            FlyTo(target, CityZoomLens.Size(flightEndDxf), entering ? FocusTarget.Player : FocusTarget.Automatic);
            flightOrigin = flightPoint;
            flightStartDxf = CurrentDxf;
            flightElapsed = 0;
            enteringCity = entering;
            cityFlight = true;
        }

        private void SampleCityFlight(ref float size, ref Vector3 point)
        {
            // EnterCity pans for 300 ms, holds for 100 ms, then zooms for 200 ms.
            // ExitCity pans and zooms concurrently. A gesture may interrupt either phase.
            flightElapsed += Time.unscaledDeltaTime;
            float pan = Mathf.Clamp01(flightElapsed / (enteringCity ? .3f : .5f));
            point = Vector3.Lerp(flightOrigin, flightTarget, Mathf.SmoothStep(0, 1, pan));
            float ease = CityZoomLens.FlightProgress(flightElapsed, enteringCity);
            lensDxf = Mathf.Lerp(flightStartDxf, flightEndDxf, ease);
            size = lensSize = ease >= 1 ? desiredSize : CityZoomLens.Size(lensDxf);
            if (pan >= 1) point = flightTarget;
        }

        public void BeginPinch(Vector2 anchor)
        {
            Interrupt();
            if (!overviewOnly || view.orthographicSize > ApproachSize) return;
            // At touch-down the direction is unknown. Only warm previously installed
            // tiles here, so two-finger pans do not fetch unexplored terrain.
            zoomAnchor = anchor;
            bool settledPan = panPending && Time.unscaledTime - panIdleSince >= .12f;
            if (settledPan)
            {
                panPending = false;
                overviewOrigin = lastPan;
            }
            revisitOnly = !settledPan && (approachUntil <= Time.unscaledTime || revisitOnly);
            approachUntil = Mathf.Max(approachUntil, Time.unscaledTime + .15f);
        }

        public void Pinch(float ratio, Vector2 anchor, float height)
        {
            if (CityZoom)
            {
                ZoomToDxf(CityZoomLens.Gesture(CurrentDxf, ratio, HomeDetail), anchor, height);
                return;
            }
            ApplyZoom(Mathf.Clamp(view.orthographicSize * ratio, minimumZoomSize, WorldFitSize()), anchor, height);
        }

        public void ZoomToDxf(float dxf, Vector2 anchor, float height)
        {
            if (!CityZoom) return;
            lensDxf = Mathf.Clamp(dxf, HomeDetail ? CityZoomLens.DetailHard : CityZoomLens.Hard, CityZoomLens.Maximum);
            lensSize = CityZoomLens.Size(lensDxf);
            ApplyZoom(Mathf.Min(lensSize, WorldFitSize()), anchor, height);
        }

        private void ApplyZoom(float size, Vector2 anchor, float height)
        {
            flying = false;
            desiredSize = size;
            zoomAnchor = anchor;
            anchorHeight = height;
            pendingZoom = true;
            UpdateOverviewCamera(true);
        }
        private int lodLevel;
        private float initialCameraDistance;
        private float lastFit;
        private bool overviewOnly;
        private bool atWorldFit;
        private bool reportedSurface;
        private Quaternion detailRotation;
        private static readonly Quaternion MapRotation = Quaternion.Euler(90f,0f,0f);

        public void Configure(Rect bounds, Tile[] definitions, BundleResourceDefinition sharedPalette)
        {
            worldBounds = bounds;
            tiles = definitions;
            palette = sharedPalette;
            decorations = null;
            surfacePositions = null;
        }

#if UNITY_EDITOR
        // Only the Web build's scene copy is configured this way. The editor and
        // legacy single-bundle worlds use the original Landscape prefabs directly.
        public void ConfigureLayers(BundleResourceDefinition shared, BundleResourceDefinition[] surfaces,
            BundleResourceDefinition[] details, Vector3[] positions)
        {
            if (surfaces.Length != tiles.Length || details.Length != tiles.Length || positions.Length != tiles.Length)
                throw new InvalidDataException("Layer count does not match landscape tiles");
            for (int i = 0; i < tiles.Length; i++)
            {
                if (tiles[i].resource.key != surfaces[i].key || details[i].assetName != tiles[i].prefabPath.ToLowerInvariant())
                    throw new InvalidDataException("Mismatched landscape layers at " + i);
                tiles[i].resource = surfaces[i];
            }
            palette = shared;
            decorations = details;
            surfacePositions = positions;
        }
#endif

        public void ConfigureOverview(Renderer background)
        {
            overview = background;
        }

        private void Awake()
        {
            Application.lowMemory += OnLowMemory;
            Application.targetFrameRate = 60;
            view = GetComponent<Camera>();
            desiredSize = view.orthographicSize;
            if (overview)
            {
                detailRotation = transform.rotation;
                // Start in the same orientation as the first wheel or pinch sample.
                Vector3 center = Focus;
                transform.rotation = DetailOrientation(view.orthographicSize);
                transform.position = center - transform.forward * ((transform.position.y - center.y) / -transform.forward.y);
                initialCameraDistance = Vector3.Distance(transform.position,GroundPoint(new Vector2(.5f,.5f),0f));
                lastFit = WorldFitSize();
                overview.enabled = true;
            }
            entries = tiles.Select(tile => new Entry { tile = tile }).ToArray();
            diagnostics = Application.absoluteURL.Contains("streaming=1", StringComparison.Ordinal);
#if !UNITY_EDITOR
            string root = Application.streamingAssetsPath.TrimEnd('/') + "/BiomeWorld";
            if (decorations != null && decorations.Length > 0)
            {
                for (int i = 0; i < entries.Length; i++)
                {
                    entries[i].tile.resource.surface = true;
                    entries[i].surfacePosition = surfacePositions[i];
                    entries[i].detail = new Decoration { resource = decorations[i] };
                }
            }
            var resources = tiles.Select(tile => tile.resource).Append(palette)
                .Concat(decorations ?? Array.Empty<BundleResourceDefinition>()).ToArray();
            source = root.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                ? LocalAssetBundleSource.FromHttp(root, resources)
                : new LocalAssetBundleSource(Path.GetFullPath(root), resources);
#endif
        }

        public Vector3 LimitMotion(Vector3 desired)
        {
            if (atWorldFit) return transform.position;
            desired = ClampPosition(desired,view.orthographicSize);
            if (overview) return desired;
            if (entries==null || !Ready(Footprint(transform.position))) return transform.position;
            if (Ready(Footprint(desired))) return desired;

            // Stop at the last covered view if the drag catches up to a download.
            Vector3 current = transform.position;
            float low = 0f, high = 1f;
            for (int i=0;i<10;i++)
            {
                float mid = (low+high)*.5f;
                if (Ready(Footprint(Vector3.Lerp(current,desired,mid)))) low = mid;
                else high = mid;
            }
            return Vector3.Lerp(current,desired,low);
        }

        public void RequestZoom(float wheel,Vector2 anchor, float height = 0)
        {
            if (flying) Interrupt();
            anchorHeight = height;
            // Some input backends express a wheel notch in lines, others in multiples of 120.
            float steps = Mathf.Abs(wheel)>8f ? wheel/120f : wheel;
            if (CityZoom)
            {
                Pinch(1 / (1 + .1f * Mathf.Clamp(steps, -4, 4)), anchor, height);
                return;
            }
            float speed = overview ? Mathf.Lerp(.31f,.49f,Mathf.InverseLerp(56f,300f,desiredSize)) : .16f;
            float limit = overview ? WorldFitSize() : maximumZoomSize;
            desiredSize = Mathf.Clamp(desiredSize*Mathf.Exp(-speed*Mathf.Clamp(steps,-4f,4f)),minimumZoomSize,limit);
            zoomAnchor = anchor;
            pendingZoom = !Mathf.Approximately(desiredSize,view.orthographicSize);
        }

        private Vector3 ClampPosition(Vector3 position,float size)
        {
            Rect rect = Footprint(position,size);
            var correction = new Vector3(
                ClampCorrection(rect.xMin,rect.xMax,worldBounds.xMin,worldBounds.xMax), 0,
                ClampCorrection(rect.yMin,rect.yMax,worldBounds.yMin,worldBounds.yMax));
            // A saved home can be one unit from the edge. Permit framing that point
            // in management view, without letting players pan past it.
            if ((Target == FocusTarget.Player || cityFlight && enteringCity) && CityZoom && size < CityZoomLens.Size(400))
            {
                Vector3 focus = GroundPoint(Vector2.one * .5f, flightTarget.y) + position - transform.position;
                float blend = Mathf.InverseLerp(CityZoomLens.Size(400), CityZoomLens.Size(CityZoomLens.Exit), size);
                Vector3 limit = flightTarget - focus;
                float Relax(float d,float edge) => Mathf.Lerp(d,Mathf.Clamp(edge,Mathf.Min(0,d),Mathf.Max(0,d)),blend);
                correction.x = Relax(correction.x,limit.x);
                correction.z = Relax(correction.z,limit.z);
            }
            position += correction;
            return position;
        }

        private Vector3 ZoomPosition(float size)
        {
            Vector3 offset = GroundPoint(zoomAnchor,0f)-GroundPoint(new Vector2(.5f,.5f),0f);
            return ClampPosition(transform.position+offset*(1f-size/view.orthographicSize),size);
        }

        private float WorldFitSize()
        {
            return Mathf.Max(worldBounds.width/Mathf.Max(.1f,view.aspect),worldBounds.height)*.5125f;
        }

        private Quaternion DetailOrientation(float size)
        {
            float close = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(200, 80, size));
            return Quaternion.Slerp(detailRotation, Quaternion.Euler(45, 0, 0), close);
        }

        private void UpdateOverviewCamera(bool direct = false)
        {
            if (!reportedSurface)
            {
                reportedSurface = true;
                if (diagnostics) Debug.Log("[BiomeWorld] overview surface ready");
            }
            float fit = WorldFitSize();
            bool viewResized = !Mathf.Approximately(fit,lastFit);
            lastFit = fit;
            if (viewResized && atWorldFit)
            {
                desiredSize = fit;
                pendingZoom = true;
            }
            if (!pendingZoom) return;
            float goal = Mathf.Min(desiredSize,fit);
            float t = direct ? 1f : 1f - Mathf.Exp(-(flying ? 6f : 14f) * Time.unscaledDeltaTime);
            float size = direct ? goal : Mathf.Exp(Mathf.Lerp(Mathf.Log(view.orthographicSize), Mathf.Log(goal), t));
            if (Mathf.Abs(size - goal) < goal * .001f) size = goal;
            Vector3 point = GroundPoint(zoomAnchor, anchorHeight);
            if (flying && cityFlight) SampleCityFlight(ref size, ref point);
            float tilt = Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(overviewSize,520f,size));
            Quaternion rotation = Quaternion.Slerp(DetailOrientation(size), MapRotation, tilt);
            Vector3 forward = rotation*Vector3.forward;
            Vector2 anchor = zoomAnchor-new Vector2(.5f,.5f);
            Vector3 offset = rotation*new Vector3(anchor.x*2f*size*view.aspect,anchor.y*2f*size,0f);
            if (flying && !cityFlight)
            {
                // Progress independently of the clamped camera near the map edges.
                flightPoint = Vector3.Lerp(flightPoint, flightTarget, t);
                point = flightPoint;
                if ((point - flightTarget).sqrMagnitude < .0001f) point = flightTarget;
            }
            Vector3 focus = point-offset+forward*((offset.y-point.y)/forward.y);
            atWorldFit = size>=fit-.01f;
            if (atWorldFit) focus = new Vector3(worldBounds.center.x,0f,worldBounds.center.y);
            float distance = Mathf.Max(initialCameraDistance,1.44f*size+43f);
            view.orthographicSize = size;
            view.farClipPlane = Mathf.Max(1000f,distance+size*2.15f);
            transform.SetPositionAndRotation(focus-forward*distance,rotation);
            if (!atWorldFit) transform.position = ClampPosition(transform.position,size);
            pendingZoom = size != goal || (flying && !atWorldFit && point != flightTarget);
            if (!pendingZoom) flying = false;
            if (diagnostics && !pendingZoom) Debug.Log($"[BiomeWorld] zoom size={size:F2} fit={fit:F2} whole={atWorldFit}");
        }

        private static float ClampCorrection(float min,float max,float worldMin,float worldMax)
        {
            if (max-min>worldMax-worldMin) return (worldMin+worldMax-min-max)*.5f;
            return min<worldMin ? worldMin-min : Mathf.Min(0f,worldMax-max);
        }

        private Vector3 GroundPoint(Vector2 viewport,float height)
        {
            Ray ray = view.ViewportPointToRay(new Vector3(viewport.x,viewport.y,0f));
            return ray.GetPoint((height-ray.origin.y)/ray.direction.y);
        }

        private Rect Footprint(Vector3 position,float size = 0f)
        {
            Vector3 delta = position-transform.position;
            float scale = size>0f ? size/view.orthographicSize : 1f;
            var low = new Vector2(.5f-.5f*scale,.5f-.5f*scale);
            var high = new Vector2(.5f+.5f*scale,.5f+.5f*scale);
            var bounds = new Bounds(GroundPoint(low,-.5f)+delta,Vector3.zero);
            bounds.Encapsulate(GroundPoint(new Vector2(low.x,high.y),-.5f)+delta);
            bounds.Encapsulate(GroundPoint(new Vector2(high.x,low.y),-.5f)+delta);
            bounds.Encapsulate(GroundPoint(high,-.5f)+delta);
            Vector3 elevation = view.transform.forward*(17.5f/view.transform.forward.y);
            Bounds elevated = bounds;
            elevated.center += elevation;
            bounds.Encapsulate(elevated);
            return Rect.MinMaxRect(bounds.min.x,bounds.min.z,bounds.max.x,bounds.max.z);
        }

        private bool Ready(Rect rect)
        {
            foreach (Entry entry in entries)
                if (entry.tile.bounds.Overlaps(rect) && !entry.view) return false;
            return true;
        }

        private void PredictPan(float now, float delta, out Rect? lead)
        {
            lead = null;
            Vector3 point = Focus;
            if (flying || Mathf.Abs(delta) > .01f || view.orthographicSize > ApproachSize)
            {
                overviewOrigin = lastPan = point;
                panPending = false;
                return;
            }
            if ((point - lastPan).sqrMagnitude > .25f)
            {
                lastPan = point;
                panIdleSince = now;
                panPending = (point - overviewOrigin).sqrMagnitude >= 64 * 64;
                approachUntil = 0;
                // Give the centre of the next view a head start on slow connections.
                // Sample only while dragging. Don't keep requesting a moving perimeter.
                Vector3 travel = point - overviewOrigin;
                if (HoldingMap && !FixedPreloadMargin && tiles.Length > 0 &&
                    now >= nextPanHint && travel.sqrMagnitude >= 12 * 12)
                {
                    // For a sustained drag cover the footprint at the actual overview
                    // exit. Vertical tiles are deeper than they are wide.
                    Vector3 direction = travel.normalized;
                    Rect tile = tiles[0].bounds;
                    float reach = Mathf.Min(tile.width, view.orthographicSize / Mathf.Abs(view.transform.forward.y));
                    float size = reducedCanopySize;
                    if (panPending)
                    {
                        reach = Mathf.Lerp(tile.width, tile.height, Mathf.Abs(direction.z));
                        size = overviewSize - OverviewHysteresis;
                    }
                    // Keep the full exit footprint for the first two pairs.
                    // A brief release between swipes must not buy another pair.
                    Vector3 moved = point - lastHintFocus;
                    // A two-finger translation can briefly change the pinch
                    // ratio. Yield bandwidth, but keep counting the same swipe.
                    if (now - lastPanHint >= PanProtection || Mathf.Abs(moved.x) >= tile.width ||
                        Mathf.Abs(moved.z) >= tile.height) panHintRequests = 0;
                    if (panHintRequests < 4)
                    {
                        lead = Footprint(transform.position + direction * reach, size);
                        revisitOnly = false;
                    }
                }
            }
            if (!panPending || now - panIdleSince < .12f || HoldingMap) return;
            panPending = false;
            overviewOrigin = point;
            zoomAnchor = Vector2.one * .5f;
            revisitOnly = false;
            approachUntil = now + .5f;
        }

        private void LateUpdate()
        {
            if (closed) return;
            float now = Time.unscaledTime;
#if UNITY_WEBGL && !UNITY_EDITOR
            if (overviewOnly || HoldingMap || PauseIdleDownloads || flying || pendingZoom ||
                memoryPressure || !Application.isFocused) SuspendIdle(now);
#endif
            foreach(var e in entries)
            {
                if(e.loading && now-e.started>15)
                {
                    e.ticket++;
                    Complete(e,null,null,"timeout");
                }
                if(!e.loading && now-e.lastWanted>RetentionSeconds)
                {
                    e.attempts=0;
                    e.retryAt=0;
                }
            }
            if (overview)
            {
                if (CityZoom && !pendingZoom && !HoldingMap &&
                    CurrentDxf < (HomeDetail ? CityZoomLens.DetailRest : CityZoomLens.Rest))
                    ZoomToDxf(CityZoomLens.Rebound(CurrentDxf, Time.unscaledDeltaTime, HomeDetail), zoomAnchor, anchorHeight);
                UpdateOverviewCamera();
                bool useOverview = view.orthographicSize>=overviewSize
                    || (overviewOnly && view.orthographicSize>=overviewSize - OverviewHysteresis);
                if (overviewOnly!=useOverview)
                {
                    overviewOnly = useOverview;
                    panHintRequests = 0;
                    reportFootprint = diagnostics && !overviewOnly;
                    panPending = false;
                    if (overviewOnly) overviewOrigin = lastPan = Focus;
                    if (diagnostics) Debug.Log($"[BiomeWorld] overview only={overviewOnly}");
                }
            }

            float size = view.orthographicSize;
            float delta = previousSize > 0 ? size - previousSize : 0;
            previousSize = size;
            if (delta < -.01f && size <= ApproachSize)
            {
                protectPanUntil = 0;
                inwardUntil = now + .15f;
                revisitOnly = false;
                approachUntil = now + .25f;
            }
            if (delta > .01f) inwardUntil = 0;
            if (delta > .01f || !overviewOnly || size > ApproachSize) approachUntil = 0;
            Rect? lead = null;
            if (overviewOnly && !memoryPressure) PredictPan(now, delta, out lead);
            bool approaching = overviewOnly && (lead.HasValue || now < approachUntil) && !memoryPressure;
            if (overviewOnly)
            {
                overview.enabled = true;
                visibleReady = false;
                if (!approaching)
                {
                    RetireUnused(now);
                    return;
                }
            }
            if (source!=null && paletteLease==null)
            {
                if (!paletteLoading && paletteAttempts<3 && now>=paletteRetry)
                {
                    paletteLoading = true;
                    source.Load(palette.key, (lease,error) =>
                    {
                        paletteLoading = false;
                        if (closed) { if (lease!=null) source.Release(lease); return; }
                        if (lease!=null) paletteLease = lease;
                        else { paletteAttempts++; paletteRetry = Time.unscaledTime+2f; failures++; Log("palette retry",error); }
                    });
                }
                return;
            }

            Rect visible = Footprint(transform.position);
            Rect zoomView = visible;
            if (pendingZoom && !overview)
            {
                Vector3 candidate = ZoomPosition(desiredSize);
                zoomView = Footprint(candidate,desiredSize);
                if (Ready(zoomView))
                {
                    view.orthographicSize = desiredSize;
                    transform.position = candidate;
                    visible = zoomView;
                    pendingZoom = false;
                    if (diagnostics) Debug.Log($"[BiomeWorld] zoom size={view.orthographicSize:F2}");
                }
            }

            // Project the next detail footprint around the actual pinch anchor.
            if (approaching)
            {
                float target = overviewSize - OverviewHysteresis;
                zoomView = lead ?? Footprint(ZoomPosition(target), target);
            }
            else UpdateLod();

            float speed = FixedPreloadMargin ? 0 : Mathf.Max(0, delta) / Mathf.Max(.001f, Time.unscaledDeltaTime);
            // Fade out speculation before the overview band. A fast outgoing pinch
            // otherwise downloads the row beyond the last possible detailed view.
            float edge = overviewSize - OverviewHysteresis;
            float fade = overview ? Mathf.InverseLerp(edge, edge - 2 * OverviewHysteresis, size) : 1f;
            float padding = memoryPressure || overviewOnly ? 0 : fade * (PreloadPadding + Mathf.Min(24f, speed * .12f));
            Rect preload = Rect.MinMaxRect(visible.xMin-padding, visible.yMin-padding,
                visible.xMax+padding, visible.yMax+padding);
            int pending = 0;
            int missing = 0;
            Entry install = null;
            foreach (Entry entry in entries)
            {
                if (entry.loading) pending++;
                if (approaching && revisitOnly && !entry.visited) continue;
                Rect tile = entry.tile.bounds;
                bool onScreen = !overviewOnly && tile.Overlaps(visible);
                if (diagnostics && !overviewOnly && entry.reportedVisible != onScreen)
                {
                    entry.reportedVisible = onScreen;
                    reportFootprint = true;
                }
                bool target = tile.Overlaps(zoomView);
                if (!target && (overviewOnly || !tile.Overlaps(preload))) continue;

                if ((target || onScreen) && !entry.view) missing++;
                entry.lastWanted = now;
                if (entry.prepared) pending++;
                Vector2 center = zoomView.center;
                var nearest = new Vector2(Mathf.Clamp(center.x, tile.xMin, tile.xMax),
                    Mathf.Clamp(center.y, tile.yMin, tile.yMax));
                entry.priority = (nearest - center).sqrMagnitude
                    + (onScreen ? 0 : target ? 1000000f : 2000000f);
                if (entry.view && !overviewOnly && !entry.view.activeSelf)
                    entry.view.SetActive(true);
                if (entry.prepared && (install == null || entry.priority < install.priority))
                    install = entry;
            }

            // Downloads overlap, but never instantiate more than one new landscape per frame.
            if (install != null)
            {
                Install(install, install.prepared, install.preparedLease);
                install.prepared = null;
                install.preparedLease = null;
                pending--;
            }
            bool underPressure = memoryPressure;
            RetireUnused(now);
            visibleReady = !overviewOnly && Ready(visible);
            if (overview && !overviewOnly)
            {
                if (reportFootprint)
                {
                    reportFootprint = false;
                    Debug.Log("[BiomeWorld] visible tiles=" + string.Join(",",
                        entries.Where(e => e.reportedVisible).Select(e => e.tile.resource.key)));
                }
                if (diagnostics && overview.enabled == visibleReady)
                    Debug.Log($"[BiomeWorld] covered={visibleReady} size={size:F2} cached={CachedTiles}");
                overview.enabled = !visibleReady;
            }

            if (decorations != null && decorations.Length > 0 && !underPressure)
                StreamDecorations(now, zoomView, install == null, !lead.HasValue, ref pending);
            int limit = !overview ? 2 : visibleReady ? 1 : ConcurrentLoads;
            // Avoid a second round trip for the last tile of a four-way junction.
            if (overview && missing == 4 && !(approaching && revisitOnly)) limit = 4;
            // Limit a moving hint to two new requests, with at most four in total.
            if (lead.HasValue) limit = Mathf.Min(4, pending + Mathf.Min(2, 4 - panHintRequests));
            // Don't split a slow connection four ways while the player is still
            // dragging. An inward pinch or a visible hole always takes precedence.
            bool overlapNextPair = lead.HasValue && panHintRequests == 2 &&
                now - lastPanHint >= LayeredHeadStart && decorations != null && decorations.Length > 0;
            if (overviewOnly && now < protectPanUntil && pending > 0 &&
                (source == null ? pending >= 2 : source.ProtectCentreDownloads(overlapNextPair))) return;
            bool warmedPair = true;
            while (pending < limit)
            {
                Entry best = null;
                foreach (Entry entry in entries)
                {
                    if (entry.view || entry.loading || entry.prepared || entry.lastWanted != now ||
                        entry.retryAt > now || entry.attempts >= 3) continue;
                    // Reserve network capacity for missing visible tiles.
                    if (!visibleReady && !overviewOnly && overview && entry.priority >= 2000000f) continue;
                    if (best == null || entry.priority < best.priority) best = entry;
                }
                if (best == null) break;
                if (lead.HasValue)
                {
                    panHintRequests++;
                    lastPanHint = now;
                    lastHintFocus = lastPan;
                    warmedPair &= best.idleAttempted;
                    float headStart = decorations != null && decorations.Length > 0 ? LayeredHeadStart : .55f;
                    nextPanHint = now + (warmedPair ? .25f : headStart);
                    protectPanUntil = now + PanProtection;
                }
                Request(best);
                pending++;
            }
#if UNITY_WEBGL && !UNITY_EDITOR
            TickIdle(now, visible, pending, delta);
#endif
        }

        // The surface bundle owns the mesh and shadow map also referenced by Landscape.
        // Keep it leased until both the detailed prefab and any load of it are gone.
        private void StreamDecorations(float now, Rect target, bool canInstall, bool allowRequests, ref int pending)
        {
            Entry ready = null;
            int busy = 0;
            foreach (Entry e in entries)
            {
                if (e.detail.loading || (e.detail.prepared && e.lastWanted == now)) busy++;
                if (e.detail.prepared && e.lastWanted == now && (ready == null || e.priority < ready.priority))
                    ready = e;
            }
            if (ready != null && canInstall)
            {
                GameObject surface = ready.view;
                ready.view = Instantiate(ready.detail.prepared);
                ready.detail.prepared = null;
                ready.lod = ready.view.GetComponent<BiomeTileLod>();
                if (ready.lod) ready.lod.Apply(lodLevel);
                if (ready.clearing.z > 0) ApplyClearing(ready);
                ready.view.SetActive(surface.activeSelf);
                surface.SetActive(false);
                Destroy(surface);
                busy--;
                Log("decorate", ready.tile.resource.key);
            }
            // During a close inward pinch the edges will leave the screen shortly.
            // Let the centre catch up while those edge downloads finish.
            if (!allowRequests) return;
            bool closing = !overviewOnly && now < inwardUntil;
            bool reserveEdges = overviewOnly && pending > 0 && !revisitOnly;
            bool centreOnly = !Ready(target);
            if (centreOnly && (!closing || view.orthographicSize > 68f)) return;
            // Detail now includes the full land texture. Keep the centre's
            // bandwidth even during the gap between a pan and the next pinch.
            while (busy < (closing || overviewOnly ? 1 : 2))
            {
                Entry best = null;
                foreach (Entry e in entries)
                {
                    var d = e.detail;
                    if (!e.view || e.lastWanted != now || !e.tile.bounds.Overlaps(target) ||
                        d.lease != null || d.loading || d.attempts >= 3 || d.retryAt > now) continue;
                    if ((centreOnly || reserveEdges) && !e.tile.bounds.Contains(target.center)) continue;
                    if (best == null || e.priority < best.priority) best = e;
                }
                if (best == null) break;
                RequestDecoration(best);
                busy++;
            }
            if (visibleReady && busy > 0) pending++;
        }

        private void RequestDecoration(Entry e)
        {
            var detail = e.detail;
            detail.loading = true;
            source.Load(detail.resource.key, (lease, error) =>
            {
                detail.loading = false;
                if (closed || !e.view || Time.unscaledTime - e.lastWanted > RetentionSeconds)
                {
                    if (lease != null) source.Release(lease);
                    if (closed) Release(e);
                    return;
                }
                if (lease is LocalAssetBundleSource.BundleAsset bundle && bundle.Asset is GameObject prefab)
                {
                    detail.prepared = prefab;
                    detail.lease = lease;
                    detail.attempts = 0;
                    return;
                }
                if (lease != null) source.Release(lease);
                detail.attempts++;
                detail.retryAt = Time.unscaledTime + 2;
                failures++;
                Log("retry", detail.resource.key + " " + error);
            });
        }

        private void OnLowMemory() => memoryPressure = true;

        private static int CompareUnused(Entry a, Entry b)
        {
            int recent = b.lastWanted.CompareTo(a.lastWanted);
            return recent != 0 ? recent : a.priority.CompareTo(b.priority);
        }

        private void RetireUnused(float now)
        {
            inactive.Clear();
            foreach (Entry entry in entries)
            {
                if (entry.view && (overviewOnly || entry.lastWanted != now) && entry.view.activeSelf) entry.view.SetActive(false);
                if (entry.lastWanted == now) continue;
                if ((entry.view || entry.prepared) && entry.detail?.loading != true) inactive.Add(entry);
            }
            inactive.Sort(CompareUnused);
            for (int i = inactive.Count - 1; i >= 0; i--)
            {
                Entry entry = inactive[i];
                if (!memoryPressure && i < RetainedLimit && now - entry.lastWanted <= RetentionSeconds)
                    break;
                if (entry.view) Release(entry);
                DropPrepared(entry);
                if (!memoryPressure) break;
            }
            memoryPressure = false;
        }

        private void UpdateLod()
        {
            const float hysteresis = 1.5f;
            float size = view.orthographicSize;
            int next = size>=reducedCanopySize || (lodLevel==2 && size>=reducedCanopySize-hysteresis) ? 2
                : size>=simplifiedDetailSize || (lodLevel>=1 && size>=simplifiedDetailSize-hysteresis) ? 1 : 0;
            if (lodLevel==next) return;
            lodLevel = next;
            foreach (Entry entry in entries)
                if (entry.lod) entry.lod.Apply(lodLevel);
            if (diagnostics) Debug.Log($"[BiomeWorld] lod={lodLevel} size={size:F2}");
        }

        private void Request(Entry entry)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            SuspendIdle(Time.unscaledTime);
#endif
            entry.loading = true;
            entry.started=Time.unscaledTime;
            int ticket=++entry.ticket;
            void Receive(UnityEngine.Object prefab,object lease,string error)
            {
                if(entry.ticket!=ticket || !entry.loading || closed)
                {
                    if(lease!=null) source.Release(lease);
                    return;
                }
                Complete(entry,prefab,lease,error);
            }
#if UNITY_EDITOR
            if(TileLoaderForTests!=null)
            {
                TileLoaderForTests(entry.tile.prefabPath,(prefab,error)=>Receive(prefab,null,error));
                return;
            }
#endif
            if (source!=null)
            {
                source.Load(entry.tile.resource.key, (lease,error) =>
                {
                    var prefab = lease is LocalAssetBundleSource.BundleAsset bundled ? bundled.Asset : null;
                    if (entry.detail == null ? !(prefab is GameObject) : !(prefab is Material)) prefab = null;
                    Receive(prefab,lease,error);
                });
                return;
            }
#if UNITY_EDITOR
            Receive(UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(entry.tile.prefabPath),null,null);
#endif
        }

        private void Complete(Entry entry,UnityEngine.Object prefab,object lease,string error)
        {
            entry.loading = false;
            if (closed || Time.unscaledTime-entry.lastWanted>RetentionSeconds)
            {
                if (lease!=null) source.Release(lease);
                return;
            }
            if (!prefab)
            {
                if (lease!=null) source.Release(lease);
                entry.attempts++;
                entry.retryAt = Time.unscaledTime+2f;
                failures++;
                Log("retry",entry.tile.resource.key+" "+error);
                return;
            }
            entry.attempts=0;
            entry.retryAt=0;
            if (overview)
            {
                entry.prepared = prefab;
                entry.preparedLease = lease;
            }
            else Install(entry,prefab,lease);
        }

        private void DropPrepared(Entry entry)
        {
            entry.prepared = null;
            if (entry.preparedLease!=null) source.Release(entry.preparedLease);
            entry.preparedLease = null;
        }

        // Regional sites are contained in separate landscape tiles. Override the original
        // shader uniform on those tiles only, including both LODs and all streamed reloads.
        public void SetFortressClearing(Vector2 center, float radius)
        {
            var tile = entries.First(e => e.tile.bounds.Contains(center));
            var bounds = tile.tile.bounds;
            if (tile.clearing.z > 0 || !bounds.Contains(center - Vector2.one * radius) ||
                !bounds.Contains(center + Vector2.one * radius))
                throw new InvalidOperationException($"Fortress requires its own tile with a clear margin at {center}");
            tile.clearing = new Vector4(center.x, center.y, radius, 1);
            if (tile.view) ApplyClearing(tile);
        }

        public void ClearFortressClearings()
        {
            if (entries == null) return;
            foreach (var tile in entries)
            {
                if (tile.clearing.z <= 0) continue;
                tile.clearing = Vector4.zero;
                if (tile.view) ApplyClearing(tile);
            }
        }

        private static void ApplyClearing(Entry entry)
        {
            var block = new MaterialPropertyBlock();
            foreach (var renderer in entry.view.GetComponentsInChildren<MeshRenderer>(true))
            {
                renderer.GetPropertyBlock(block);
                block.SetVector("_FrontierSite", entry.clearing);
                renderer.SetPropertyBlock(block);
            }
        }

        private void Install(Entry entry,UnityEngine.Object prefab,object lease)
        {
            if (prefab is Material land)
            {
                entry.view = new GameObject(entry.tile.resource.key, typeof(MeshFilter), typeof(MeshRenderer));
                entry.view.transform.position = entry.surfacePosition;
                entry.view.GetComponent<MeshFilter>().sharedMesh = ((LocalAssetBundleSource.BundleAsset)lease).surfaceMesh;
                var renderer = entry.view.GetComponent<MeshRenderer>();
                renderer.sharedMaterial = land;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            else entry.view = Instantiate((GameObject)prefab);
            entry.visited = true;
            if (entry.clearing.z > 0) ApplyClearing(entry);
            entry.lod = entry.view.GetComponent<BiomeTileLod>();
            if (entry.lod) entry.lod.Apply(lodLevel);
            entry.lease = lease;
            loads++;
            Log("load",entry.tile.resource.key);
        }

        private void Release(Entry entry)
        {
            if (entry.detail?.loading == true) return;
            if (entry.view)
            {
                entry.view.SetActive(false);
                Destroy(entry.view);
                entry.view = null;
                entry.lod = null;
            }
            if (entry.detail?.lease != null)
            {
                source.Release(entry.detail.lease);
                entry.detail.lease = null;
                entry.detail.prepared = null;
            }
            if (entry.detail != null) entry.detail.attempts = 0;
            if (entry.lease!=null)
            {
                source.Release(entry.lease);
                entry.lease = null;
            }
            releases++;
            Log("unload",entry.tile.resource.key);
        }

        private void Log(string operation,string key)
        {
            if (!diagnostics) return;
            Debug.Log($"[BiomeWorld] {operation} {key} | loads={loads} unloads={releases} "
                + $"bundles={source?.LoadedBundles ?? 0} failures={failures} "
                + $"allocated={UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong()}");
        }

        private bool ShowRetry => paletteAttempts >= 3 || failures > 0 &&
            entries.Any(e => e.attempts >= 3 || e.detail?.attempts >= 3);
        private bool ShowLoading => !visibleReady && !overview;
        private static readonly Rect RetryRect = new(12, 48, 160, 42);
        private static readonly Rect LoadingRect = new(12, 12, 260, 28);

#if UNITY_EDITOR || SANGUO_GM
        internal Tile[] DebugTiles => tiles;
        internal Rect MapNotice => ShowRetry ? RetryRect : ShowLoading ? LoadingRect : default;
#endif

        private void OnGUI()
        {
            if (ShowRetry)
            {
                bool enabledBefore = GUI.enabled;
#if UNITY_EDITOR || SANGUO_GM
                var gm = Sanguo.Presentation.GMManager.Instance;
                if (gm && gm.gameObject == gameObject && gm.BlocksRetry) GUI.enabled = false;
#endif
                if (GUI.Button(RetryRect, "重试加载地图") && GUI.enabled) RetryFailed();
                GUI.enabled = enabledBefore;
            }
            if (ShowLoading)
                GUI.Label(LoadingRect, failures == 0 ? "正在加载地图…" : "正在重试加载地图…");
        }

        private void OnDestroy()
        {
            Application.lowMemory -= OnLowMemory;
            closed = true;
            if (entries!=null)
                foreach (Entry entry in entries)
                {
                    entry.ticket++;
                    entry.loading=false;
                    entry.attempts=0;
                    DropPrepared(entry);
                    if (entry.view || entry.lease!=null) Release(entry);
                }
            if (paletteLease!=null) source.Release(paletteLease);
            paletteLease=null;
            paletteLoading=false;
            source?.Dispose();
        }
    }
}
