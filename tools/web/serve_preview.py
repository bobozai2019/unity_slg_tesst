import argparse
import gzip
import hashlib
import json
from functools import lru_cache, partial
from html import escape
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
from io import BytesIO
import mimetypes
from pathlib import Path
import re
from urllib.parse import urlsplit


PREVIEW_STYLE = """
<meta name="viewport" content="width=device-width,initial-scale=1">
<style>
html,body { margin:0; background:#20241d; color:#f3ecdb; font:14px system-ui,sans-serif; }
#unity-container:is(.unity-desktop,.unity-mobile) {
  position:absolute; left:50%; top:12px; transform:translateX(-50%);
  width:min(calc(100vw - 24px), calc((100dvh - 54px)*.5625), 540px);
  height:auto;
}
#unity-canvas:is(#unity-canvas) {
  display:block; width:100%!important; height:auto!important; aspect-ratio:9/16;
  touch-action:none; user-select:none; cursor:grab;
}
#unity-canvas:active { cursor:grabbing; }
#unity-footer:is(#unity-footer) { display:none; }
#foothills-instructions { margin:7px 0 0; text-align:center; }
</style>
"""


IMMUTABLE = "private, max-age=31536000, immutable"


@lru_cache(maxsize=256)
def bundle_digest(file, modified_ns, size):
    return hashlib.sha256(file.read_bytes()).hexdigest()


def versioned_bundle(url, file):
    request = urlsplit(url)
    if not re.fullmatch(r"/(?:StreamingAssets/BiomeWorld/[\w.-]+\.bundle|Build/[\w.-]+\.(?:data|wasm|loader\.js|framework\.js))", request.path):
        return False
    if not re.fullmatch(r"v=[a-f0-9]{64}", request.query):
        return False
    try:
        info = file.stat()
        return request.query[2:] == bundle_digest(file, info.st_mtime_ns, info.st_size)
    except OSError:
        return False


class BundleHandler(SimpleHTTPRequestHandler):
    def send_response(self, code, message=None):
        self.response_status = code
        super().send_response(code, message)

    def end_headers(self):
        if getattr(self, "response_status", 0) not in (200, 304):
            self.send_header("Cache-Control", "no-store")
        elif versioned_bundle(self.path, Path(self.translate_path(self.path))):
            self.send_header("Cache-Control", IMMUTABLE)
        else:
            self.send_header("Cache-Control", "private, no-cache")
        super().end_headers()


class PreviewHandler(BundleHandler):
    extensions_map = {
        **SimpleHTTPRequestHandler.extensions_map,
        ".wasm": "application/wasm",
        ".data": "application/octet-stream",
    }

    def __init__(self, *request, title="秋野地表样板", controls="按住画面拖动", **kwargs):
        self.title = escape(title)
        self.controls = escape(controls)
        super().__init__(*request, **kwargs)

    def guess_type(self, path):
        if path.endswith((".br", ".gz")):
            path = path[:-3]
        return super().guess_type(path)

    def end_headers(self):
        path = urlsplit(self.path).path
        if path.endswith(".br"):
            self.send_header("Content-Encoding", "br")
        elif path.endswith(".gz"):
            self.send_header("Content-Encoding", "gzip")
        super().end_headers()

    def do_GET(self):
        if urlsplit(self.path).path not in ("/", "/index.html"):
            return super().do_GET()
        index = Path(self.directory, "index.html").read_text(encoding="utf-8")
        index = index.replace('lang="en-us"', 'lang="zh-CN"')
        index = re.sub(r"<title>.*?</title>", lambda _: f"<title>{self.title}</title>", index, count=1)
        index = index.replace("</head>", PREVIEW_STYLE + "</head>", 1)
        instructions = f'</canvas><p id="foothills-instructions">{self.title} · {self.controls}</p>'
        index = index.replace("</canvas>", instructions, 1)
        document = index.encode("utf-8")
        self.send_response(200)
        self.send_header("Content-Type", "text/html; charset=utf-8")
        self.send_header("Content-Length", str(len(document)))
        self.end_headers()
        self.wfile.write(document)


MOBILE_STYLE = """
<meta name="viewport" content="width=device-width,initial-scale=1">
<style>
html,body { margin:0; background:#141814; overflow:hidden; overscroll-behavior:none; }
#unity-container:is(.unity-desktop,.unity-mobile) {
  position:fixed; left:50%; top:50%; transform:translate(-50%,-50%);
  width:min(100vw,56.25vh); width:min(100vw,56.25dvh);
  height:auto; aspect-ratio:9/16;
}
#unity-canvas:is(#unity-canvas) {
  display:block; width:100%!important; height:100%!important;
  touch-action:none; user-select:none; -webkit-touch-callout:none;
}
#unity-footer { display:none }
</style>
"""


class MobileServer(ThreadingHTTPServer):
    allow_reuse_address = False


class MobileHandler(SimpleHTTPRequestHandler):
    """Serve only the selected Unity player's public files on loopback."""

    def send_head(self):
        path = urlsplit(self.path).path
        file = self.server.files.get(path)
        if not file:
            self.send_error(404)
            return None
        encoded = path in self.server.compressed and any(
            part.strip().lower() == "gzip"
            for part in self.headers.get("Accept-Encoding", "").split(",")
        )
        part = path.startswith("/parts/")
        if part:
            stream = BytesIO(self.server.compressed[path] if encoded else file)
            size, mime = len(stream.getbuffer()), "application/octet-stream"
        elif isinstance(file, bytes):
            stream, size, mime = BytesIO(file), len(file), "text/html; charset=utf-8"
        else:
            mime = PreviewHandler.extensions_map.get(file.suffix) or mimetypes.guess_type(file.name)[0]
            if encoded:
                data = self.server.compressed[path]
                stream, size = BytesIO(data), len(data)
            else:
                stream, size = file.open("rb"), file.stat().st_size
        self.send_response(200)
        self.send_header("Content-Type", mime or "application/octet-stream")
        self.send_header("Content-Length", str(size))
        cached = part or versioned_bundle(self.path, file)
        self.send_header("Cache-Control", IMMUTABLE if cached else "private, no-cache")
        self.send_header("X-World-Build", self.server.version)
        if path in self.server.compressed:
            self.send_header("Vary", "Accept-Encoding")
        if encoded:
            self.send_header("Content-Encoding", "gzip")
        self.end_headers()
        return stream


class PartHandler(MobileHandler):
    protocol_version = "HTTP/1.1"
    timeout = 30


def add_parts(index, files, compressed):
    manifest = {}
    for path in list(compressed):
        if not path.endswith((".data", ".wasm")):
            continue
        parts = manifest[path] = []
        with files[path].open("rb") as source:
            while block := source.read(512 * 1024):
                name = "/parts/" + hashlib.sha256(block).hexdigest()
                files[name] = block
                compressed[name] = gzip.compress(block, compresslevel=5, mtime=0)
                parts.append([name, len(block), len(compressed[name])])
    hook = "script.onload = () => {"
    if len(manifest) != 2 or index.count(hook) != 1:
        raise ValueError("Expected Unity's default loader and one uncompressed data/wasm pair")
    js = Path(__file__).with_name("mobile_parts.js").read_text(encoding="utf-8")
    index = index.replace(hook, js + "\nscript.onload = async () => {\n"
                          "if (!await preparePlayer(" + json.dumps(manifest) + ")) return;")
    return index.replace("100 * progress", "90 + 10 * progress").replace(
        ".then((unityInstance) => {", ".then((unityInstance) => { releaseParts();")


def serve_mobile(build, title, port, resume=False):
    index = (build / "index.html").read_text(encoding="utf-8")
    index = index.replace('lang="en-us"', 'lang="zh-CN"')
    index = re.sub(r"<title>.*?</title>", lambda _: f"<title>{escape(title)}</title>", index, count=1)
    index = index.replace("</head>", MOBILE_STYLE + "</head>", 1)
    index = index.replace("// config.devicePixelRatio = 1;",
                          "config.devicePixelRatio = Math.min(1.5, window.devicePixelRatio || 1);")
    html = index.encode("utf-8")
    files = {"/": html, "/index.html": html}
    compressed = {}
    for folder in ("Build", "TemplateData", "StreamingAssets"):
        for file in (build / folder).rglob("*"):
            if not file.is_file() or not file.resolve().is_relative_to(build):
                continue
            path = "/" + file.relative_to(build).as_posix()
            files[path] = file
            if folder == "Build" and file.suffix in (".js", ".wasm", ".data"):
                compressed[path] = gzip.compress(file.read_bytes(), compresslevel=3, mtime=0)
    if not any(path.endswith(".wasm") for path in compressed):
        raise ValueError("Use an uncompressed WebGL player with --mobile.")
    if resume:
        files["/"] = files["/index.html"] = add_parts(index, files, compressed).encode("utf-8")
    with MobileServer(("127.0.0.1", port), PartHandler if resume else MobileHandler) as server:
        server.version = build.parent.name.encode("ascii", "replace").decode("ascii")
        server.files, server.compressed = files, compressed
        print(f"http://127.0.0.1:{port}/  {build}  gzip={sum(map(len, compressed.values()))}", flush=True)
        server.serve_forever()


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("build", type=Path)
    parser.add_argument("--port", type=int, default=18736)
    parser.add_argument("--mobile", action="store_true", help="Pin one uncompressed WebGL build for portrait play")
    parser.add_argument("--resume", action="store_true", help="Cache and retry mobile WebGL startup downloads by chunk")
    parser.add_argument("--active-build-file", type=Path)
    parser.add_argument("--title", default="秋野地表样板")
    parser.add_argument("--controls", default="按住画面拖动")
    args = parser.parse_args()
    build = args.build.resolve(strict=True)
    if not (build / "index.html").is_file():
        parser.error("The build directory must contain Unity's index.html.")
    if args.mobile:
        if args.active_build_file:
            parser.error("Mobile previews serve a fixed build.")
        return serve_mobile(build, args.title, args.port, args.resume)
    handler = partial(PreviewHandler, directory=str(build), title=args.title, controls=args.controls)
    if args.active_build_file:
        active_build_file = args.active_build_file.resolve()
        build_root = build.parent

        def handler(*request):
            selected = build
            try:
                name = active_build_file.read_text(encoding="utf-8").strip()
                candidate = (build_root / name).resolve()
                if candidate.parent == build_root and (candidate / "index.html").is_file():
                    selected = candidate
            except OSError:
                pass
            return PreviewHandler(*request, directory=str(selected), title=args.title, controls=args.controls)
    with ThreadingHTTPServer(("127.0.0.1", args.port), handler) as server:
        print(f"http://127.0.0.1:{args.port}/", flush=True)
        server.serve_forever()


if __name__ == "__main__":
    main()
