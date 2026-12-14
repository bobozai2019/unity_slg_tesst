"""Repeat candidate and adjacent loads using the same executable and front-window gate."""
from pathlib import Path
import argparse
import json
import subprocess
import sys
from datetime import datetime
from report_capacity import classify

TOOLS = Path(__file__).resolve().parent


def repair_focus(file, build, dest):
    """Retry only focus losses. Preserve valid slow runs and all original evidence."""
    rows = [json.loads(line) for line in file.read_text(encoding="utf8").splitlines()]
    for attempt in range(1, 4):
        missing = [i for i, row in enumerate(rows) if row["errors"] == ["Foreground not verified"]]
        if not missing:
            break
        dest.mkdir(parents=True, exist_ok=True)
        folder = dest / f"retry-{attempt}"
        specs = [rows[i]["config"] for i in missing]
        result = subprocess.run([sys.executable, "-B", str(TOOLS / "measure_capacity.py"),
                                 "--build", str(build), "--cases", "-", "--output", str(folder)],
                                input=json.dumps(specs), text=True)
        retry = folder / "summary.jsonl"
        if not retry.exists():
            result.check_returncode()
        replacements = [json.loads(line) for line in retry.read_text(encoding="utf8").splitlines()]
        if len(replacements) != len(missing):
            raise RuntimeError("Incomplete retry")
        for i, row in zip(missing, replacements):
            if row["config"] != rows[i]["config"]:
                raise RuntimeError("Retry configuration mismatch")
            row["retrySource"] = dict(file=str(retry), number=row["number"])
            row["number"] = rows[i]["number"]
            rows[i] = row
    if not any("retrySource" in row for row in rows):
        return file
    merged = dest / "summary.jsonl"
    with merged.open("x", encoding="utf8") as stream:
        for row in rows:
            stream.write(json.dumps(row, ensure_ascii=False) + "\n")
    return merged


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--build", type=Path, required=True)
    parser.add_argument("--screen", type=Path, required=True, help="Foreground tiers.json run summary.jsonl")
    parser.add_argument("--output", type=Path, default=Path("artifacts/tests") /
                        datetime.now().strftime("%Y%m%d-%H%M%S-battle-boundary"))
    args = parser.parse_args()
    args.output.mkdir(parents=True, exist_ok=False)
    files = [repair_focus(args.screen, args.build, args.output / "screen")]
    identity = None

    def load(file):
        nonlocal identity
        rows = [json.loads(line) for line in file.read_text(encoding="utf8").splitlines()]
        if not rows:
            raise ValueError("Empty measurement file")
        for r in rows:
            if not r.get("valid") or not r.get("foreground") or r.get("timingPass") is None:
                raise RuntimeError(f"Sample {r['number']} lacks valid foreground evidence in {file}")
            status = classify(r)
            if status not in ("通过", "超时帧"):
                raise RuntimeError(f"Sample {r['number']} invalid workload in {file}: {status}")
            s = r["sample"]
            key = (s["build"], s["device"], s["graphics"], s["mapHash"], s["artHash"])
            identity = identity or key
            if key != identity or Path(r["build"]).resolve() != args.build.resolve():
                raise RuntimeError("Build or device changed")
        return rows

    def run(name, cases):
        folder = args.output / name
        spec = args.output / (name + ".json")
        spec.write_text(json.dumps(cases, indent=2), encoding="utf8")
        run_result = subprocess.run([sys.executable, "-B", str(TOOLS / "measure_capacity.py"), "--build",
                                     str(args.build), "--cases", str(spec), "--output", str(folder)])
        if not (folder / "summary.jsonl").exists():
            run_result.check_returncode()
        files.append(repair_focus(folder / "summary.jsonl", args.build, folder / "focus"))
        result = load(files[-1])
        if len(result) != len(cases):
            raise RuntimeError("Incomplete sampling")
        return result

    screens = {}
    for row in load(files[0]):
        c = row["config"]
        if c["load"] == 3 and not c["lod"] and c["holdStrength"] and c["route"] == 0:
            if c["size"] != 80 or c["redSquads"] != c["blueSquads"]:
                raise RuntimeError("Incompatible fixture")
            screens[c["redSquads"]] = row["timingPass"] and row["sample"]["attacking"] == row["sample"]["squads"]
    if set(screens) != {1, 5, 10, 15, 25, 40, 50}:
        raise RuntimeError("Missing foreground tiers")
    # Find the first gap in the continuously passing range. Keep later anomalies in the report.
    hi = min((n for n in screens if not screens[n]), default=51)
    lo = max((n for n in screens if n < hi), default=0)
    while hi - lo > 1:
        n = (lo + hi) // 2
        row = run(f"refine-{n}", [dict(redSquads=n, blueSquads=n, warmup=7, duration=8)])[0]
        if row["timingPass"] and row["sample"]["attacking"] == 2*n:
            lo = n
        else:
            hi = n

    measured = {}
    def confirm(n):
        if n in measured:
            return measured[n]
        cases = [dict(redSquads=n, blueSquads=n, route=route, warmup=15, duration=60)
                 for route in (0, 1, 2) for _ in range(2)]
        rows = run(f"confirm-{n}", cases)
        measured[n] = all(classify(r) == "通过" for r in rows[:4])
        return measured[n]

    if lo and not confirm(lo):
        hi, lo = lo, 0
    elif hi <= 50 and confirm(hi):
        lo, hi = hi, 51
    if hi == 51 and lo < 50:
        if confirm(50):
            lo = 50
        else:
            hi = 50
    while hi - lo > 1:
        n = (lo + hi) // 2
        if confirm(n):
            lo = n
        else:
            hi = n
    limits = dict(passed=lo*72 if lo else None, failed=hi*72 if hi <= 50 else None,
                  checkedPairs=measured, units="soldiers", environment=identity)
    (args.output / "limits.json").write_text(json.dumps(limits, indent=2), encoding="utf8")
    subprocess.run([sys.executable, "-B", str(TOOLS / "report_capacity.py"), *map(str, files),
                    "--output", str(args.output / "report.md")], check=True)
    print(limits)


if __name__ == "__main__":
    main()
