using System;
using Sanguo.Data;
using Sanguo.Streaming;
using UnityEngine;
using Building = Sanguo.Data.CityBuilding;

namespace Sanguo.Presentation
{
    [DefaultExecutionOrder(100)]
    public sealed partial class PlayerCity : MonoBehaviour
    {
        public TextAsset frontier;
        public Sanguo.Navigation.PrebakedNavigationCatalog navigation;
#if UNITY_EDITOR
        public bool UseFixtureTerrain { get; set; }
#endif
        internal LocalBattleArena FrontierArena { get; private set; }
        internal SystemCityGeometry Fortress { get; private set; }
        internal TerraceGeometry Ridge { get; private set; }
        private bool passageOccupied, deploymentFailed;
        public bool WorldUnavailable { get; private set; }
        private Texture2D hillMap;

        private void PrepareWorld()
        {
            if (!frontier) throw new InvalidOperationException("Missing Frontier.json");
            var plans = SystemCityRoster.Read(frontier.text);
#if UNITY_EDITOR
            if (UseFixtureTerrain) plans = new[] { plans[0] };
#endif
            Ridge=new TerraceGeometry(new TerracePlan());
            FrontierArena=LocalBattleArena.FromTerrain(295,445,heights);
            FrontierArena.systemCities = Array.ConvertAll(plans, plan => new SystemCityGeometry(plan));
            Fortress = FrontierArena.systemCities[0];
            FrontierArena.terrace=Ridge;
#if UNITY_EDITOR
            if (!UseFixtureTerrain)
#endif
            {
                if (!navigation) throw new InvalidOperationException("Missing four biomes navigation");
                var grid = new FourBiomesGrid(heights, FrontierArena.systemCities, Ridge, navigation.hillRoads);
                if (grid.Signature != navigation.sourceHash)
                    throw new InvalidOperationException($"STALE_NAV baked={navigation.sourceHash} current={grid.Signature} " +
                        $"cities={FrontierArena.systemCities.Length} roads={navigation.hillRoads.Count}");
                navigation.ValidateIdentity("four-biomes-world", grid.Signature, MapCompiler.Version, 1, .5f, "land");
                FrontierArena.grid = grid;
                FrontierArena.navigation = navigation;
            }
            bool Supports(Vector2 p)
            {
                int x=Mathf.FloorToInt(p.x)-FrontierArena.OriginX;
                int z=Mathf.FloorToInt(p.y)-FrontierArena.OriginZ;
                if (FrontierArena.grid != null) return FrontierArena.grid.Land(x, z);
                return (uint)x<64 && (uint)z<64 && !FrontierArena.blocked[z*64+x];
            }
            var index=new SystemCityIndex(new TerrainSiteQuery(heights),Supports);
            if (!index.Publish(plans,Ridge.Occupied,out var error))
                throw new InvalidOperationException(error);
            SiteQuery ??= index;
#if UNITY_EDITOR
            if(UseFixtureTerrain) return;
#endif
            hillMap=FrontierArena.grid.CreateRoadMap();
            Shader.SetGlobalTexture("_HillRoadMap",hillMap);
            Shader.SetGlobalFloat("_HillRoadActive",1);
        }

        internal LocalBattleArena Window(Vector3 point)
        {
            if(FrontierArena.grid!=null)
            {
                var next=LocalBattleArena.FromTerrain(FourBiomesGrid.OffsetX,FourBiomesGrid.OffsetZ,heights);
                next.grid=FrontierArena.grid;
                next.navigation=navigation;
                next.terrace=Ridge;
                next.systemCities=FrontierArena.systemCities;
                next.playerOrigin=new Vector2Int(Mathf.RoundToInt(point.x)-next.OriginX,Mathf.RoundToInt(point.z)-next.OriginZ);
                return next;
            }
            if (Mathf.Abs(point.x-327)<=24 && Mathf.Abs(point.z-477)<=24) return FrontierArena;
            return LocalBattleArena.AroundCity(point,heights);
        }

        public TextAsset initial, sites;
        public Shader surface;
        public Font font;
        public Texture2D[] art, teamMasks;
        public Texture2D mapIcons;
        // Equivalent vertical half spans for the reference lens, in world units.
        public static readonly float HomeSize = CityZoomLens.Size(CityZoomLens.Home);
        public static readonly float TacticalSize = CityZoomLens.Size(CityZoomLens.Tactical);
        private bool Strategic => !inside;

        private Camera view;
        private HomeSession home;
        private int previewRevision;
        private long previewSequence;
        public IWorldSiteQuery SiteQuery { get; set; }
        public bool CanDeploy => home != null && home.Ready;
        public CityLayoutV2 LayoutSnapshot => JsonUtility.FromJson<CityLayoutV2>(JsonUtility.ToJson(layout));
        private BiomeWorldStreaming world;
        private WorldTroops orderView;
        private CityLayoutV2 layout => home.State.layout;
        private byte[] heights;
        private Transform city;
        private bool relocating, valid, inside;
        private Vector3 site;
        private int selected = -1;
        private Building candidate;
        private bool moving;
        private bool catalogOpen;
        private string catalogError;
        public bool CatalogOpen => catalogOpen;
        public bool Constructing => moving && selected == layout.buildings.Length;
        public Vector3 Position => city.position;
        public bool Inside => inside;
        internal bool Editing => catalogOpen || moving || relocating || upgrade != null || selected >= 0;
        internal byte[] SiteHeights => heights;
        public bool Valid => valid;
        public int Selected => selected;

        private void Start()
        {

            view = GetComponent<Camera>();
            world = GetComponent<BiomeWorldStreaming>();
            orderView = GetComponent<WorldTroops>();
            world.EnableCityZoom();
            heights = sites.bytes;
            city = new GameObject("Player City 1").transform;
            city.rotation = Quaternion.Euler(0, -45, 0);
            city.localScale = Vector3.one * HomeScale;
            try
            {
                PrepareWorld();
            }
            catch (Exception error)
            {
                WorldUnavailable = true;
                city.gameObject.SetActive(false);
                Debug.LogException(error, this);
                return;
            }
            ICityStorage storage = CityStorage.Current;
#if UNITY_EDITOR || SANGUO_GM
            if (TryGetComponent<GMManager>(out var gm) && gm.sandbox)
                storage = new GMMemoryStorage();
#endif
            home = new HomeSession(JsonUtility.FromJson<PlayerCityLayout>(initial.text), storage, SiteQuery);
            if (home.State == null) return;
            var anchor = home.State.point.anchorXZ;
            TryWorldSite(new Vector3(anchor.x, 0, anchor.y), out site);
            city.position = site;
            if (CanDeploy) Place();
            CreateVisuals();
            if (home.NeedsSite) city.gameObject.SetActive(false);
            else if (home.NeedsApproval) ReturnHome();
        }

        private void Place()
        {
            city.position = site;
            city.gameObject.SetActive(true);
            Shader.SetGlobalVector("_PlayerCitySite", Vector4.zero);
        }

        private void LateUpdate()
        {
            if (home?.State == null) return;
            if (home.NeedsSite && home.Error == CityError.NotReady)
            {
                home.RefreshSite();
                if (!home.NeedsSite)
                {
                    city.gameObject.SetActive(true);
                    if (CanDeploy) Place();
                    else ReturnHome();
                }
            }
            float size = view.orthographicSize;
            float offset = Vector3.Distance(Project(view.pixelRect.center, Position.y), Position);
            bool own = world.Target == BiomeWorldStreaming.FocusTarget.Player ||
                world.Target == BiomeWorldStreaming.FocusTarget.Automatic;
            bool next = own && !home.NeedsSite && !relocating &&
                (inside ? world.CurrentDxf < CityZoomLens.Exit && offset <= 3.4f :
                    world.CurrentDxf <= CityZoomLens.Inside && offset <= 1.25f);
            if (inside != next)
            {
                GetComponent<AutumnFoothillsCamera>()?.CancelPointer();
                ClearBuilding();
                inside = next;
                directoryOpen = false;
                world.HomeDetail = inside;
            }
            var shown = upgrade?.Layout ?? layout;
            float radius = HomeScale * .27f * (shown.innerRadius + shown.wallRings + .65f);
            Shader.SetGlobalVector("_PlayerCitySite", inside ?
                new Vector4(Position.x, Position.z, radius * 1.414214f, 0) : Vector4.zero);
            UpdateVisuals(size);
        }

        public void ReturnHome()
        {
            if (home?.State == null) return;
            Cancel();
            world.FlyCity(Position, true);
        }

        public void BeginRelocation()
        {
            if (home?.State == null) return;
            directoryOpen = false;
            ClearBuilding();
            relocating = true;
            PreviewSite(world.Focus);
        }

        private bool TryWorldSite(Vector3 point, out Vector3 anchor)
        {
            if (!PlayerCityLayout.TrySite(heights,point,out anchor)) return false;
            var grid = FrontierArena.grid;
            if (grid != null && anchor.x < FourBiomesGrid.Left + FourBiomesGrid.Width - 1 &&
                anchor.z < FourBiomesGrid.Bottom + FourBiomesGrid.Height - 1)
                anchor.y = grid.Elevation(anchor.x - grid.Origin.x,anchor.z - grid.Origin.y) + .1f;
            return true;
        }

        public void PreviewSite(Vector3 point)
        {
            if (home?.State == null) return;
            passageOccupied=deploymentFailed=false;
            bool land = TryWorldSite(point, out site);
            var result = home.Preview(new Vector2(site.x, site.z));
            previewRevision = result.Revision;
            previewSequence = home.State.sequence;
            valid = land && result.Allowed;
            var session = GetComponent<WorldTroops>()?.Session;
            if (valid && FrontierArena.grid != null && session != null)
            {
                passageOccupied = !session.CanRelocate;
                var center = Vector2Int.RoundToInt(new Vector2(site.x,site.z) - FrontierArena.grid.Origin);
                deploymentFailed = !passageOccupied && !session.CanDeployAt(center);
                valid = !passageOccupied && !deploymentFailed;
            }
            preview.position = site + Vector3.up * .12f;
            preview.rotation = city.rotation * Quaternion.Euler(90, 0, 0);
            preview.localScale = Vector3.one * 1.2f;
        }

        public bool PreviewUpgrade(bool widen)
        {
            if (!CanDeploy || !inside || Editing || !HomeUpgrade.Available(layout, widen)) return false;
            upgrade = new HomeUpgrade(home.Rules, layout, widen);
            previewRevision = home.SiteRevision;
            previewSequence = home.State.sequence;
            valid = true;
            ShowWalls(upgrade.Layout, true);
            return true;
        }

        public void RotateSelected()
        {
            if (!inside || selected < 0) return;
            candidate ??= layout.buildings[selected].Copy();
            candidate.rotation = (candidate.rotation + 1) % 6;
            MoveBuilding(candidate.Center, true);
        }

        public bool BeginConstruction(int type)
        {
            if (!CanDeploy || !inside || selected >= 0 || relocating || upgrade != null ||
                !HexHomeLayout.Buildable(type) || type >= art.Length || !art[type]) return false;
            var focus = city.InverseTransformPoint(Project(view.pixelRect.center, Position.y));
            candidate = home.Rules.NewBuilding(layout, type, HexHomeLayout.Grid.Resolve(new Vector2(focus.x, focus.z)));
            if (candidate == null) return false;
            catalogOpen = false;
            selected = layout.buildings.Length;
            Array.Resize(ref sprites, selected + 1);
            sprites[selected] = CreateBuilding(candidate);
            MoveBuilding(candidate.Center);
            FrameBuilding(candidate);
            return true;
        }

        private void FrameBuilding(Building building)
        {
            Vector3 target = city.TransformPoint(building.Center);
            var point = view.WorldToViewportPoint(target);
            if (point.x < .16f || point.x > .84f || point.y < .27f || point.y > .85f)
            {
                target.y = Position.y;
                world.FlyTo(target, view.orthographicSize, BiomeWorldStreaming.FocusTarget.Player);
            }
        }

        public void Confirm()
        {
            if (!valid) return;
            if (upgrade != null)
            {
                home.Commit(null, upgrade.Layout, previewRevision, previewSequence, upgrade.Operation);
                Cancel();
                return;
            }
            CityLayoutV2 next = null;
            if (moving)
            {
                if (home.Rules.Check(layout, candidate, layout.layoutRevision, out _) != CityError.None) return;
                next = home.NextLayout();
                if (Constructing) Array.Resize(ref next.buildings, selected + 1);
                next.buildings[selected] = candidate;
            }
            else if (!relocating) return;
            Vector2? target = relocating ? new Vector2(site.x, site.z) : null;
            string operation=Guid.NewGuid().ToString("N");
            bool Save() => home.Commit(target,next,previewRevision,previewSequence,operation);
            var field=GetComponent<WorldTroops>();
            if (!(relocating && field ? field.Relocate(site,Save) : Save()))
            {
                passageOccupied=relocating && field && field.LastDeploymentError=="PASSAGE_OCCUPIED";
                deploymentFailed=relocating && field && field.LastDeploymentError!="SAVE_FAILED" && !passageOccupied;
                valid = moving && home.Error == CityError.Storage;
                return;
            }
            if (relocating) Place();
            Cancel();
        }

        public void Cancel()
        {
            directoryOpen = false;
            EndDrag();
            relocating = false;
            ClearBuilding();
        }

        private void ClearBuilding()
        {
            catalogOpen = false;
            catalogError = null;
            if (upgrade != null)
            {
                upgrade = null;
                ShowWalls(layout, false);
            }
            if (Constructing)
            {
                Destroy(sprites[selected].gameObject);
                Array.Resize(ref sprites, selected);
            }
            else if (moving) sprites[selected].localPosition = SpritePoint(layout.buildings[selected]);
            candidate = null;
            moving = false;
            selected = -1;
        }

        private Vector3 Project(Vector2 screen, float y)
        {
            Ray ray = view.ScreenPointToRay(screen);
            return ray.GetPoint((y - ray.origin.y) / ray.direction.y);
        }

        public float AnchorHeight(Vector2 screen)
        {
            if (!city) return 0;
            Vector3 p = city.InverseTransformPoint(Project(screen, Position.y));
            return inside || Mathf.Max(Mathf.Abs(p.x), Mathf.Abs(p.z)) < 2.7f ? Position.y : 0;
        }

        private void MoveBuilding(Vector3 local, bool rotated = false)
        {
            candidate ??= layout.buildings[selected].Copy();
            var target = HexHomeLayout.Grid.LocalAt(new Vector2(local.x, local.z));
            if (moving && !rotated && candidate.localHex.cell.Equals(target.cell) && previewRevision == home.SiteRevision &&
                previewSequence == home.State.sequence && home.Error != CityError.Stale) return;
            moving = true;
            candidate.localHex = target;
            previewRevision = home.SiteRevision;
            previewSequence = home.State.sequence;
            valid = home.Rules.Check(layout, candidate, layout.layoutRevision, out _) == CityError.None;
            SelectCells(candidate);
            sprites[selected].localPosition = SpritePoint(candidate);
            preview.position = city.TransformPoint(candidate.Center);
            preview.rotation = city.rotation * Quaternion.Euler(90, 0, 0);
            preview.localScale = Vector3.one * (.3f * candidate.Size);
        }

        public bool Drag(Vector2 down, Vector2 current)
        {
            Vector3 start = Project(down, Position.y);
            if (relocating)
            {
                if (!draggingSite && (Project(down, site.y) - site).magnitude > 10) return false;
                if (!draggingSite) offset = site - Project(down, 0);
                draggingSite = true;
                PreviewSite(Project(current, 0) + offset);
                return true;
            }
            if (!inside || !CanDeploy || catalogOpen || upgrade != null) return false;
            if (selected < 0)
            {
                selected = BuildingAt(city.InverseTransformPoint(start));
                if (selected < 0) return false;
            }
            if (!draggingBuilding)
            {
                Building b = moving ? candidate : layout.buildings[selected];
                offset = city.InverseTransformPoint(start) - b.Center;
                var touched = HexHomeLayout.Grid.Resolve(new Vector2(b.Center.x + offset.x, b.Center.z + offset.z));
                if (!System.Linq.Enumerable.Contains(HexHomeLayout.Cells(b), touched)) return false;
                draggingBuilding = true;
            }
            MoveBuilding(city.InverseTransformPoint(Project(current, Position.y)) - offset);
            return true;
        }

        private Vector3 offset;
        private bool draggingSite, draggingBuilding;
        internal bool HasPendingDrag => draggingSite || draggingBuilding;
        public void EndDrag() => draggingSite = draggingBuilding = false;

        public bool HitsMarker(Vector2 screen)
        {
            if (!CanDeploy || inside || relocating || !city) return false;
            Vector3 local = city.InverseTransformPoint(Project(screen, Position.y));
            Vector3 pixel = view.WorldToScreenPoint(Position);
            return Mathf.Max(Mathf.Abs(local.x), Mathf.Abs(local.z)) < 2.6f ||
                CityLabel(pixel).Contains(new Vector2(screen.x, Screen.height - screen.y)) ||
                Vector2.Distance(screen, pixel) < 34 * Scale;
        }

        public void Tap(Vector2 screen)
        {
            if (upgrade != null || (!CanDeploy && !relocating)) return;
            if (catalogOpen) { Cancel(); return; }
            if (relocating) { PreviewSite(Project(screen, 0)); return; }
            if (!inside)
            {
                if (HitsMarker(screen)) ReturnHome();
                return;
            }
            Vector3 local = city.InverseTransformPoint(Project(screen, Position.y));
            if (moving) { MoveBuilding(local); return; }
            selected = BuildingAt(local);
            if (selected >= 0) SelectCells(layout.buildings[selected]);
        }

        private int BuildingAt(Vector3 local)
        {
            var tapped = HexHomeLayout.Grid.Resolve(new Vector2(local.x, local.z));
            for (int i = 0; i < layout.buildings.Length; i++)
            {
                Building b = layout.buildings[i];
                if (System.Linq.Enumerable.Contains(HexHomeLayout.Cells(b), tapped)) return i;
            }
            return -1;
        }
    }
}
