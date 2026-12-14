"""Serve one completed local terrain comparison build. Only loopback is exposed."""
from functools import partial
from http.client import HTTPConnection, HTTPException
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
import argparse
import webbrowser


class Preview(ThreadingHTTPServer):
    allow_reuse_address = False


class Handler(SimpleHTTPRequestHandler):
    extensions_map = {**SimpleHTTPRequestHandler.extensions_map, ".wasm": "application/wasm"}

    def end_headers(self):
        self.send_header("Cache-Control", "no-cache")
        super().end_headers()


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--build", type=Path)
    parser.add_argument("--no-open", action="store_true")
    parser.add_argument("--port", type=int, default=18776)
    opts = parser.parse_args()
    root = Path(__file__).resolve().parents[2] / "artifacts/builds/web"
    candidates = [opts.build] if opts.build else sorted(root.glob("*-terrain-quality"), reverse=True)
    build = next((p.resolve() for p in candidates if
                  all((p / file).is_file() for file in ("index.html", "lab.css", "lab.js")) and
                  all((p / "Build" / (p.name+"."+ext)).is_file() for ext in
                      ("data", "wasm", "framework.js", "loader.js"))), None)
    if build is None:
        parser.error("没有已完成的地图画质样板包，请按项目技术文档构建。")
    host = "127.0.0.1"
    url = f"http://{host}:{opts.port}/"
    connection = HTTPConnection(host, opts.port, timeout=2)
    try:
        connection.request("GET", "/index.html")
        response = connection.getresponse()
        if response.status == 200 and f"Build/{build.name}.loader.js".encode() in response.read(65536):
            if not opts.no_open:
                webbrowser.open(url)
            print(url, flush=True)
            return
    except (HTTPException, OSError):
        pass
    finally:
        connection.close()
    with Preview((host, opts.port), partial(Handler, directory=str(build))) as server:
        print(f"{url}   Ctrl+C 退出", flush=True)
        if not opts.no_open:
            webbrowser.open(url)
        server.serve_forever()


if __name__ == "__main__":
    try:
        main()
    except KeyboardInterrupt:
        pass
