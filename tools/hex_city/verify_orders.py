"""Check the production Game View replay, including merged events and actual releases."""
import csv
import json
import sys
from pathlib import Path

from verify_world import distribution, require


def samples(path):
    with path.open(encoding="utf-8-sig", newline="") as stream:
        return list(csv.DictReader(stream))


def delays(rows):
    return distribution([dict(ms=1000*(float(r['response'])-float(r['scheduled']))) for r in rows])


def check(folder):
    inputs = samples(folder/'inputs.csv')
    frames = samples(folder/'frames.csv')
    require(len(inputs) == 3600, 'expected six 600-event groups')
    require(frames and float(frames[-1]['time']) >= 75, 'short trace')
    focused = all(r['focus'] == '1' for rows in (inputs, frames) for r in rows)
    steady = distribution([r for r in frames if float(r['time']) >= 15])
    passing = focused and 'background' not in folder.name and steady['p95'] <= 33.3 and steady['p99'] <= 50 and not steady['over100']
    groups = {}
    expected = [('stable', 'ground'), ('fine', 'ground'), ('wall', 'frontier:wall-2'),
                ('gatehouse', 'Gatehouse'), ('ramp', 'ridge:south'), ('crossing', 'ground')]
    for index, (name, region) in enumerate(expected):
        rows = inputs[index*600:(index+1)*600]
        for i, r in enumerate(rows):
            require(r['group'] == name and int(r['index']) == i, 'group or event missing')
            require(abs(float(r['scheduled'])-i/60) <= .000001, 'schedule error')
            require(float(r['scheduled']) <= float(r['input'])+.000001 and
                    float(r['input']) <= float(r['response']), 'timer inversion')
            last = int(r['displayed'])
            require(i <= last <= (599 if i == 599 else 598) and
                    rows[last]['frame'] == r['frame'] and
                    rows[last]['response'] == r['response'], 'invalid coalesced event')
        paints = [r for r in rows[:-1] if r['index'] == r['displayed']]
        require(len(paints) > 1, 'no HUD response')
        gaps = [float(b['response'])-float(a['response']) for a,b in zip(paints, paints[1:])]
        require(min(gaps) > 0, 'non-monotone response')
        gap = round(max(gaps)*1000, 3)
        stats = delays(rows[:-1])
        hits = sorted(set(r['region'] for r in rows))
        accepted = sum(r['accepted'] == '1' for r in paints)
        queries = [int(r['queries']) for r in rows]
        require(queries == sorted(queries), 'non-monotone query counter')
        if name in ('stable', 'wall', 'gatehouse', 'ramp'):
            require(queries[0] == queries[-1], 'static input recomputed in '+name)
        if name == 'fine':
            require(queries[-1] > queries[0], 'fine movement never requeried')
        if name == 'crossing':
            # Identical query count at release means the preview was reused. If
            # occupancy changed, do not certify a different outcome without proof.
            behavior = (0 < accepted < len(paints) and
                        all(r['reason'] == ('ROUTE_BLOCKED' if r['accepted'] == '0' else '') for r in rows)
                        and rows[-1]['accepted'] == paints[-1]['accepted'])
        elif name == 'gatehouse':
            behavior = (accepted == 0 and rows[-1]['accepted'] == '0' and
                        all(r['reason'] == 'INVALID_TARGET' for r in paints))
        else:
            behavior = accepted == len(paints) and rows[-1]['accepted'] == '1'
        behavior &= hits == [region]
        passing &= behavior and stats['p95'] <= 100 and stats['p99'] <= 150 and gap <= 150
        groups[name] = dict(region=hits, paints=len(paints), merged=599-len(paints), accepted=accepted,
                            expected=behavior, gap=gap, latency=stats, release=rows[-1]['accepted'],
                            new_queries=queries[-1]-queries[0])
    release = delays(inputs[599::600])
    return dict(focused=focused, frames=steady, groups=groups, release=release,
                budget=passing and release['p95'] <= 100)


if __name__ == '__main__':
    for arg in sys.argv[1:]:
        print(json.dumps(check(Path(arg)), ensure_ascii=False))
