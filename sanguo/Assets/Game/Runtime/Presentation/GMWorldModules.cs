#if UNITY_EDITOR || SANGUO_GM
using System;
using System.Collections.Generic;
using Sanguo.Data;
using Sanguo.Streaming;
using UnityEngine;

namespace Sanguo.Presentation
{
    internal sealed class GMMemoryStorage : ICityStorage
    {
        private readonly Dictionary<string, string> values = new();
        public bool HasKey(string key) => values.ContainsKey(key);
        public string GetString(string key) => values.TryGetValue(key, out var v) ? v : "";
        public void SetString(string key, string value) => values[key] = value;
        public void Save() { }
    }

    public sealed partial class PlayerCity
    {
        internal int GMLevel => home?.State?.layout.level ?? 0;
        internal bool IsSandbox => home?.IsSandbox == true;
    }

    public sealed partial class GMManager
    {
        private int gmFrames, gmFps;
        private float gmElapsed;

        private void MeasureFPS()
        {
            gmElapsed += Time.unscaledDeltaTime;
            gmFrames++;
            if (gmElapsed < .5f) return;
            gmFps = Mathf.RoundToInt(gmFrames / gmElapsed);
            gmElapsed = 0;
            gmFrames = 0;
        }

        public bool Overlay(string key) => !Suppressed && overlays.Contains(key);
        private void BindOverlay(GMRegistry r, string module, string id, Func<string> check = null)
        {
            var key = module + "." + id;
            r.Setting(id, () => overlays.Contains(key), value =>
            {
                if (value) overlays.Add(key);
                else overlays.Remove(key);
            }, check);
        }

        private string CanMoveCamera() => gmCity.Editing ? "请先结束城建编辑" : null;
        private string CanDrawUnits() => (gmRun ? gmRun.Session?.nav : gmField.Session?.nav) == null ||
            (!gmRun && gmCity.Inside) ? "当前无可见导航" : null;

        private void InstallWorldModules()
        {
            var map = Register("map");
            map.Command<Vector2>("locate", Locate, CanMoveCamera);
            map.ReadOnly("focus", () => XZ(gmWorld.Focus));
            map.Command("home", gmCity.ReturnHome, CanMoveCamera);
            map.Setting("zoom", () => GetComponent<Camera>().orthographicSize,
                size => gmWorld.FlyTo(gmWorld.Focus, size), CanMoveCamera);
            BindOverlay(map, "map", "grid");
            BindOverlay(map, "map", "tiles");

            var city = Register("city");
            city.ReadOnly("site", () => XZ(gmCity.Position));
            city.ReadOnly("level", () => gmCity.GMLevel);
            city.Setting("upgrade", () => gmCity.GMLevel, Upgrade,
                () => !gmCity.IsSandbox ? "仅隔离档可修改" : CanMoveCamera());
            BindOverlay(city, "city", "hex");
            BindOverlay(city, "city", "footprint");

            var troop = Register("troop");
            troop.ReadOnly("first", () => SquadDetails(0));
            troop.ReadOnly("second", () => SquadDetails(1));
            troop.Command<string>("find", s =>
            {
                if (s != "1" && s != "2") throw new ArgumentException("请输入 1 或 2");
                var u = gmField.Session.units[s == "1" ? 0 : 1];
                if (u.count == 0) throw new InvalidOperationException("该队已阵亡");
                gmWorld.FlyTo(gmField.WorldPoint(u.position), 18);
            }, () => CanMoveCamera() ?? CanDrawUnits());
            troop.Command<int>("refill", number =>
            {
                if (!gmField.Session.RefillPlayer(number - 1))
                    throw new InvalidOperationException("仅能补充交战结束前未满编的存活队伍");
            }, CanDrawUnits);
            BindOverlay(troop, "troop", "agent", CanDrawUnits);
            BindOverlay(troop, "troop", "path", CanDrawUnits);

            var nav = Register("nav");
            BindOverlay(nav, "nav", "mesh", CanDrawUnits);
            BindOverlay(nav, "nav", "links", CanDrawUnits);
            var perf = Register("performance");
            perf.ReadOnly("fps", () => gmFps);
            perf.ReadOnly("tiles", () => gmWorld.LoadedTiles);
            perf.ReadOnly("requests", () => gmWorld.Requests);
            perf.ReadOnly("drawn", () => gmRun ? gmRun.Troops?.Drawn ?? 0 : gmCity.Inside ? 0 : gmField.DrawnSoldiers);
        }

        private static string XZ(Vector3 point) => $"{point.x:0.#}, {point.z:0.#}";

        private string SquadDetails(int n)
        {
            if (gmField.Session == null) return "—";
            var unit = gmField.Session.units[n];
            return $"{XZ(gmField.WorldPoint(unit.position))} · {unit.count} 人";
        }

        private void Locate(Vector2 xz)
        {
            if (xz.x < FourBiomesGrid.Left || xz.x >= FourBiomesGrid.Left + FourBiomesGrid.Width ||
                xz.y < FourBiomesGrid.Bottom || xz.y >= FourBiomesGrid.Bottom + FourBiomesGrid.Height)
                throw new ArgumentException("超出地图范围");
            var arena = gmCity.FrontierArena;
            var point = arena.World(xz.x - arena.OriginX, xz.y - arena.OriginZ);
            gmWorld.FlyTo(point, 28, BiomeWorldStreaming.FocusTarget.Empty);
        }

        private void Upgrade(int target)
        {
            if (!gmCity.IsSandbox || target <= gmCity.GMLevel || target > 3)
                throw new InvalidOperationException("仅支持升级至更高等级");
            while (gmCity.GMLevel < target)
            {
                int old = gmCity.GMLevel;
                if (!gmCity.PreviewUpgrade(false)) throw new InvalidOperationException("无法升级");
                gmCity.Confirm();
                if (gmCity.GMLevel != old + 1) throw new InvalidOperationException("升级失败，请检查布局");
            }
        }
    }
}
#endif
