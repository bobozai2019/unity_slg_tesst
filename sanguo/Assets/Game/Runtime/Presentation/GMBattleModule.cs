#if UNITY_EDITOR || SANGUO_GM
using System;
using System.Collections.Generic;
using Sanguo.Data;
using UnityEngine;
using Load = Sanguo.Data.LocalBattleConfig.Load;

namespace Sanguo.Presentation
{
    public sealed partial class GMManager
    {
        private Load TargetLoad => changes.TryGetValue("battle.load", out var v) ? (Load)(int)v : gmRun.config.load;
        private string CheckCount() => TargetLoad == Load.Map ? "地图模式没有队伍" : null;
        private string CheckHold()
        {
            if (gmRun.config.route == LocalBattleConfig.Route.March) return "当前路线不交战";
            return TargetLoad is Load.Full or Load.Sim ? null : "当前模式不结算伤亡";
        }

        private void InstallBattleModule()
        {
            var r = battleBindings = Register("battle");
            r.Setting("pause", () => gmRun.Paused, value =>
            {
                if (value == gmRun.Paused) { Status = "暂停状态未改变"; return; }
                gmRun.TogglePause();
                Status = "暂停状态已更新，重置采样";
            }, () => gmRun.Error);
            r.Setting("lod", () => gmRun.config.lod, value =>
            {
                if (value == gmRun.config.lod) { Status = "分级状态未改变"; return; }
                gmRun.SetLod(value);
                Status = "远景分级已更新，重置采样";
            }, () => gmRun.Troops == null ? "当前没有部队渲染" : null);
            r.Staged<int>("load", () => Enum.IsDefined(typeof(Load), gmRun.config.load) ?
                ((int)gmRun.config.load).ToString() : "未知模式");
            r.Staged<int>("squadCount", () => gmRun.SquadDisplay, CheckCount);
            r.Staged<bool>("holdStrength", () => GMRegistry.Format(gmRun.config.holdStrength), CheckHold);
            r.Batch(Restart);
            r.stagedChanged = id =>
            {
                if (id != "load") return;
                bool dropCount = CheckCount() != null && changes.Remove("battle.squadCount");
                bool dropHold = CheckHold() != null && changes.Remove("battle.holdStrength");
                if (dropCount || dropHold)
                    Status = "已撤销不适用的" + (dropCount ? "队数" : "") +
                        (dropCount && dropHold ? "和" : "") + (dropHold ? "锁兵力" : "") + "修改";
            };
            r.Command("restart", () => Restart(new Dictionary<string, object>()),
                () => Dirty ? "请先应用或放弃修改" : null);
            r.Command("exit", () => { Open = false; Destroy(gmRun); },
                () => Dirty ? "请先应用或放弃修改" : null);
        }

        private void Restart(Dictionary<string, object> edits)
        {
            var candidate = JsonUtility.FromJson<LocalBattleConfig>(JsonUtility.ToJson(gmRun.config));
            if (edits.TryGetValue("load", out var mode)) candidate.load = (Load)(int)mode;
            if (edits.TryGetValue("squadCount", out var count)) gmRun.SelectTier(candidate, (int)count);
            if (edits.TryGetValue("holdStrength", out var flag)) candidate.holdStrength = (bool)flag;
            if (candidate.duration <= 0 || candidate.warmup < 0 || !Enum.IsDefined(typeof(Load), candidate.load))
                throw new ArgumentException("无效配置，请检查负载和时长");
            if (candidate.load != Load.Map)
            {
                if (candidate.redSquads is < 1 or > 50 || candidate.blueSquads is < 1 or > 50)
                    throw new ArgumentException("双方各需 1 至 50 队");
                if (!gmRun.arenaFile || JsonUtility.FromJson<LocalBattleArena>(gmRun.arenaFile.text)?.hash != gmRun.expectedTerrain)
                    throw new InvalidOperationException("战区数据过期");
                if (Mathf.Abs(gmCity.Position.x - candidate.Center.x) < 44 &&
                    Mathf.Abs(gmCity.Position.z - candidate.Center.z) < 44)
                    throw new InvalidOperationException("主城占用出生区");
                if (candidate.load != Load.Sim && (!gmRun.atlas || !gmRun.frames || !gmRun.shader || !gmRun.shader.isSupported))
                    throw new InvalidOperationException("缺少显示资源");
            }
            bool pause = gmRun.Paused;
            gmRun.config = candidate;
            gmRun.StartRun();
            if (gmRun.Error != null) throw new InvalidOperationException(gmRun.Error + "，请重试或退出");
            if (pause) gmRun.TogglePause();
        }
    }
}
#endif
