"""Serve the local battle or the playable world on a temporary loopback port."""
import argparse
import webbrowser
from functools import partial
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path

from launch_city import complete_world, latest_landscape
from serve_preview import BundleHandler, PreviewHandler


class Preview(BundleHandler):
    extensions_map = {**SimpleHTTPRequestHandler.extensions_map, ".wasm": "application/wasm"}


def main():
    root = Path(__file__).resolve().parents[2]
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--build", type=Path)
    parser.add_argument("--field", action="store_true", help="Open the playable main scene with drag orders")
    parser.add_argument("--no-browser", action="store_true")
    args = parser.parse_args()
    if args.build:
        candidates = [args.build]
    elif args.field:
        try:
            candidates = [latest_landscape()]
        except FileNotFoundError as error:
            parser.error(str(error))
    else:
        candidates = sorted((root / "artifacts/builds/web").glob("*-local-battle"), reverse=True)
    for folder in candidates:
        if ((folder / "index.html").is_file() and complete_world(folder)
                and any((folder / "Build").glob("*.wasm"))):
            break
    else:
        if args.field:
            parser.error("Build the FourBiomesWorld landscape preview first")
        parser.error("Use Unity menu Sanguo > Battle > Build Local Battle Web first")
    handler = partial(Preview, directory=str(folder.resolve()))
    if args.field:
        handler = partial(PreviewHandler, directory=str(folder.resolve()), title="四境连图",
                          controls="拖动蓝队行军 · 拖到红队攻击 · 拖空地平移")
    with ThreadingHTTPServer(("127.0.0.1", 0), handler) as server:
        url = f"http://127.0.0.1:{server.server_port}/"
        print(folder, url, flush=True)
        if not args.no_browser:
            webbrowser.open(url)
        try:
            server.serve_forever()
        except KeyboardInterrupt:
            pass


if __name__ == "__main__":
    main()
