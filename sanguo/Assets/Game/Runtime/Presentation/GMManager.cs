#if UNITY_EDITOR || SANGUO_GM
using System;
using System.Linq;
using System.Collections.Generic;
using Sanguo.Streaming;
using Sanguo.Simulation;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Sanguo.Presentation
{
    [DefaultExecutionOrder(500), DisallowMultipleComponent]
    public sealed partial class GMManager : MonoBehaviour
    {
        public const string ConfigPath = "Assets/Game/Content/Definitions/GM/GMConfig.json";
        public TextAsset configTable;
        public bool sandbox;
        public static GMManager Instance { get; private set; }
        public List<GMItem> Items { get; private set; } = new();
        public string Status { get; set; } = "仅供内部调试";
        public int Revision { get; private set; }
        public bool Dirty => changes.Count > 0;
        public bool Suppressed => !isActiveAndEnabled || Items.Count == 0 || (gmInput && gmInput.Battle && gmInput.Battle.hidePanel);
        public string ContextName => gmRun ? (gmRun.Error ?? (gmRun.Paused ? "战斗 · 暂停" : "本地战斗")) :
            (sandbox ? "隔离档 · " : "") + (gmCity && gmCity.Inside ? "城内" : "主图");

        private readonly Dictionary<string, object> changes = new();
        private readonly List<GMRegistry> registries = new();
        private readonly HashSet<string> overlays = new();
        private GMRegistry batchOwner, battleBindings;
        private AutumnFoothillsCamera gmInput;
        private LocalBattleBootstrap gmRun;
        private PlayerCity gmCity;
        private WorldTroops gmField;
        private BiomeWorldStreaming gmWorld;
        private LocalBattleSession observed;
        private int runVersion;

#if UNITY_EDITOR
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Install()
        {
            SceneManager.sceneLoaded -= Attach;
            SceneManager.sceneLoaded += Attach;
        }

        private static void Attach(Scene scene, LoadSceneMode mode)
        {
            if (scene.path != "Assets/Game/Scenes/FourBiomesWorld.unity") return;
            foreach (var root in scene.GetRootGameObjects())
            {
                var camera = root.GetComponentInChildren<AutumnFoothillsCamera>();
                if (camera && !camera.GetComponent<GMManager>()) camera.gameObject.AddComponent<GMManager>();
            }
        }
#endif
        private void Awake()
        {
            gmInput = GetComponent<AutumnFoothillsCamera>();
            gmWorld = GetComponent<BiomeWorldStreaming>();
            gmCity = GetComponent<PlayerCity>();
            gmField = GetComponent<WorldTroops>();
#if UNITY_EDITOR
            if (!configTable) configTable = UnityEditor.AssetDatabase.LoadAssetAtPath<TextAsset>(ConfigPath);
            sandbox = UnityEditor.SessionState.GetBool("Sanguo.GM.Sandbox", false);
#endif
            if (!gmInput || !gmWorld || !gmCity || !gmField) { enabled = false; return; }
            try
            {
                Items = GMConfig.Parse(configTable.text);
                InstallWorldModules();
                Instance = this;
                foreach (var item in Items)
                    if (item.error != null) Debug.LogWarning(item.key + " " + item.error);
            }
            catch (Exception ex)
            {
                enabled = false;
                Debug.LogWarning("GM 加载失败 " + ex.Message);
            }
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            foreach (var r in registries) r.Dispose();
        }

        public GMRegistry Register(string module)
        {
            if (string.IsNullOrWhiteSpace(module) || module.Contains(".")) throw new ArgumentException("无效模块标识");
            registries.RemoveAll(existing => existing.disposed);
            var r = new GMRegistry(module);
            registries.Add(r);
            return r;
        }

        private void Update()
        {
            if (Suppressed) return;
            SyncTarget();
            if (Open) MeasureFPS();
            else if (gmFrames != 0) { gmElapsed = 0; gmFrames = 0; }
        }

        private void SyncTarget()
        {
            var run = gmInput.Battle;
            var session = run ? run.Session : gmField.Session;
            int version = run ? run.RunVersion : 0;
            if (ReferenceEquals(gmRun, run) && ReferenceEquals(session, observed) && version == runVersion)
            {
                if (Dirty && batchOwner.disposed) { Discard(); Revision++; }
                return;
            }
            Revision++;
            if (Dirty) { Discard(); Status = "战局已变化，原修改已取消"; }
            observed = session;
            runVersion = version;
            gmRun = run;
            battleBindings?.Dispose();
            registries.RemoveAll(r => r.disposed);
            if (gmRun) InstallBattleModule();
        }

        private GMRegistry.Binding Find(GMItem item)
        {
            GMRegistry.Binding found = null;
            foreach (var registry in registries)
            {
                if (!registry.bindings.TryGetValue(item.key, out var b)) continue;
                if (found != null || b == null) return null;
                found = b;
            }
            return found;
        }

        public string Reason(GMItem item)
        {
            if (Suppressed || !Items.Contains(item)) return "不可用";
            SyncTarget();
            if (item.error != null) return item.error;
            if (item.scope == "LocalBattle" && !gmRun) return "仅限本地战斗";
            if (item.scope == "City" && (gmRun || !gmCity.Inside || !gmCity.CanDeploy)) return "请进入主城";
            if (item.scope == "World" && (gmRun || gmCity.Inside || !gmCity.CanDeploy)) return "请返回主图";
            var b = Find(item);
            if (b == null) return "未注册或重复注册";
            if (b.kind != item.kind || b.valueType != item.valueType || b.staged != (item.applyMode == "Restart") ||
                (b.staged && b.owner.commit == null)) return "注册与配置不符";
            try { return b.check?.Invoke(); }
            catch (Exception e) { return e.Message; }
        }

        public string Read(GMItem item)
        {
            try
            {
                var b = Find(item);
                return b?.get?.Invoke() ?? item.defaultValue ?? "";
            }
            catch { return "—"; }
        }

        public string Pending(GMItem i) => changes.TryGetValue(i.key, out var v) ? GMRegistry.Format(v) : null;

        public bool Execute(GMItem item, string value)
        {
            try
            {
                string reason = Reason(item);
                if (reason != null) throw new InvalidOperationException(reason);
                var b = Find(item);
                var v = GMRegistry.ConvertInput(item, value);
                if (b.staged)
                {
                    if (Dirty && batchOwner != b.owner) throw new InvalidOperationException("请先处理其他系统的修改");
                    batchOwner = b.owner;
                    if (Read(item) == GMRegistry.Format(v)) changes.Remove(item.key);
                    else changes[item.key] = v;
                    Status = Dirty ? $"待应用 {changes.Count} 项，重开将清空采样" : "无待应用修改";
                    b.owner.stagedChanged?.Invoke(item.id);
                }
                else
                {
                    if (b.set == null) throw new InvalidOperationException("只读项");
                    Status = item.name + " · 已执行";
                    b.set(v);
                }
                return true;
            }
            catch (Exception ex) { Status = ex.Message; return false; }
        }

        public bool Apply()
        {
            SyncTarget();
            if (!Dirty || Suppressed) return false;
            try
            {
                var data = new Dictionary<string, object>();
                foreach (var item in Items.Where(i => changes.ContainsKey(i.key)))
                {
                    var reason = Reason(item);
                    if (reason != null || Find(item).owner != batchOwner)
                        throw new InvalidOperationException(reason ?? "目标已变化");
                    data.Add(item.id, changes[item.key]);
                }
                batchOwner.commit(data);
                Discard();
                SyncTarget();
                Status = "已应用并重开，采样已重置";
                return true;
            }
            catch (Exception ex) { SyncTarget(); Status = ex.Message; return false; }
        }

        public void Discard()
        {
            changes.Clear();
            batchOwner = null;
            Status = "已放弃待应用修改";
        }
    }
}
#endif
