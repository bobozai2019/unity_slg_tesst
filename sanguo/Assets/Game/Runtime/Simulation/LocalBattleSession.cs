using System;
using Sanguo.Data;
using Sanguo.Navigation;
using UnityEngine;

namespace Sanguo.Simulation
{
    public sealed class LocalBattleSession : IDisposable
    {
        public enum Outcome { Running, Red, Blue, Draw, Stalled, Timeout }

        public sealed class Unit
        {
            public SquadMovement motor;
            public int team, target, count, pending, nextOrder, lastHit = -100;
            public int[] deaths;
            public bool archer;
            public int launchTick = -1000, launchArrows;
            public Vector3 launchFrom, launchTo;
            internal int volleyTarget = -1;

            public Unit(int strength = 36)
            {
                count = strength;
                deaths = new int[strength];
            }
            public Vector3 position, destination;
            public Vector2 heading;
            public int action;
            internal int contactTarget = -1, contactRevision;
            internal Vector3 contactFrom, contactTo;
            internal string fromRegion, toRegion;
            internal bool clear, withdrawing;
            internal int nextStrike;
        }

        public readonly Unit[] units;
        public readonly SurfaceNavigator nav;
        public readonly PassageCoordinator traffic = new PassageCoordinator();
        public Outcome Result { get; private set; }
        public int Tick { get; private set; }
        public int Attacking { get; private set; }
        private readonly LocalBattleConfig config;
        private readonly MapDefinition map;
        private int lastActivity, cursor;
        private int marchIndex, engagedRevision;
        private const float StepTime = .05f;
        private float Speed => config.speed;
        private float Range => config.attackRange;
        public int FlightTicks => config.flightTicks;
        public int ArrowsPerVolley => config.arrowsPerVolley;
        public float ArcHeight => config.arcHeight;
        public float ArrowSpread => config.arrowSpread;
        public int LastVolleyArrows { get; private set; }
        private int lastVolleyTick = -1;
        public int ArcherSquads { get; private set; }
        public int Volleys { get; private set; }
        public int VolleyInterval => Mathf.Max(config.attackTicks, FlightTicks + 1);
        private float Reach(Unit unit) => unit.archer ? config.archerRange : Range;

        // Assign whole squads evenly across the deployment lanes, rounding half a squad up.
        private static bool IsArcher(int lane, int squads, int percent)
        {
            int quota = (squads * percent + 50) / 100;
            return lane * quota % squads < quota;
        }
        public FormationLayout RenderLayout { get; }

        private readonly bool field;
        public const int PlayerSquads = 2;
        private static readonly Vector2[] Outposts =
        {
            new(-6, -11), new(6, -11), new(-11, -21), new(10, -24),
            new(-12, 10), new(12, 7), new(-2, 21)
        };

#if UNITY_EDITOR || SANGUO_GM
        public bool RefillPlayer(int index)
        {
            if (!field || Result != Outcome.Running || (uint)index >= PlayerSquads) return false;
            var unit = units[index];
            if (unit.count <= 0 || unit.count == unit.deaths.Length) return false;
            unit.motor.RefillLivingSquad();
            Array.Clear(unit.deaths, 0, unit.deaths.Length);
            unit.count = unit.deaths.Length;
            return true;
        }
#endif
        public static LocalBattleSession Deploy(LocalBattleArena arena, int[] strengths = null)
        {
            return new LocalBattleSession(new LocalBattleConfig
            {
                load = LocalBattleConfig.Load.Full, blueSquads = PlayerSquads,
                redSquads = Outposts.Length - PlayerSquads
            }, arena, true, strengths);
        }

        public LocalBattleSession(LocalBattleConfig settings, LocalBattleArena arena)
            : this(settings, arena, false, null) { }

        private LocalBattleSession(LocalBattleConfig settings, LocalBattleArena arena, bool field, int[] strengths,
            WorldSessionState.Snapshot snapshot=null, bool relocating=true)
        {
            this.field = field;
            config = settings;
            int pairs = Mathf.Max(config.redSquads, config.blueSquads);
            if (pairs > (field ? 50 : 200) || config.blueSquads<1 || config.redSquads<(field ? 0 : 1))
                throw new ArgumentException("InvalidConfig");
            units = new Unit[config.redSquads + config.blueSquads];
            try
            {
                if (settings.load != LocalBattleConfig.Load.Render)
                {
                    map = arena.Compile();
                    if (map.validationIssues.Count > 0)
                        throw new InvalidOperationException(map.validationIssues[0].reason);
                    NavMeshBakeCache cache=null;
                    if(map.worldGrid!=null)
                    {
                        if(!arena.navigation) throw new InvalidOperationException("Missing navigation catalog");
                        cache=new NavMeshBakeCache();
                        cache.BindPrebaked(map,arena.navigation);
                    }
                    nav = new SurfaceNavigator(map,bakeCache:cache);
                }
                if (field)
                {
                    if (snapshot==null) DeployAroundCity(strengths,playerOrigin:arena.playerOrigin);
                    else RestoreField(arena,snapshot,relocating);
                    return;
                }
                int columns = Mathf.CeilToInt(Mathf.Sqrt(pairs * 2f));
                columns = Mathf.Min(columns, pairs);
                int rows = Mathf.CeilToInt((float)pairs / columns);
                if ((uint)settings.redArcherPercent > 100 || (uint)settings.blueArcherPercent > 100 ||
                    !(settings.archerRange >= 3 && settings.archerRange <= 24) ||
                    settings.flightTicks < 3 || settings.flightTicks > 18 || (uint)settings.arrowsPerVolley > 12 ||
                    (uint)settings.archersPerArrow > 10 || !(settings.arcHeight >= .3f && settings.arcHeight <= 2f) ||
                    !(settings.arrowSpread >= 0 && settings.arrowSpread <= 2f) ||
                    settings.members < 1 || settings.members > 37 || settings.attackTicks < 1 ||
                    settings.ordersPerTick < 1 || settings.damage < 1 || settings.damage > 37 ||
                    !(Speed >= .5f && Speed <= 6) || !(Range >= 2 && Range <= 6))
                    throw new ArgumentException("InvalidConfig");
                var layout = new FormationLayout(settings.members, Mathf.CeilToInt(Mathf.Sqrt(settings.members)), settings.spacing);
                RenderLayout = layout;
                // Preserve the original lanes through 50 pairs. Leave room to march on both edges.
                float columnStep = pairs <= 50 ? 5.6f : 53f / (columns - 1);
                float rowStep = pairs <= 50 ? 11f : 53f / rows;
                float separation = pairs <= 50 ? 3.5f : rowStep * .31f;
                // Rotate the two anchors together so the direction comparison keeps range and timing fixed.
                Vector2 axis = Vector2.up;
                if (pairs == 1 && settings.duelAngle != 0)
                {
                    if (settings.duelAngle != 45 && settings.duelAngle != 90)
                        throw new ArgumentException("Invalid duel angle");
                    axis = settings.duelAngle == 90 ? Vector2.right : Vector2.one.normalized;
                }
                int n = 0;
                for (int pair = 0; pair < pairs; pair++)
                {
                    float u = settings.Center.x - LocalBattleArena.X + (pair % columns - (columns - 1) * .5f) * columnStep;
                    float v = settings.Center.z - LocalBattleArena.Z + (pair / columns - (rows - 1) * .5f) * rowStep;
                    int first = n;
                    for (int side = 0; side < 2; side++)
                    {
                        if (pair >= (side == 0 ? settings.redSquads : settings.blueSquads)) continue;
                        var unit = new Unit(settings.members)
                        {
                            archer = side == 0 ? IsArcher(pair, settings.redSquads, settings.redArcherPercent)
                                : IsArcher(pair, settings.blueSquads, settings.blueArcherPercent),
                            position = new Vector3(u, v) + (Vector3)axis * (side == 0 ? -separation : separation),
                            heading = side == 0 ? axis : -axis,
                            team = side, target = -1
                        };
                        if (nav != null)
                        {
                            if (!nav.IsWalkable(unit.position, "ground"))
                                throw new InvalidOperationException("SpawnBlocked " + unit.position);
                            unit.motor = new SquadMovement(nav, traffic, "local" + n, unit.position, "ground", unit.heading, layout, Speed);
                            unit.motor.State.teamId = side;
                        }
                        if (unit.archer) ArcherSquads++;
                        units[n++] = unit;
                    }
                    if (n == first + 2)
                    {
                        units[first].target = first + 1;
                        units[first + 1].target = first;
                    }
                }
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private bool FindDeployment(Vector2Int center, int id, System.Collections.Generic.List<Vector3> occupied, out Vector3 point)
        {
            var preferred = new Vector3(center.x + Outposts[id].x, center.y + Outposts[id].y);
            point = default;
            float best = float.MaxValue;
            // The next ring can be closer than a corner in the current ring.
            for (int r = 0; r < LocalBattleArena.Size && r*r < best; r++)
            for (int y = -r; y <= r; ++y)
            for (int x = -r; x <= r; x += Math.Abs(y) == r ? 1 : 2*r)
            {
                int distance = x*x + y*y;
                if (distance >= best) continue;
                Vector3 p = preferred + new Vector3(x,y);
                if (!map.boundsUV.Contains(p)) continue;
                bool taken = false;
                foreach (var other in occupied)
                    if ((other-p).sqrMagnitude < 49) { taken = true; break; }
                if (taken || !nav.IsWalkable(p,"ground")) continue;
                point = p;
                best = distance;
            }
            return best < float.MaxValue;
        }

        public bool CanDeployAt(Vector2Int center)
        {
            if (!CanRelocate || !nav.ReadyForOrder) return false;
            var occupied = new System.Collections.Generic.List<Vector3>(units.Length);
            for (int i=PlayerSquads; i<units.Length; ++i)
                if (units[i].count > 0) occupied.Add(units[i].motor.State.anchorUVH);
            for (int i=0; i<PlayerSquads; ++i)
            {
                if (units[i].count == 0) continue;
                if (!FindDeployment(center,i,occupied,out var p)) return false;
                occupied.Add(p);
            }
            return true;
        }

        private void DeployAroundCity(int[] strengths,WorldSessionState.Snapshot snapshot=null,
            Vector3 origin=default,bool relocating=true,Vector2Int? playerOrigin=null)
        {
            var layout = new FormationLayout();
            // Reserve surviving guards before processing the player-first array.
            var reserved = new System.Collections.Generic.List<Vector3>();
            if (relocating && snapshot != null)
                for (int i = PlayerSquads; i < units.Length; ++i)
                    if (snapshot.roster.TryGetValue(WorldSessionState.Snapshot.Identity(i), out var guard) && guard.count > 0)
                        reserved.Add(guard.World - origin);
            for (int id = 0; id < units.Length; id++)
            {
                bool player = id < PlayerSquads;
                var unit = new Unit { team = player ? 1 : 0, target = -1,
                    heading = Outposts[id].y < 0 && !player ? Vector2.up : Vector2.down };
                Vector2Int center=player && playerOrigin.HasValue ? playerOrigin.Value : new Vector2Int(LocalBattleArena.Size/2,LocalBattleArena.Size/2);
                WorldSessionState.Regiment saved=null;
                string identity=WorldSessionState.Snapshot.Identity(id);
                snapshot?.roster.TryGetValue(identity,out saved);
                int count = saved?.count ?? (strengths == null ? (player ? 36 : 18) : strengths[id]);
                bool retain = saved != null && (!relocating || !player || count == 0);
                if (retain)
                {
                    unit.heading=saved.heading;
                    unit.position=saved.World-origin;
                }
                else if (count > 0)
                {
                    if (!FindDeployment(center,id,reserved,out unit.position))
                        throw new InvalidOperationException("No legal deployment near city");
                    reserved.Add(unit.position);
                }
                unit.motor = new SquadMovement(nav, traffic, identity, unit.position, retain ? saved.surface : "ground",
                    unit.heading, layout, Speed, count == 0);
                unit.motor.State.teamId = unit.team;
                while (unit.count > count)
                {
                    int slot = --unit.count;
                    unit.deaths[slot] = -100;
                    unit.motor.RemoveMember(unit.motor.State.members[slot].memberId);
                }
                if(saved!=null)
                {
                    unit.lastHit=saved.lastHit;
                    unit.nextStrike=saved.nextStrike;
                    unit.deaths=(int[])saved.deaths.Clone();
                    for(int slot=count;slot<unit.deaths.Length;slot++)
                    {
                        var member=unit.motor.State.members[slot];
                        member.positionUVH=saved.frozen[slot]+(saved.sourceOrigin-origin);
                        member.surfaceId=saved.deathSurfaces[slot];
                    }
                }
                unit.motor.State.hp = unit.count * 100;
                units[id] = unit;
            }
        }

        private int offscreenRed;
        private bool peaceful;
        public long ContactPairs { get; private set; }
        public long FilteredPairs { get; private set; }
        public long ContactSweeps { get; private set; }
        public long StepTicks { get; private set; }

        public bool CanRelocate
        {
            get
            {
                if (!field || traffic.HasReservations) return false;
                foreach(var gate in nav.State.gates.Values)
                {
                    if (gate.pendingClose) return false;
                    foreach(var unit in units)
                    {
                        var state=unit.motor.State;
                        if(unit.count>0 && nav.GateTouches(gate.gateId,state.anchorUVH,state.anchorSurfaceId,.5f)) return false;
                    }
                }
                foreach(var unit in units)
                    if(unit.motor.Reserved || unit.count>0 && nav.Domain.TrySurface(unit.motor.State.anchorSurfaceId,out var region) &&
                        (region.role==SurfaceRole.Stair || region.role==SurfaceRole.GatePassage)) return false;
                return true;
            }
        }

        internal static LocalBattleSession Resume(LocalBattleArena arena,WorldSessionState.Snapshot snapshot,
            bool guards,bool relocating)
        {
            return new LocalBattleSession(new LocalBattleConfig
            {
                load=LocalBattleConfig.Load.Full,blueSquads=PlayerSquads,redSquads=guards ? 5 : 0
            },arena,true,null,snapshot,relocating);
        }

        private void RestoreField(LocalBattleArena arena,WorldSessionState.Snapshot snapshot,bool relocating)
        {
            Tick=snapshot.tick;
            nav.State.tick=Tick;
            nav.State.navRevision=snapshot.revision;
            nav.State.permissionRevision=snapshot.permission;
            foreach(var pair in snapshot.gates)
                if(nav.State.gates.ContainsKey(pair.Key))
                    nav.State.gates[pair.Key]=JsonUtility.FromJson<GateState>(JsonUtility.ToJson(pair.Value));
            if (units.Length==PlayerSquads)
            {
                peaceful=true;
                foreach(var record in snapshot.roster.Values)
                {
                    if(!record.id.StartsWith("frontier:guard:",StringComparison.Ordinal)) continue;
                    peaceful=false;
                    offscreenRed+=record.count;
                }
            }
            DeployAroundCity(null,snapshot,WorldSessionState.Snapshot.Origin(arena),relocating,arena.playerOrigin);
            var origin=WorldSessionState.Snapshot.Origin(arena);
            foreach(var u in units)
            {
                if (u.count==0 || relocating && u.team==1 ||
                    !snapshot.roster.TryGetValue(u.motor.State.squadId,out var saved)) continue;
                u.target=Array.FindIndex(units,x=>x.motor.State.squadId==saved.targetId);
                if(!saved.marching) continue;
                u.destination=saved.goal+(saved.sourceOrigin-origin);
                if(!u.motor.Move(u.destination,saved.goalSurface))
                    throw new InvalidOperationException("RESTORE_PATH_FAILED");
            }
        }

        public bool Stop(int id,int epoch)
        {
            if (epoch!=Epoch || !field || (uint)id>=PlayerSquads || Result!=Outcome.Running ||
                units[id].count==0 || !units[id].motor.Stop()) return false;
            units[id].destination=units[id].position;
            return true;
        }

        public bool Order(int id,Vector3 point,string surface)
        {
            if (!field || (uint)id>=PlayerSquads || Result!=Outcome.Running || units[id].count==0 ||
                string.IsNullOrEmpty(surface)) return false;
            var unit=units[id];
            if(!unit.motor.Move(point,surface)) return false;
            unit.destination=point;
            unit.withdrawing=unit.action==2;
            return true;
        }

        private static int nextEpoch;
        public int Epoch { get; } = System.Threading.Interlocked.Increment(ref nextEpoch);

        internal bool Submit(int id, Vector3 point, string surface, FormationMovePreview preview)
        {
            if (!field || (uint)id >= PlayerSquads || Result != Outcome.Running) return false;
            var unit=units[id];
            if (unit.count==0 || !unit.motor.SubmitPreview(preview,point,surface)) return false;
            unit.destination=point;
            unit.withdrawing=unit.action==2;
            return true;
        }

        public bool Order(int id, Vector3 point)
        {
            if (!field || (uint)id >= PlayerSquads || Result != Outcome.Running) return false;
            var unit = units[id];
            if (map.singleLayer)
            {
                string region=null;
                foreach(var s in map.surfaces)
                {
                    if(!nav.IsWalkable(point,s.surfaceId)) continue;
                    if(region!=null) return false;
                    region=s.surfaceId;
                }
                return Order(id,point,region);
            }
            if (unit.count == 0 || !unit.motor.MoveLocal(point, false)) return false;
            unit.destination = point;
            unit.withdrawing = unit.action == 2;
            return true;
        }

        private float ContactDistanceSquared(Vector3 a, Vector3 b)
        {
            Vector3 delta = a-b;
            var grid = map?.worldGrid;
            if (grid != null)
            {
                float horizontal = delta.x*delta.x + delta.y*delta.y;
                if (horizontal > Range*Range) return horizontal;
                delta.z += grid.Elevation(a.x,a.y) - grid.Elevation(b.x,b.y);
            }
            return delta.sqrMagnitude;
        }

        private void Contact(Unit unit)
        {
            unit.target = -1;
            float best = float.PositiveInfinity;
            for (int i = 0; i < units.Length; i++)
            {
                Unit other = units[i];
                if (other.team == unit.team || other.count == 0) continue;
                ContactPairs++;
                float d = ContactDistanceSquared(unit.position,other.position);
                if (d > Range * Range || d >= best) { FilteredPairs++; continue; }
                int previous = unit.target;
                unit.target = i;
                if (!InRange(unit, other)) unit.target = previous;
                else best = d;
            }
            if (unit.target < 0 || unit.motor.Arrived) unit.withdrawing = false;
            if (unit.target >= 0 && !unit.withdrawing && !unit.motor.Arrived) unit.motor.Stop();
        }

        private int Nearest(Unit unit)
        {
            int best = -1;
            float distance = float.PositiveInfinity;
            for (int i = 0; i < units.Length; i++)
            {
                var other = units[i];
                if (other.team == unit.team || other.count == 0) continue;
                float d = (other.position - unit.position).sqrMagnitude;
                if (d >= distance) continue;
                distance = d;
                best = i;
            }
            return best;
        }

        private bool InRange(Unit a, Unit b)
        {
            if(!field) ContactPairs++;
            float reach = Reach(a);
            if (ContactDistanceSquared(a.position,b.position) > reach * reach)
            {
                if(!field) FilteredPairs++;
                return false;
            }
            // Local ranged attacks do not require a walkable path between the two anchors.
            if (a.archer) return true;
            string from=a.motor.State.anchorSurfaceId, to=b.motor.State.anchorSurfaceId;
            // Both region identities participate even when portal endpoints coincide.
            if (a.contactTarget != a.target || a.contactRevision != nav.NavRevision ||
                a.contactFrom != a.position || a.contactTo != b.position || a.fromRegion!=from || a.toRegion!=to)
            {
                a.contactTarget = a.target;
                a.contactRevision = nav.NavRevision;
                a.contactFrom = a.position;
                a.contactTo = b.position;
                a.fromRegion=from;
                a.toRegion=to;
                ContactSweeps++;
                a.clear = from==to ? nav.CanSweep(from,a.position,b.position) :
                    nav.CanReachAcrossPortal(a.position,from,b.position,to,"infantry",Range);
            }
            return a.clear;
        }

        private void Orders()
        {
            int sent = 0;
            for (int i = 0; i < units.Length; i++)
            {
                int id = cursor++ % units.Length;
                Unit u = units[id];
                if (u.count == 0) continue;
                if (u.target < 0 || units[u.target].count == 0) u.target = Nearest(u);
                if (u.target < 0) continue;
                Unit target = units[u.target];
                if (InRange(u, target))
                {
                    if (!u.motor.Arrived) u.motor.Stop();
                    continue;
                }
                if (Tick < u.nextOrder || !u.motor.Arrived) continue;
                Vector3 direction = (target.position - u.position).normalized;
                float travel = Vector3.Distance(u.position, target.position) - (Reach(u) - .15f);
                if (target.target == id && u.archer == target.archer) travel *= .5f;
                u.destination = u.position + direction * Mathf.Max(.1f, travel);
                u.nextOrder = Tick + 10;
                if (!u.motor.MoveLocal(u.destination, false)) u.nextOrder += 20;
                if (++sent >= config.ordersPerTick) break;
            }
        }

        public uint StateHash()
        {
            uint hash = 2166136261u;
            void Add(int value) => hash = unchecked((hash ^ (uint)value) * 16777619u);
            Add(Tick);
            Add((int)Result);
            foreach (Unit unit in units)
            {
                if (unit.archer)
                {
                    Add(unit.launchTick);
                    Add(unit.volleyTarget);
                }
                Add(unit.team);
                Add(unit.target);
                Add(unit.count);
                Add(unit.position.x.GetHashCode());
                Add(unit.position.y.GetHashCode());
                Add(unit.heading.x.GetHashCode());
                Add(unit.heading.y.GetHashCode());
                Add(unit.action);
                foreach (int death in unit.deaths) Add(death);
            }
            return hash;
        }

        // Exercise the same squad navigator without switching to contact after reaching the first lane.
        private void MarchOrders()
        {
            int issued = 0;
            for (int i = 0; i < units.Length; i++)
            {
                var unit = units[marchIndex++ % units.Length];
                if (!unit.motor.Arrived || unit.nextOrder > Tick) continue;
                if (unit.destination == Vector3.zero)
                    unit.destination = unit.position + Vector3.right * 1.6f;
                if (unit.motor.MoveLocal(unit.destination, true))
                {
                    float dx = unit.destination.x > unit.position.x ? -3.2f : 3.2f;
                    unit.destination += Vector3.right * dx;
                }
                unit.nextOrder = Tick + 10;
                if (++issued >= config.ordersPerTick) break;
            }
        }

        public void Step()
        {
            long start=System.Diagnostics.Stopwatch.GetTimestamp();
            StepCore();
            StepTicks+=System.Diagnostics.Stopwatch.GetTimestamp()-start;
        }

        private void Launch(Unit unit)
        {
            // Snapshot the visual count once. Casualties affect only the next volley.
            if (lastVolleyTick != Tick)
            {
                lastVolleyTick = Tick;
                LastVolleyArrows = 0;
            }
            int density = config.archersPerArrow;
            unit.launchArrows = density == 0 ? ArrowsPerVolley :
                Math.Min(ArrowsPerVolley, (unit.count + density - 1) / density);
            LastVolleyArrows += unit.launchArrows;
            unit.launchTick = Tick;
            unit.launchFrom = unit.position;
            unit.launchTo = units[unit.target].position;
            unit.volleyTarget = unit.target;
            Volleys++;
        }

        // One in-flight event per squad. The visual arrow count never multiplies damage.
        private void ResolveVolleys()
        {
            foreach (var shooter in units)
            {
                if (shooter.volleyTarget < 0 || shooter.launchTick + FlightTicks != Tick) continue;
                Unit target = units[shooter.volleyTarget];
                if (target.count > 0) target.pending += config.damage;
                shooter.volleyTarget = -1;
            }
        }

        private void StepCore()
        {
            if (Result != Outcome.Running) return;
            Tick++;
            if (nav == null)
            {
                foreach (var unit in units)
                {
                    unit.action = 1 + (Tick / 40) % 2;
                    if (!unit.archer || unit.target < 0 || config.route == LocalBattleConfig.Route.March) continue;
                    unit.action = 2;
                    if (Tick % VolleyInterval == 1) Launch(unit);
                }
                return;
            }
            nav.State.tick = Tick;
            bool marching = config.route == LocalBattleConfig.Route.March;
            bool launchStep = ArcherSquads > 0 && !marching && Tick % VolleyInterval == 1;
            bool impactStep = ArcherSquads > 0 && !marching && Tick > FlightTicks && (Tick - FlightTicks) % VolleyInterval == 1;
            if (impactStep) ResolveVolleys();
            // Fully engaged squads only need work at melee, launch and impact boundaries.
            // Re-evaluate on a topology change and always run terminal checks.
            if (!field && !marching && !launchStep && !impactStep && Attacking == units.Length && nav.NavRevision == engagedRevision &&
                Tick % config.attackTicks != 0 && (config.continuous || (Tick < 3600 && Tick - lastActivity < 300)))
                return;
            if (marching) MarchOrders();
            else if (!field) Orders();
            traffic.BeginLocalMovement(Speed * StepTime);
            try
            {
                foreach (var u in units)
                {
                    if (u.count == 0) continue;
                    if (u.motor.Arrived)
                    {
                        u.heading = u.motor.State.headingUV;
                        continue;
                    }
                    traffic.BeginRegimentMovement(u.motor.State.squadId);
                    u.motor.Advance(StepTime);
                    traffic.EndRegimentMovement();
                    if (u.position != u.motor.State.anchorUVH) lastActivity = Tick;
                    u.position = u.motor.State.anchorUVH;
                    u.heading = u.motor.State.headingUV;
                }
            }
            finally
            {
                traffic.EndMovementPhase();
            }
            if (field && map.singleLayer) nav.UpdatePendingGates();
            engagedRevision = nav.NavRevision;
            Attacking = 0;
            foreach (var u in units)
            {
                if (u.count == 0) continue;
                if (field) Contact(u);
                u.action = u.motor.Arrived ? 0 : 1;
                if (marching || u.action != 0 || u.target < 0) continue;
                Unit target = units[u.target];
                if (target.count == 0 || !InRange(u, target)) continue;
                u.heading = ((Vector2)(target.position - u.position)).normalized;
                u.action = 2;
                Attacking++;
                if (field)
                {
                    if (Tick >= u.nextStrike)
                    {
                        target.pending += u.team == 1 ? 2 : 1;
                        u.nextStrike = Tick + 15;
                    }
                }
                else if (u.archer)
                {
                    if (launchStep) Launch(u);
                }
                else if (Tick % config.attackTicks == 0) target.pending += config.damage;
            }
            int red = offscreenRed, blue = 0;
            foreach (var u in units)
            {
                if (u.pending != 0)
                {
                    u.lastHit = lastActivity = Tick;
                    if (!config.holdStrength)
                    {
                        int remaining = Mathf.Max(0, u.count - u.pending);
                        while (u.count > remaining)
                        {
                            int slot = --u.count;
                            u.deaths[slot] = Tick;
                            if (u.count == 0) engagedRevision = -1;
                            u.motor.RemoveMember(u.motor.State.members[slot].memberId);
                        }
                        u.motor.State.hp = 100 * remaining;
                    }
                    u.pending = 0;
                }
                if (u.team == 0) red += u.count;
                else blue += u.count;
            }
            if (peaceful) return;
            if (red == 0) Result = blue == 0 ? Outcome.Draw : Outcome.Blue;
            else if (blue == 0) Result = Outcome.Red;
            else if (!field && !config.continuous && Tick - lastActivity >= 300) Result = Outcome.Stalled;
            else if (!field && !config.continuous && Tick >= 3600) Result = Outcome.Timeout;
            if (Result == Outcome.Running) return;
            Attacking = 0;
            foreach (var unit in units)
            {
                unit.action = 0;
                unit.target = -1;
                if (unit.count > 0 && !unit.motor.Arrived) unit.motor.Stop();
            }
        }

        public void Dispose()
        {
            nav?.ReleaseNativeNavigation();
            if (!map) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(map);
            else UnityEngine.Object.DestroyImmediate(map);
        }
    }
}
