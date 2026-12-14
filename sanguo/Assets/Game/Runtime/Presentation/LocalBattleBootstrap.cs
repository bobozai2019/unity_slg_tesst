using System;
using Sanguo.Data;
using Sanguo.Platform;
using Sanguo.Simulation;
using Sanguo.Streaming;
using UnityEngine;
using Load = Sanguo.Data.LocalBattleConfig.Load;

namespace Sanguo.Presentation
{
    [DefaultExecutionOrder(200)]
    public sealed partial class LocalBattleBootstrap : MonoBehaviour
    {
        public string mapHash, artHash, expectedTerrain;
        public Texture2D atlas, archerAtlas;
        public TextAsset archerFrames;
        public TextAsset frames, arenaFile;
        public Shader shader, volleyShader;
        public Material instancedTemplate;
        public LocalBattleConfig config = new LocalBattleConfig { load = Load.Full, size = 18 };
        public LocalBattleSession Session { get; private set; }
        public LocalBattleRenderer Troops { get; private set; }
        public LocalBattleSample LastSample { get; private set; }
        public string Error { get; private set; }
        public bool Paused { get; private set; }
        public LocalBattleArena Arena { get; private set; }
        public int RunVersion { get; private set; }
        public bool forceMesh, hidePanel, mobileStress;
        private int previousFrameRate;
        private BiomeWorldStreaming world;
        private Camera view;
        private PlayerCity city;
        private AutumnFoothillsCamera controls;
        private LocalBattleSample sample;
        private double readyAt, accumulator;
        private float originalSize, originalMinimum;
        private Vector3 originalFocus;
        private int alive, red, blue;
        private bool finished;
        private int panStep;
        private int endPoseTicks;
        private double nextPan;
        private double setupMs, firstDrawMs, runStart;

        private void Start()
        {
            world = GetComponent<BiomeWorldStreaming>();
            view = GetComponent<Camera>();
            controls = GetComponent<AutumnFoothillsCamera>();
            city = GetComponent<PlayerCity>();
            originalFocus = world.Focus;
            originalSize = view.orthographicSize;
            originalMinimum = world.MinimumSize;
            previousFrameRate = Application.targetFrameRate;
            world.MinimumSize = mobileStress ? 8 : 18;
            // A fast pinch over the small arena would fetch both adjacent columns
            // even though they remain outside the final detail view.
            if (mobileStress) world.FixedPreloadMargin = true;
            controls.Battle = this;
            if (city) city.HideCityControls = true;
            if (!ReadBenchmark(Application.absoluteURL)) return;
            StartRun();
        }

        private bool ReadBenchmark(string address)
        {
            if (Uri.TryCreate(address, UriKind.Absolute, out var url))
            {
                var fields = url.Query.TrimStart('?').Split('&');
                if (Array.IndexOf(fields, "benchmark=1") < 0) return true;
                hidePanel = Array.IndexOf(fields, "hud=0") >= 0;
                forceMesh = Array.IndexOf(fields, "mesh=1") >= 0;
                try
                {
                    foreach (string item in fields)
                    {
                        var pair = item.Split('=');
                        if (pair[0] != "config") continue;
                        if (pair.Length != 2) throw new FormatException("config");
                        JsonUtility.FromJsonOverwrite(Uri.UnescapeDataString(pair[1].Replace('+', ' ')), config);
                    }
                }
                catch (Exception e)
                {
                    Error = "InvalidConfig";
                    Debug.LogError("[LocalBattle] InvalidConfig " + e.Message);
                    return false;
                }
            }
            return true;
        }

        private void ClearRun()
        {
            Arena = null;
            Session?.Dispose();
            Troops?.Dispose();
            Session = null;
            Troops = null;
            sample = LastSample = null;
            alive = red = blue = 0;
            accumulator = 0;
            endPoseTicks = 0;
            Paused = finished = false;
            Error = null;
        }

        public void StartRun()
        {
            RunVersion++;
            ClearRun();
            firstDrawMs = -1;
            runStart = Time.realtimeSinceStartupAsDouble;
            try
            {
                if (config.duration <= 0 || config.warmup < 0 || !Enum.IsDefined(typeof(Load), config.load))
                    throw new ArgumentException("InvalidConfig");
                if (mobileStress)
                {
                    config.continuous = true;
                    Application.targetFrameRate = config.targetFps;
                }
                if (config.load != Load.Map)
                {
                    var arena = arenaFile ? JsonUtility.FromJson<LocalBattleArena>(arenaFile.text) : null;
                    if (arena == null || arena.hash != expectedTerrain) throw new InvalidOperationException("ArenaStale");
                    if (city && Mathf.Abs(city.Position.x - config.Center.x) < 44 &&
                        Mathf.Abs(city.Position.z - config.Center.z) < 44)
                        throw new InvalidOperationException("SpawnBlocked: city");
                    Session = new LocalBattleSession(config, arena);
                    Arena = arena;
                    if (config.load != Load.Sim)
                        Troops = new LocalBattleRenderer(view, arena, atlas, frames, shader, forceMesh, archerAtlas, archerFrames, volleyShader);
                }
                world.FlyTo(config.Center, config.size);
                setupMs = (Time.realtimeSinceStartupAsDouble - runStart) * 1000;
                readyAt = Time.realtimeSinceStartupAsDouble + config.warmup;
                panStep = 0;
                nextPan = readyAt + 1;
            }
            catch (Exception e)
            {
                ClearRun();
                Error = e.Message;
                Debug.LogWarning("[LocalBattle] " + Error);
            }
        }

        public void TogglePause()
        {
            Paused = !Paused;
            ResetSampleWindow();
        }

        private void ResetSampleWindow()
        {
            sample = LastSample = null;
            finished = false;
            readyAt = Time.realtimeSinceStartupAsDouble + config.warmup;
        }

        private void LateUpdate()
        {
            if (Error != null || (Session == null && config.load != Load.Map)) return;
            double start = Time.realtimeSinceStartupAsDouble;
            if (!Paused && config.route == LocalBattleConfig.Route.Pan && start >= nextPan)
            {
                switch (panStep++ % 4)
                {
                    case 0: world.FlyTo(config.Center + new Vector3(155, 0, 130), 65); break;
                    case 1: world.FlyTo(config.Center, 115); break;
                    case 2: world.FlyTo(config.Center - new Vector3(140, 0, 105), 30); break;
                    case 3: world.FlyTo(config.Center, config.size); break;
                }
                nextPan = start + 3.5;
            }
            if (!Paused && Session != null)
            {
                accumulator += Time.unscaledDeltaTime * config.timeScale;
                for (int i = 0; accumulator >= .05 && i < 8; i++)
                {
                    if (Session.Result == LocalBattleSession.Outcome.Running) Session.Step();
                    else endPoseTicks++;
                    accumulator -= .05;
                }
            }
            double afterSim = Time.realtimeSinceStartupAsDouble;
            if (Session != null)
            {
                Troops?.Draw(Session, config.lod, world.OverviewOnly, endPoseTicks, Mathf.Clamp01((float)(accumulator / .05)));
                if (firstDrawMs < 0 && Troops != null && Troops.Drawn > 0)
                    firstDrawMs = (Time.realtimeSinceStartupAsDouble - runStart) * 1000;
                alive = red = blue = 0;
                foreach (var unit in Session.units)
                {
                    alive += unit.count;
                    if (unit.count == 0) continue;
                    if (unit.team == 0) red++;
                    else blue++;
                }
            }
            if (finished || Paused || start < readyAt) return;
            if (sample == null)
            {
                sample = new LocalBattleSample
                {
                    settings = config, mode = config.load.ToString(), route = config.route.ToString(), squads = Session?.units.Length ?? 0,
                    holdStrength = config.holdStrength, lod = config.lod,
                    renderer = Troops == null ? "none" : Troops.Instanced ? "instanced" : "mesh"
                };
                sample.Begin(view, world.Focus, city ? city.Position : Vector3.zero, mapHash, artHash);
                return;
            }
            sample.simulationMs += (afterSim - start) * 1000;
            sample.presentationMs += (Time.realtimeSinceStartupAsDouble - afterSim) * 1000;
            sample.alive = alive;
            sample.ticks = Session?.Tick ?? 0;
            sample.archerSquads = Session?.ArcherSquads ?? 0;
            sample.volleys = Session?.Volleys ?? 0;
            sample.lastVolleyArrows = Session?.LastVolleyArrows ?? 0;
            sample.attacking = Session?.Attacking ?? 0;
            sample.maxAttacking = Mathf.Max(sample.maxAttacking, sample.attacking);
            sample.moving = 0;
            if (Session != null)
                foreach (var u in Session.units)
                    if (u.action == 1 && u.count > 0) sample.moving++;
            sample.minMoving = Mathf.Min(sample.minMoving, sample.moving);
            sample.maxLag = Mathf.Max(sample.maxLag, (float)accumulator);
            sample.visible = Troops?.Visible ?? 0;
            sample.drawn = Troops?.Drawn ?? 0;
            sample.flags = Troops?.Flags ?? 0;
            sample.corpses = Troops?.Corpses ?? 0;
            sample.batches = Troops?.Batches ?? 0;
            sample.minDrawn = Mathf.Min(sample.minDrawn, sample.drawn);
            sample.maxDrawn = Mathf.Max(sample.maxDrawn, sample.drawn);
            sample.tiles = world.LoadedTiles;
            sample.minTiles = Mathf.Min(sample.minTiles, sample.tiles);
            sample.peakTiles = Mathf.Max(sample.peakTiles, sample.tiles);
            if (!sample.Record(config.duration)) return;
            sample.outcome = Session?.Result.ToString() ?? "Map";
            sample.stateHash = Session?.StateHash() ?? 0;
            sample.setupMs = setupMs;
            sample.firstDrawMs = firstDrawMs;
            var nav = Session?.nav;
            sample.queries = nav?.TotalPathQueryCount ?? 0;
            sample.builds = nav?.TopologyGraphBuildCount ?? 0;
            sample.pathMs = nav?.TotalPathQueryMilliseconds ?? 0;
            sample.bakeMs = nav?.TotalGraphBuildMilliseconds ?? 0;
            LastSample = sample;
            finished = true;
            sample.Export();
        }

        private void OnDestroy()
        {
            ClearRun();
            if (mobileStress && world) Application.targetFrameRate = previousFrameRate;
            if (city) city.HideCityControls = false;
            if (controls) controls.Battle = null;
            if (!world || !view || !gameObject.scene.isLoaded) return;
            world.MinimumSize = originalMinimum;
            if (mobileStress) world.FixedPreloadMargin = false;
            world.FlyTo(originalFocus, originalSize);
        }
    }
}

