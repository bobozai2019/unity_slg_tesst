"""Summarize measured desktop runs. Keep short screens separate from repeated confirmations."""
from argparse import ArgumentParser
from collections import defaultdict
from pathlib import Path
import json


def workload_issue(row):
    """Check the workload independently of foreground status and frame times."""
    sample = row["sample"]
    if sample.get("outcome") in ("Timeout", "Stalled"):
        return "中止"
    if sample["mode"] != "Full" or not sample["holdStrength"]:
        return None
    if sample["outcome"] != "Running":
        return "提前结束"
    if sample["route"] == "Contact" and sample["attacking"] != sample["squads"]:
        return "交战不足"
    if sample["route"] == "March":
        # The first 1.6-unit leg takes 16 ticks. Even with no queue, each
        # subsequent 3.2-unit leg takes 32 ticks. At most two orders per tick.
        # Exceeding the warm-up maximum proves repeat orders during sampling.
        ticks = int(row["config"]["warmup"] * 20) + 2
        max_before = min(2 * ticks, sample["squads"] * (1 + max(0, 1 + (ticks - 16) // 32)))
        if sample["minMoving"] <= 0 and sample["queries"] <= max_before:
            return "行军证据不足"
    if sample["route"] == "Pan" and (sample["minTiles"] != 0 or sample["peakTiles"] <= 0
                                     or sample["minDrawn"] != 0 or sample["maxDrawn"] <= 0):
        return "跨区证据不足"
    return None


def classify(row):
    if not row.get("valid") or not row.get("foreground"):
        return "无效"
    issue = workload_issue(row)
    if issue:
        return issue
    return "通过" if row["timingPass"] else "超时帧"


def main():
    p = ArgumentParser()
    p.add_argument("files", nargs="+", type=Path)
    p.add_argument("--output", type=Path)
    args = p.parse_args()
    rows = [json.loads(line) for file in args.files for line in file.read_text(encoding="utf8").splitlines()]
    report = ["# 桌面 WebGL 前台采样", "",
              "按采样顺序列出。短测仅筛选档位，正式复核要求同一设备、构建与配置至少两轮 15 秒预热、60 秒采样。时间列按毫秒计。GL 为全场景提交中位数。", "",
              "|序号|负载|路线|兵力|显示|实画范围|帧数|FPS|P95|P99|最长|>50 / >100|GL 调用 / 三角|GC 次数|堆峰值 MiB|状态|",
              "|---|---|---|---:|---|---|---:|---:|---:|---:|---:|---|---|---:|---:|---|"]
    groups = defaultdict(list)
    for index, row in enumerate(rows, 1):
        sample = row.get("sample", {})
        cfg = row["config"]
        status = classify(row)
        if not sample or not row.get("gl"):
            report.append(f"|{index}|缺数据|—|—|—|—|—|—|—|—|—|—|—|—|—|无效|")
            continue
        gl = row["gl"]
        display = "分级" if cfg["lod"] else "全员"
        if not cfg["holdStrength"]:
            display += "减员"
        report.append(f"|{index}|{sample['mode']}|{sample['route']}|{row['target']}|{display}|"
                      f"{sample['minDrawn']}–{sample['maxDrawn']}|{sample['frames']}|{sample['fps']:.1f}|"
                      f"{sample['p95']:.1f}|{sample['p99']:.1f}|{sample['maxMs']:.1f}|"
                      f"{sample['over50']} / {sample['over100']}|{gl['calls']['median']:.0f} / {gl['triangles']['median']:.0f}|"
                      f"{sample['collections']}|{sample.get('peakHeapMiB',0):.1f}|{status}|")
        if (cfg["warmup"] >= 15 and cfg["duration"] >= 60 and cfg["holdStrength"] and not cfg["lod"]
                and cfg["load"] == 3 and status in ("通过", "超时帧")):
            groups[(sample["build"], sample["device"], sample["graphics"], sample["route"], cfg["size"],
                    row["target"])].append((index,status))
    report.extend(["", "## 负载核对", "",
                   "模拟与绘制为采样窗口内平均每帧 CPU 毫秒，查询与烘焙为整局累计。首绘表示第一次提交士兵，负数表示未提交。堆内存不包含 GPU。", "",
                   "|序号|模拟 / 绘制|初始化 / 首绘|查询数 / 烘焙数|查询 / 烘焙 ms|行军最少队数|图块范围|焦点检查次数|",
                   "|---|---|---|---|---|---|---|---|"])
    for index, row in enumerate(rows, 1):
        s = row.get("sample")
        if not s or not s.get("frames") or "setupMs" not in s:
            continue
        frames = s["frames"]
        report.append(f"|{index}|{s['simulationMs']/frames:.3f} / {s['presentationMs']/frames:.3f}|"
                      f"{s['setupMs']:.1f} / {s['firstDrawMs']:.1f}|{s['queries']} / {s['builds']}|"
                      f"{s['pathMs']:.1f} / {s['bakeMs']:.1f}|{s['minMoving']}|"
                      f"{s['minTiles']}–{s['peakTiles']}|{row.get('focus',{}).get('checks',0)}|")
    report.extend(["", "## 交战与托管堆", "",
                   "攻击队数为末帧与峰值。堆首尾为采样边界，未强制回收。GL 首实例从导航开始计时，未记录时留空。", "",
                   "|序号|攻击队数 末 / 峰|堆开始 / 结束 MiB|分配字节|最高积压 ms|GL 首实例 ms|",
                   "|---|---|---|---|---|---|"])
    for index, row in enumerate(rows, 1):
        s = row.get("sample")
        if not s:
            continue
        alloc = s.get("allocatedBytes", -1)
        first = row.get("gl", {}).get("firstQuadMs")
        report.append(f"|{index}|{s.get('attacking', 0)} / {s.get('maxAttacking', 0)}|"
                      f"{s['heapStart']/1048576:.2f} / {s['heapEnd']/1048576:.2f}|"
                      f"{alloc if alloc >= 0 else '未采集'}|{1000*s.get('maxLag', 0):.2f}|"
                      f"{round(first, 1) if first is not None else '—'}|")
    report.extend(["", "## 正式复核", ""])
    for key, runs in sorted(groups.items()):
        result = "缺复测" if len(runs) < 2 else "通过" if all(s == "通过" for _, s in runs) else "未通过"
        report.append(f"- {key[3]}，半视高 {key[4]}，{key[5]} 人，样本 {', '.join(str(i) for i,_ in runs)}，{result}。")
    if not groups:
        report.append("暂无符合时长及焦点要求的完整负载复核。")
    for index, row in enumerate(rows, 1):
        if row["errors"]:
            report.append(f"- 第 {index} 轮异常为 {', '.join(row['errors'])}")
    text = "\n".join(report) + "\n"
    if args.output:
        args.output.write_text(text,encoding="utf8")
    else:
        print(text)


if __name__ == "__main__":
    main()
