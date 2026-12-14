"""Package the five in-use fields and their Unity contact proofs into one offline review."""
import argparse
import base64
import hashlib
import json
from pathlib import Path
from zipfile import ZipFile, ZIP_DEFLATED


ROOT = Path(__file__).resolve().parents[2]
SOURCE = ROOT / 'asset-sources/Terrain/FourBiomesWorld/GroundNoise'
STUDIES = SOURCE / 'Candidates'
GROUPS = [
    ('Macro', '地表大斑', 256, '雪沙交界　H 33', 4, '宽笔叠压让雪线有起伏，经过路口仍然连贯。', '调节整片地表的明暗和雪线。'),
    ('Meadow', '土草斑块', 97, '溪谷河岸　H 21', 4, '草块之间留出裸土，溪岸的绿带仍然清楚。', '控制溪谷和稻乡的草土过渡。'),
    ('Sand', '风吹沙脊', 103, '绿洲沙地　H 22', 5, '断续沙尾避开了现用版的整排波纹。想要更宽的大起伏，可看 C04。', '沿主风向起伏的连续沙纹。'),
    ('Snow', '积雪团块', 148, '雪地山口　H 22', 1, '雪丘有圆钝体积，路的两侧仍能读出浅阴影。偏好平缓大雪面可看 D08。', '软边雪堆和浅冷影。'),
    ('Rock', '岩层断面', 91, '赤岩陡坡　H 10', 5, '斜断面在窄坡上保留明暗。实际只作用于露岩区，独立岩体保持原样。', '斜向层理点缀露岩陡坡。'),
]


def package(captures, output):
    data = []
    ledger = {}
    for root in (SOURCE, STUDIES):
        rows = json.loads((root / 'C8.json').read_text(encoding='utf-8'))['records']
        ledger.update({row['rawPath']: row for row in rows})
    seen = set()
    originals = []
    def url(image):
        return 'data:image/png;base64,' + base64.b64encode(image).decode('ascii')

    for key, group in zip('ABCDE', GROUPS):
        kind, title, scale, view, pick, reason, baseline = group
        items = []
        for i in range(9):
            name = f'{i:02}.png'
            path = STUDIES / kind / name if i else SOURCE / (kind+'.png')
            image = path.read_bytes()
            record = ledger[path.relative_to(ROOT).as_posix()]
            digest = hashlib.sha256(image).hexdigest()
            if digest != record['rawFileHash'] or digest in seen:
                raise ValueError(f'Wrong texture or duplicate: {path}')
            seen.add(digest)
            original = 'Candidates/'+kind+'/'+name if i else 'Current/'+kind+'.png'
            originals.append((path, original))
            proof = (captures / kind / name).read_bytes()
            if proof[16:24] != (480).to_bytes(4, 'big')*2:
                raise ValueError(f'Unexpected camera dimensions: {kind}/{name}')
            items.append(dict(name=record['name'] if i else '现用版', note=record['note'] if i else baseline,
                              src=url(image), game=url(proof)))
        data.append(dict(id=key, kind=kind, title=title, scale=scale, view=view, top=pick, reason=reason, items=items))

    output.mkdir(exist_ok=True, parents=True)
    template = Path(__file__).with_name('ground_review_template.html').read_text(encoding='utf-8')
    text = json.dumps(data, ensure_ascii=False, separators=(',', ':')).replace('<', r'\u003c')
    (output / 'index.html').write_text(template.replace('__DATA__', text), encoding='utf-8')
    archive = captures / 'FourBiomes-45-Textures.zip'
    with ZipFile(archive, 'w', ZIP_DEFLATED) as z:
        for path, name in originals:
            z.write(path, name)
        z.write(STUDIES / 'candidates.json', 'Candidates/candidates.json')
        z.write(STUDIES / 'C8.json', 'Candidates/C8.json')
        z.write(SOURCE / 'C8.json', 'Current/C8.json')
        z.writestr('README.txt', 'A Macro / B Meadow / C Sand / D Snow / E Rock\nCurrent = 00. Candidates = 01-08.\n'
                   'Each C8.json lists the original project paths and SHA-256 values.\n')
    print('45 textures, 45 Unity views', output, archive)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('captures', type=Path)
    parser.add_argument('output', type=Path)
    args = parser.parse_args()
    package(args.captures, args.output)
