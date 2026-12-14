using System;
using System.Collections.Generic;
using Sanguo.Data;
using Sanguo.Simulation;
using UnityEngine;
using UnityEngine.Rendering;

namespace Sanguo.Presentation
{
    public sealed class LocalBattleRenderer : IDisposable
    {
        [Serializable]
        private struct Frame
        {
            public float x, y, w, h, px, py;
        }

        [Serializable]
        private sealed class Catalog
        {
            public Frame[] frames;
        }

        public int Visible { get; private set; }
        public int Drawn { get; private set; }
        public int Corpses { get; private set; }
        public int Flags { get; private set; }
        public int Batches { get; private set; }
        public bool Instanced { get; }
        private const int Capacity = 128;
        private sealed class Batch
        {
            public readonly Matrix4x4[] matrices = new Matrix4x4[Capacity];
            public readonly MaterialPropertyBlock props = new MaterialPropertyBlock();
            public Material material;
            public int count;
        }

        private readonly List<Batch> batches = new();
        private LocalBattleSession source;
        private int lastTick;
        private bool lastLod, lastOverview;
        private readonly Vector4[] rects = new Vector4[Capacity], colors = new Vector4[Capacity];
        private readonly Mesh mesh = new Mesh { name = "Local troops" };
        private readonly Material material;
        private readonly Frame[] frames;
        private readonly Frame[] archerFrames;
        private readonly Material archerMaterial;
        private readonly Mesh archerMesh;
        private readonly Shader volleyShader;
        private LocalVolleyEffects volleys;
        private Material activeMaterial;
        private Mesh activeMesh;
        private readonly LocalBattleArena arena;
        private readonly Camera view;
        private static readonly FormationLayout FieldFormation = new FormationLayout();
        private readonly List<Vector3> vertices;
        private readonly List<Vector2> uv;
        private readonly List<Color32> tint;
        private readonly List<int> indices;
        private int buffered;
        private Vector3 right, up, forward, eye;
        private float halfWidth, halfHeight;

        public LocalBattleRenderer(Camera camera, LocalBattleArena terrain, Texture2D atlas, TextAsset catalog,
            Shader shader, bool forceMesh = false, Texture2D archerAtlas = null, TextAsset archerFrames = null,
            Shader volleyShader = null)
        {
            view = camera;
            arena = terrain;
            this.volleyShader = volleyShader;
            if (!atlas || !catalog || !shader || !shader.isSupported) throw new InvalidOperationException("ArtMissing");
            frames = JsonUtility.FromJson<Catalog>(catalog.text)?.frames;
            if (frames == null || frames.Length != 120) throw new InvalidOperationException("ArtMissing");
            Instanced = SystemInfo.supportsInstancing && !forceMesh;
            material = new Material(shader) { mainTexture = atlas, enableInstancing = Instanced };
            if (archerAtlas && archerFrames)
            {
                this.archerFrames = JsonUtility.FromJson<Catalog>(archerFrames.text)?.frames;
                if (this.archerFrames?.Length != 120) throw new InvalidOperationException("ArcherArtMissing");
                archerMaterial = new Material(shader) { mainTexture = archerAtlas, enableInstancing = Instanced };
                if (!Instanced)
                {
                    archerMesh = new Mesh { name = "Local archers" };
                    archerMesh.MarkDynamic();
                }
            }
            if (Instanced)
            {
                mesh.vertices = new[] { Vector3.zero, Vector3.right, Vector3.one - Vector3.forward, Vector3.up };
                mesh.uv = new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up };
                mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            }
            else
            {
                mesh.MarkDynamic();
                vertices = new();
                uv = new();
                tint = new();
                indices = new();
            }
        }

        public void Draw(LocalBattleSession battle, bool lod, bool overview, int endPoseTicks = 0, float fraction = 0)
        {
            var t = view.transform;
            Vector3 r = t.right, vertical = t.up, position = t.position;
            float size = view.orthographicSize, width = size * view.aspect;
            int tick = battle.Tick + endPoseTicks;
            if (!overview && volleyShader && battle.ArcherSquads > 0 && battle.ArrowsPerVolley > 0)
            {
                volleys ??= new LocalVolleyEffects(volleyShader);
                volleys.Draw(battle, arena, view, tick + Mathf.Clamp01(fraction));
            }
            // The simulation owns all poses. Reuse the last submitted instances between fixed ticks.
            if (Instanced && source == battle && lastTick == tick && lastLod == lod && lastOverview == overview &&
                right.Equals(r) && up.Equals(vertical) && eye.Equals(position) && halfHeight == size && halfWidth == width)
            {
                for (int i = 0; i < Batches; i++) Issue(batches[i]);
                return;
            }
            source = battle;
            lastTick = tick;
            lastLod = lod;
            lastOverview = overview;
            Visible = Drawn = Corpses = Flags = Batches = buffered = 0;
            right = r;
            up = vertical;
            forward = t.forward;
            eye = position;
            halfHeight = size;
            halfWidth = width;
            var formation = battle.RenderLayout ?? FieldFormation;
            int limit = !lod || halfHeight < 38 ? formation.Count : halfHeight < 51 ? 16 : 4;
            if (!Instanced)
            {
                // One quad per slot, alive or fading. 400 x 37 x 4 = 59200 vertices fits UInt16.
                int slots = battle.units.Length * formation.Count;
                if (vertices.Capacity < slots * 4)
                {
                    vertices.Capacity = uv.Capacity = tint.Capacity = slots * 4;
                    indices.Capacity = slots * 6;
                }
            }
            DrawGroup(battle, formation, tick, limit, overview, false);
            if (!overview && battle.ArcherSquads > 0)
                DrawGroup(battle, formation, tick, limit, false, true);
        }

        private void DrawGroup(LocalBattleSession battle, FormationLayout formation, int tick, int limit,
            bool overview, bool archers)
        {
            activeMaterial = archers && archerMaterial ? archerMaterial : material;
            activeMesh = archers && archerMesh ? archerMesh : mesh;
            var catalog = archers ? archerFrames ?? frames : frames;
            float margin = Mathf.Max(4, formation.MaximumRadius);
            int id = 0;
            foreach (var unit in battle.units)
            {
                id++;
                if (!overview && unit.archer != archers) continue;
                var anchor = arena.World(unit.position);
                Vector4 color = unit.team == 0 ? new Vector4(1,.13f,.055f,1) : new Vector4(.055f,.52f,1,1);
                if (tick - unit.lastHit < 2)
                {
                    // Keep the field scene's feedback. Large volleys should not turn whole ranks white.
                    color = volleyShader
                        ? Vector4.Lerp(color, Vector4.one, Mathf.Lerp(.28f, .085f, Mathf.InverseLerp(18, 65, halfHeight)))
                        : Vector4.one;
                }
                if (overview)
                {
                    if (unit.count > 0 && Inside(anchor, 0))
                    {
                        float scale = halfHeight * .025f;
                        Submit(anchor - right * scale * .5f - forward * 3, scale, scale * .68f,
                            new Vector4(-1, 0, 0, 0), color);
                        Flags++;
                    }
                    continue;
                }
                var heading = new Vector3(unit.heading.x, 0, unit.heading.y);
                int angle = (Mathf.RoundToInt(Mathf.Atan2(Vector3.Dot(heading, right),
                    Vector3.Dot(heading, up)) * 4 / Mathf.PI) + 8) % 8;
                int dir = Mathf.Min(angle, 8 - angle);
                bool flip = angle > 0 && angle < 4;
                int phase = unit.action == 2 ? tick % 20 * 8 / 20 : (int)(tick / (unit.action == 1 ? 2.6f : 3));
                if (unit.archer && unit.action == 2)
                {
                    int age = unit.launchTick < 0 ? tick : tick - unit.launchTick;
                    phase = (4 + age % battle.VolleyInterval * 8 / battle.VolleyInterval) & 7;
                }
                bool inView = Inside(anchor, margin);
                Vector2 direction = FormationLayout.NormalizeHeading(unit.heading);
                NavigationSurface area=null;
                if (battle.nav!=null && battle.nav.Map.singleLayer)
                    battle.nav.Domain.TrySurface(unit.motor.State.anchorSurfaceId,out area);
                bool narrow=WallFormation.Narrow(area);
                int representatives=Mathf.Min(8,unit.count);
                for (int i = 0; i < formation.Count; i++)
                {
                    bool dead = i >= unit.count;
                    int age = tick - unit.deaths[i];
                    if (dead && age >= 12 || !dead && !inView) continue;
                    Vector3 p = dead ? unit.motor.State.members[i].positionUVH :
                        unit.position + (Vector3)formation.OffsetNormalized(i, direction);
                    if (!dead && narrow)
                    {
                        if(i>=representatives) { Visible++; continue; }
                        p=WallFormation.Foot(area,unit.position,i,representatives);
                    }
                    Vector3 foot = arena.World(p);
                    if (!dead && area!=null && area.role!=SurfaceRole.Ground && !narrow)
                        foot.y=anchor.y;
                    if (!Inside(foot, 0)) continue;
                    if (!dead)
                    {
                        Visible++;
                        int shown=narrow ? representatives : unit.count;
                        if (shown > limit && i * limit / shown == (i + 1) * limit / shown) continue;
                        Drawn++;
                    }
                    else Corpses++;
                    int frame = dead ? 0 : unit.action * 40 + dir * 8 +
                        ((phase + (unit.action == 2 ? 0 : i * 5 + id)) & 7);
                    Frame f = catalog[frame];
                    float w = f.w / 64, h = f.h / 64;
                    var rect = new Vector4(flip ? f.x + f.w : f.x, f.y, flip ? -f.w : f.w, f.h) / 1024;
                    color.w = dead ? 1 - age / 12f : 1;
                    Submit(foot - forward * .32f - right * (w * (flip ? 1 - f.px : f.px)) - up * (h * f.py),
                        w, h, rect, color);
                }
            }
            Flush();
        }

        private bool Inside(Vector3 point, float margin)
        {
            Vector3 d = point - eye;
            return Mathf.Abs(Vector3.Dot(d, right)) <= halfWidth + margin &&
                Mathf.Abs(Vector3.Dot(d, up)) <= halfHeight + margin;
        }

        private void Submit(Vector3 origin, float w, float h, Vector4 rect, Vector4 color)
        {
            if (Instanced)
            {
                if (Batches == batches.Count) batches.Add(new Batch());
                ref Matrix4x4 m = ref batches[Batches].matrices[buffered];
                m.m00 = right.x * w; m.m10 = right.y * w; m.m20 = right.z * w;
                m.m01 = up.x * h; m.m11 = up.y * h; m.m21 = up.z * h;
                m.m02 = forward.x; m.m12 = forward.y; m.m22 = forward.z;
                m.m03 = origin.x; m.m13 = origin.y; m.m23 = origin.z; m.m33 = 1;
                rects[buffered] = rect;
                colors[buffered++] = color;
                if (buffered == Capacity) Flush();
                return;
            }
            int n = vertices.Count;
            for (int j = 0; j < 4; j++)
            {
                int x = j == 1 || j == 2 ? 1 : 0, y = j / 2;
                vertices.Add(origin + right * (x * w) + up * (y * h));
                uv.Add(new Vector2(rect.x + x * rect.z, rect.y + y * rect.w));
                tint.Add((Color)color);
            }
            indices.Add(n); indices.Add(n + 1); indices.Add(n + 2);
            indices.Add(n); indices.Add(n + 2); indices.Add(n + 3);
        }

        private void Issue(Batch batch)
        {
            Graphics.DrawMeshInstanced(mesh, 0, batch.material, batch.matrices, batch.count, batch.props,
                ShadowCastingMode.Off, false, 0, view, LightProbeUsage.Off);
        }

        private void Flush()
        {
            if (Instanced)
            {
                if (buffered == 0) return;
                var batch = batches[Batches];
                batch.material = activeMaterial;
                batch.count = buffered;
                batch.props.SetVectorArray("_Frame", rects);
                batch.props.SetVectorArray("_Team", colors);
                Issue(batch);
                buffered = 0;
            }
            else
            {
                if (vertices.Count == 0) return;
                activeMesh.Clear();
                activeMesh.SetVertices(vertices);
                activeMesh.SetUVs(0, uv);
                activeMesh.SetColors(tint);
                activeMesh.SetTriangles(indices, 0);
                Graphics.DrawMesh(activeMesh, Matrix4x4.identity, activeMaterial, 0, view, 0, null, false, false, false);
                vertices.Clear();
                uv.Clear();
                tint.Clear();
                indices.Clear();
            }
            Batches++;
        }

        public void Dispose()
        {
            source = null;
            batches.Clear();
            volleys?.Dispose();
            if (archerMesh) UnityEngine.Object.Destroy(archerMesh);
            if (archerMaterial) UnityEngine.Object.Destroy(archerMaterial);
            UnityEngine.Object.Destroy(material);
            UnityEngine.Object.Destroy(mesh);
        }
    }
}
