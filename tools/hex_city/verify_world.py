"""Verify Unity foreground crossing and capacity traces. Accept crossing.csv or pressure.csv."""
import argparse
import csv
import json
import math
from pathlib import Path


def require(ok, message):
    if not ok:
        raise ValueError(message)


def distribution(rows):
    values = sorted(float(r["ms"]) for r in rows)
    require(values and values[0] > 0, "empty or invalid intervals")
    return dict(n=len(values), p95=values[math.ceil(len(values)*.95)-1],
                p99=values[math.ceil(len(values)*.99)-1], longest=values[-1],
                over50=sum(x > 50 for x in values), over100=sum(x > 100 for x in values))


def check(path):
    with path.open(encoding="utf-8-sig", newline="") as stream:
        samples = list(csv.DictReader(stream))
    last = 0
    for row in samples:
        t = float(row["time"])
        require(t > last and abs(1000*(t-last)-float(row["ms"])) < .01, "frame gap")
        last = t
    rows = [row for row in samples if float(row["time"]) >= 15]
    require(last >= 75 and rows, "short capture")
    diagnostic = "background" in path.parent.name
    require(diagnostic or all(r["focus"] == "1" for r in rows), "lost foreground")
    summary = distribution(rows)
    summary["resident"] = max(int(r["resident"]) for r in rows)
    summary["allocated"] = max(int(r["allocated"]) for r in rows)
    summary["budget"] = (not diagnostic and summary["p95"] <= 33.3 and summary["p99"] <= 50
                         and not summary["over100"] and summary["resident"] <= 2**31)
    if path.name == "crossing.csv":
        detour = "detour" in path.parent.name
        march = "march" in path.parent.name or detour
        long = "long" in path.parent.name
        require(all(int(r["failures"]) == 0 for r in rows), "load failure")
        summary["peak"] = {k:max(int(r[k]) for r in rows) for k in
                           ("requests", "prepared", "leases", "retrying", "nav", "regions", "visible")}
        laps = path.with_name("laps.txt").read_text().splitlines()
        require("requests=0 leases=0 nav=0" in laps[-1], "exit leak")
        if detour:
            issued = [dict(field.split("=", 1) for field in line.split()) for line in laps[:-1]]
            require(len(issued) >= 5 and all(int(mark["target"]) == (341 if i % 2 == 0 else 319)
                                             for i, mark in enumerate(issued)), "detour route incomplete")
            rebuilt = [m for m in issued if int(m["builds"]) > 0 and m["regions"]]
            require(rebuilt and 1 <= summary["peak"]["regions"] <= 2, "no local detour rebuild")
            summary["detour"] = rebuilt[0]
        if long:
            require(len(laps) == 4 and last < 852, "missed circuit or timeout")
            ends = [dict(field.split("=") for field in line.split()) for line in laps[:3]]
            require(len({(r["tiles"],r["nav"],r["leases"]) for r in ends}) == 1, "unstable returns")
            summary["returns"] = ends
            if march:
                require(abs(float(rows[-1]["unitX"])-264) <= .05, "missed return")
        for key in (["x","unitX"] if march else ["x"]):
            events = []
            for i in range(1,len(rows)):
                if (float(rows[i-1][key]) < 330) == (float(rows[i][key]) < 330):
                    continue
                for j in range(i+2,len(rows)):
                    if all(float(rows[k]["ms"]) <= 33.3 for k in range(j-2,j+1)):
                        events.append(round((float(rows[j]["time"])-float(rows[i-1]["time"]))*1000,3))
                        break
                else:
                    raise ValueError(f"{key} crossing at {rows[i]['time']} lacks three recovery frames")
            require(len(events) == 6 if long else len(events) >= 2, "incomplete crossings")
            if detour:
                require(len(events) >= 4, "detour did not complete two trips")
            summary[key+"_recovery"] = events
            summary["budget"] &= max(events) <= 250
    elif path.name == "pressure.csv":
        count = int(path.parent.name.split("-")[-2])
        locked = path.parent.name.endswith("-locked")
        require(int(samples[0]["alive"]) == count*36, "wrong strength")
        summary["final"] = {k:rows[-1][k] for k in
                            ("tick","alive","pairs","filtered","sweeps","replans","stepTicks","outcome","queries","bakes")}
        summary["peak"] = {k:max(float(r[k]) for r in rows) for k in
                           ("moving","attacking","visible","drawn","flags","corpses","casualties","lag")}
        require(summary["peak"]["attacking"] > 0, "no contact")
        require(locked == (int(rows[-1]["alive"]) == count*36), "strength mismatch")
        for key, group in [("engaged",[r for r in rows if int(r["attacking"])]),
                           ("casualties",[r for r in rows if int(r["casualties"])]),
                           ("active",[r for r in rows if r["outcome"] == "Running"]),
                           ("post",[r for r in rows if r["outcome"] != "Running"])]:
            if group:
                summary[key] = distribution(group)
    else:
        raise ValueError("unrecognized trace")
    return summary


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("paths", type=Path, nargs="+")
    args = parser.parse_args()
    for path in args.paths:
        print(json.dumps(dict(path=str(path), **check(path))))

