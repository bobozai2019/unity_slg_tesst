using Sanguo.Data;
using Sanguo.Simulation;
using Sanguo.Streaming;
using UnityEngine;

namespace Sanguo.Presentation
{
    [DefaultExecutionOrder(250)]
    [DisallowMultipleComponent]
    public sealed partial class WorldTroops : MonoBehaviour
    {
        public Texture2D atlas;
        public TextAsset frames;
        public Material template;
        public LocalBattleSession Session { get; private set; }
        public LocalBattleArena Arena { get; private set; }
        private LocalBattleRenderer rendererBatch;
        private Camera view;
        private PlayerCity city;
        private BiomeWorldStreaming world;
        private AutumnFoothillsCamera input;
        private Vector3 site;
        private float accumulated;
        private int endTicks;
        private int selected = -1, enemy = -1;
        private Vector2 press, pointer;
        private HexOrderPreview orders;
        private FormationMovePreview preview;
        private bool moved;
        private float rejectedUntil;
        private string rejection;
        private bool Active => Session != null && !input.Battle && !city.Inside && !city.Editing;
        public bool Dragging => selected >= 0;
#if UNITY_EDITOR
        // Observers run after actual HUD repaint or release. Player builds contain no probes.
        public System.Action<Vector2,bool,string> PreviewPainted;
        public System.Action<Vector2,bool,string> OrderReleased;
        public string LastHit { get; private set; }
#endif

        private void Start()
        {
            view = GetComponent<Camera>();
            city = GetComponent<PlayerCity>();
            world = GetComponent<BiomeWorldStreaming>();
            input = GetComponent<AutumnFoothillsCamera>();
            if (!input.Battle && city.CanDeploy) world.FlyTo(city.Position, 28);
        }

        public int DeploymentCount { get; private set; }
        private readonly WorldSessionState campaign=new();
        private FrontierView frontierView;
        public string LastDeploymentError => campaign.LastError;
        public int VisibleSoldiers => rendererBatch?.Visible ?? 0;
        public int DrawnSoldiers => rendererBatch?.Drawn ?? 0;
        public int DrawnCorpses => rendererBatch?.Corpses ?? 0;
        public int DrawnFlags => rendererBatch?.Flags ?? 0;
        public int StructureMeshes => frontierView?.MeshCount ?? 0;

        internal bool Relocate(Vector3 point,System.Func<bool> commit)
        {
            var next=city.Window(point);
            bool home=next==city.FrontierArena || next.grid!=null;
            var nextRenderer=new LocalBattleRenderer(view,next,atlas,frames,template.shader);
            if (!campaign.Switch(()=>next,home,commit,campaign.Epoch))
            {
                nextRenderer.Dispose();
                return false;
            }
            CancelOrder();
            rendererBatch?.Dispose();
            rendererBatch=nextRenderer;
            site=point;
            Arena=next;
            Session=campaign.Active;
            orders=new HexOrderPreview(Session,new Vector2(Arena.OriginX,Arena.OriginZ));
            DeploymentCount++;
            accumulated=0;
            endTicks=0;
            return true;
        }

        private void Deploy()
        {
            if (!Relocate(city.Position,()=>true))
                throw new System.InvalidOperationException(campaign.LastError);
        }

        private void LateUpdate()
        {
            if (input.Battle || !city.CanDeploy)
            {
                if (Session != null) Release();
                return;
            }
            if (Session == null || site.x != city.Position.x || site.z != city.Position.z)
            {
                try { Deploy(); }
                catch (System.Exception ex)
                {
                    enabled = false;
                    Debug.LogException(ex, this);
                    return;
                }
            }
            accumulated += Time.deltaTime;
            while (accumulated >= .05f)
            {
                if (Session.Result == LocalBattleSession.Outcome.Running) Session.Step();
                else endTicks++;
                accumulated -= .05f;
            }
            if (!Active || Session.Result != LocalBattleSession.Outcome.Running) CancelOrder();
            frontierView ??= new FrontierView(city.FrontierArena,city.Fortress,city.Ridge,city.surface,world);
            frontierView.Show(!city.Inside,Session.nav);
            if (city.Inside) return;
            rendererBatch.Draw(Session, false, world.OverviewOnly, endTicks);
        }

        private void Release()
        {
            CancelOrder();
            rendererBatch?.Dispose();
            rendererBatch = null;
            frontierView?.Dispose();
            frontierView=null;
            campaign.Dispose();
            Session = null;
            orders = null;
        }

        private void OnDisable() => Release();

        public Vector3 WorldPoint(Vector3 local) => Arena.World(local);

        private Vector2 ScreenPoint(Vector3 local) => view.WorldToScreenPoint(WorldPoint(local));

        private int Pick(Vector2 screen, int first, int last)
        {
            float radius = Mathf.Max(17 * Scale, 2.3f * view.pixelHeight / (2 * view.orthographicSize));
            float best = radius * radius;
            int pick = -1;
            for (int i = first; i < last; i++)
            {
                var u = Session.units[i];
                if (u.count == 0) continue;
                Vector2 anchor = ScreenPoint(u.position);
                float distance = (anchor - screen).sqrMagnitude;
                if (Badge(anchor).Contains(GuiPoint(screen))) distance = 0;
                if (distance >= best) continue;
                best = distance;
                pick = i;
            }
            return pick;
        }

        internal bool BeginOrder(Vector2 screen)
        {
            if (!Active || Session.Result != LocalBattleSession.Outcome.Running) return false;
            int id = -1;
            for (int i = 0; i < 2; i++)
                if (Card(i).Contains(GuiPoint(screen))) id = i;
            if (id < 0 && !world.OverviewOnly && view.orthographicSize < 90) id = Pick(screen, 0, 2);
            if (id < 0 || Session.units[id].count == 0) return false;
            selected = id;
            pointer = press = screen;
            moved = false;
            orders?.Reset();
            return true;
        }

        internal void DragOrder(Vector2 screen)
        {
            if (!Dragging || !Active) return;
            pointer = screen;
            moved |= (pointer - press).magnitude > Mathf.Max(5, view.pixelHeight * .008f);
            if (!moved) return;
#if UNITY_EDITOR
            LastHit = "None";
#endif
            var unit = Session.units[selected];
            if (enemy >= 0 && Session.units[enemy].count == 0 && (screen-attackPointer).sqrMagnitude < 16)
            {
                preview = null;
                orders.Reset();
                return;
            }
            if (!view.pixelRect.Contains(pointer) || city.OverButton(pointer) || world.OverviewOnly ||
                Card(0).Contains(GuiPoint(pointer)) || Card(1).Contains(GuiPoint(pointer)) || unit.count == 0)
            {
                preview = null;
                orders.Reset();
                return;
            }
            bool legal = HexPointer.Resolve(view.ScreenPointToRay(pointer),Arena,Session.nav,out var target,out var kind);
            enemy = kind == HitKind.Gatehouse ? -1 : Pick(screen,2,Session.units.Length);
#if UNITY_EDITOR
            LastHit = enemy >= 0 ? "Unit" : kind == HitKind.Surface ? target.RegionId : kind.ToString();
#endif
            if (enemy >= 0) attackPointer=screen;
            if(world.ShowingOverview || world.HasFailedTiles)
            {
                preview=null;
                orders.Reset();
                return;
            }
            preview = enemy >= 0 || legal ? orders.Plan(selected,target,enemy) : null;
        }

        private Vector2 attackPointer;
        internal void EndOrder(Vector2 screen)
        {
            if (!Dragging) return;
            if (Active)
            {
                DragOrder(screen);
                if (!moved && city.HitsMarker(screen)) city.ReturnHome();
                else if (!moved) world.FlyTo(WorldPoint(Session.units[selected].position), 18);
                else if (preview == null || !preview.accepted || !orders.Submit(selected,preview))
                {
                    rejection = world.HasFailedTiles || world.ShowingOverview ? "请等待地图加载完成" :
                        enemy >= 0 && Session.units[enemy].count == 0 ? "目标已消失，保留原指令" :
                        "路线受阻，请重选或稍后重试";
                    rejectedUntil = Time.unscaledTime + 1.3f;
#if UNITY_EDITOR
                    OrderReleased?.Invoke(screen,false,preview?.reason ?? rejection);
#endif
                }
#if UNITY_EDITOR
                else OrderReleased?.Invoke(screen,true,null);
#endif
            }
            CancelOrder();
        }

        internal void CancelOrder()
        {
            selected = enemy = -1;
            paintedRoute = null;
            pathSamples.Clear();
            preview = null;
            moved = false;
            orders?.Reset();
        }
    }
}
