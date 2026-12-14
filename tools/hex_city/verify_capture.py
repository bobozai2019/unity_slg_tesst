"""Validate editor capture evidence. Report slow frames without excluding them."""
import argparse
import csv
import json
import math
from pathlib import Path


def require(condition, reason):
    if not condition:
        raise ValueError(reason)


def summarize(samples):
    values = sorted(samples)
    require(values and all(math.isfinite(v) and v > 0 for v in values), "invalid frame intervals")
    return dict(n=len(values), p95_ms=values[math.ceil(len(values)*.95)-1],
                p99_ms=values[math.ceil(len(values)*.99)-1], max_ms=values[-1],
                over50=sum(v > 50 for v in values), over100=sum(v > 100 for v in values))


def pointer_summary(path):
    with path.open(encoding="utf-8-sig", newline="") as stream:
        samples = list(csv.DictReader(stream))
    require([int(r["index"]) for r in samples] == list(range(3600)), "incomplete replay")
    require(all(abs(float(r["scheduled"])-i/60)<.00001 for i,r in enumerate(samples)), "60 Hz timeline")
    result = {}
    for group, label in enumerate(("static","fine","sweep","moving","block","pending")):
        rows = samples[group*600:(group+1)*600]
        shown = [r for r in rows if r["status"] in ("reuse","processed")]
        require(shown and shown[-1] is rows[-1], "lost release")
        require(all(r["status"] in ("reuse","processed","merged") for r in rows), "untracked event")
        require(all(not int(r["queries"]) for r in rows if r["status"]=="reuse" or group==0), "duplicate planning")
        require((rows[-1]["accepted"]=="True") == (group!=5), "bad release")
        require(0<float(rows[-1]["releaseMs"])<=100, "release timeout")
        times = [group*10]+[float(r["visible"]) for r in shown]
        gap = 1000*max(b-a for a,b in zip(times,times[1:]))
        latency = summarize((float(r["visible"])-float(r["scheduled"]))*1000 for r in shown)
        require(gap<=150 and latency["p95_ms"]<=100 and latency["p99_ms"]<=150, "refresh timeout")
        result[label] = dict(merged=600-len(shown), reuse=sum(r["status"]=="reuse" for r in shown),
            queries=sum(int(r["queries"]) for r in shown), attempts=sum(int(r["attempts"]) for r in shown),
            release_ms=float(rows[-1]["releaseMs"]), refresh_gap_ms=gap, latency=latency)
    require(result["moving"]["attempts"]>0, "missing attack")
    return result


def field_summary(path, fighting):
    with path.open(encoding="utf-8-sig", newline="") as stream:
        samples = [r for r in csv.DictReader(stream) if int(r["start"])>=0]
    require(samples and int(samples[0]["alive"])==162, "initial strength")
    first=int(samples[0]["start"])
    steps=[int(b["tick"])-int(a["tick"]) for a,b in zip(samples,samples[1:])]
    require(min(steps)>=0 and not any(min(steps[k:k+3])>=2 for k in range(len(steps)-2)), "simulation catch-up")
    require(all(int(r["drawn"])<=int(r["visible"])<=int(r["alive"]) for r in samples), "drawing count")
    active=[r for r in samples if r["outcome"]=="Running"]
    at_end=[r for r in samples if r["outcome"]!="Running"]
    require(len(active)>0 and int(active[-1]["tick"])-first>=1, "no activity")
    require(abs(int(active[-1]["tick"])-int(active[0]["tick"])-20*(float(active[-1]["seconds"])-float(active[0]["seconds"])))<=1, "step loss")
    first_hit=next((int(r["tick"])-first for r in samples if int(r["casualties"])>0),None)
    death=next((int(r["tick"])-first for r in samples if int(r["corpses"])>0),None)
    if fighting:
        require(first_hit==20 and death is not None and max(int(r["attacking"]) for r in samples)>0, "missing casualties")
    else:
        require(not first_hit and {"frontier:wall-2","frontier:south:passage"}<={r["region0"] for r in samples} and
                {"ridge:north","ridge:south"}<={r["region1"] for r in samples}, "incomplete motion")
    groups={}
    for r in active:
        count=int(r["alive"])
        band=(count//36)*36
        groups.setdefault(str(band),[]).append(float(r["ms"]))
    return dict(steps=int(samples[-1]["tick"])-first, first_hit=first_hit, first_death=death,
        active=summarize(float(r["ms"]) for r in active),
        damage=summarize(float(r["ms"]) for r in samples if int(r["casualties"])) if fighting else None,
        engaged=summarize(float(r["ms"]) for r in samples if int(r["attacking"])) if fighting else None,
        terminal_ms=float(at_end[0]["ms"]) if at_end else None,
        cleanup=summarize(float(r["ms"]) for r in at_end[1:]) if len(at_end)>1 else None,
        strengths={key:summarize(values) for key,values in groups.items()},
        peaks={k:max(int(r[k]) for r in samples) for k in ("moving","attacking","visible","drawn","flags","corpses","casualties")},
        deltas={k:int(samples[-1][k])-int(samples[0][k]) for k in ("pairs","filtered","sweeps","replans","stepTicks","queries","bakes")})


def verify(path):
    with path.open(encoding="utf-8-sig", newline="") as stream:
        rows = list(csv.DictReader(stream))
    require(rows and all(row["focused"] == "True" for row in rows), "empty or interrupted focus")
    intervals = [float(row["ms"]) for row in rows]
    all_frames = summarize(intervals)
    if path.name == "timing.csv":
        require([int(r["frame"]) for r in rows] == list(range(497)), "wrong lens sequence")
        require(all(math.isfinite(float(r["dxf"])) for r in rows), "invalid lens input")
        return dict(trace=all_frames)
    require(path.name == "frames.csv", "unknown input")
    times = [float(r["seconds"]) for r in rows]
    require(times[-1] >= 75, "incomplete 15 + 60 second trace")
    for t, previous, ms in zip(times, [0.0]+times, intervals):
        require(abs((t-previous)*1000-ms) < .01, "missing or non-monotonic frame")
    steady = [row for row in rows if float(row["seconds"]) >= 15]
    require(int(steady[-1]["tick"]) > int(steady[0]["tick"]), "simulation did not advance")
    diagnostic = "frameGcBytes" in rows[0] and int(rows[0]["frameGcBytes"]) >= 0
    if diagnostic:
        require(all(int(r["frameGcBytes"]) >= 0 for r in rows), "invalid allocation counter")
        require(all(int(r["residentEvery60"]) > 0 for r in rows), "invalid working set")
    meta = path.with_name("environment.txt").read_text(encoding="utf-8-sig")
    route = path.with_name("test.txt").read_text(encoding="utf-8-sig").split(".")[-1]
    # LandscapePerformance wraps the existing Tour and MemoryTour fixtures twice.
    if route in ("LandscapePerfTourA", "LandscapePerfTourB"):
        require(not diagnostic, "unexpected allocation diagnostic")
        route = "Tour"
    elif route in ("LandscapePerfMemoryA", "LandscapePerfMemoryB"):
        require(diagnostic, "missing allocation counter")
        route = "MemoryTour"
    if diagnostic:
        require(route.startswith("Memory"), "unlabeled diagnostic")
        route = route[6:]
    require(route in ("Lens", "Drag", "Tour", "CameraOnly", "Manage", "PointerReplay", "FieldMotion", "Attrition"), "unknown route")
    require("screen=540x960 " in meta and "strengths=36,36,18,18,18,18,18 " in meta,
            "unexpected viewport or initial strengths")
    queries = int(steady[-1]["queries"]) - int(steady[0]["queries"])
    if route == "Drag":
        require(queries > 0 and any(r["dragging"] == "True" for r in steady), "missing drag")
    if route == "Lens":
        sizes = [float(r["size"]) for r in steady]
        require(max(sizes) > 2 * min(sizes), "missing lens transition")
    if route == "Tour":
        require(any(int(r["visibleByAnchor"]) == 0 and int(r["tiles"]) > 0 for r in steady),
                "missing empty landscape")
    if route in ("Manage", "CameraOnly"):
        with path.with_name("events.csv").open(encoding="utf-8-sig", newline="") as stream:
            events = [e for e in csv.DictReader(stream) if int(e["cycle"]) > 0]
        expected = [(i, action) for i in range(1, 21)
                    for action in (["opened"] +
                                   (["preview", "cancel" if i == 15 else "confirm"]
                                    if route == "Manage" and i in (2, 5, 10, 15) else []) +
                                   ["closed"])]
        require([(int(e["cycle"]), e["event"]) for e in events] == expected, "missing event")
        require(len({e["children"] for e in events}) == 1, "model count changed")
        require(all(int(e["deployDelta"]) == int(e["revisionDelta"]) == 0 and
                    (float(e["mask"]) > 0) == (e["event"] != "closed") for e in events),
                "navigation or visibility changed")
        ticks = [int(r["tick"]) for r in steady]
        steps = [b-a for a, b in zip(ticks, ticks[1:])]
        elapsed = times[-1] - float(steady[0]["seconds"])
        require(min(steps) >= 0 and abs(ticks[-1]-ticks[0]-20*elapsed) <= 1, "lost simulation time")
        require(not any(min(steps[i:i+3]) >= 2 for i in range(len(steps)-2)), "repeated catch-up")
    return dict(route=route, seconds=times[-1], all_frames=all_frames,
                field=field_summary(path.with_name("field.csv"),route=="Attrition") if route in ("FieldMotion","Attrition") else None,
                pointer=pointer_summary(path.with_name("pointer.csv")) if route=="PointerReplay" else None,
                steady=summarize(float(r["ms"]) for r in steady), queries=queries,
                diagnostic=diagnostic,
                frame_gc_bytes=sum(int(r["frameGcBytes"]) for r in steady) if diagnostic else None,
                sampled_peaks={k: max(int(r[k]) for r in steady)
                               for k in ("heap", "residentEvery60", "tiles", "unityAllocatedEvery60")
                               if k in rows[0] and any(int(r[k]) > 0 for r in steady)})


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("files", nargs="+", type=Path)
    failed = False
    for file in parser.parse_args().files:
        try:
            result = verify(file)
        except (OSError, ValueError, KeyError, csv.Error) as error:
            failed = True
            result = dict(error=str(error))
        print(json.dumps(dict(file=str(file), **result), ensure_ascii=False))
    raise SystemExit(int(failed))
