"""Open the saved player-city WebGL build in the default browser."""
from functools import partial
from http.client import HTTPConnection, HTTPException
from http.server import ThreadingHTTPServer
from pathlib import Path
import argparse
import sys
import webbrowser

from serve_preview import PreviewHandler


ROOT = Path(__file__).resolve().parents[2] / "artifacts/builds/web"
HOST = "127.0.0.1"
TITLE = "四境连图·玩家城"


def complete_world(path):
    bundles = path / "StreamingAssets/BiomeWorld"
    expected = {"palette.bundle", *(f"tile-{x}-{z}.bundle" for x in range(8) for z in range(10))}
    if (bundles / "layers.json").is_file():
        expected.update(f"detail-{x}-{z}.bundle" for x in range(8) for z in range(10))
    return {p.name for p in bundles.glob("*.bundle") if p.is_file()} == expected


def latest_landscape():
    for path in sorted(ROOT.glob("*-world-landscape/FourBiomesWorld"), reverse=True):
        if ((path / "index.html").is_file() and (path / "Build/FourBiomesWorld.wasm").is_file()
                and complete_world(path)):
            return path
    raise FileNotFoundError("缺少四境新版地形包，请按四境连图技术文档生成完整预览。")


class CityServer(ThreadingHTTPServer):
    # On Windows SO_REUSEADDR can bind a second listener on an occupied port.
    allow_reuse_address = False


def running_city(port, version=None):
    conn = HTTPConnection(HOST, port, timeout=2)
    try:
        conn.request("GET", "/")
        response = conn.getresponse()
        page = response.read(128 * 1024)
        return (response.status == 200 and f"<title>{TITLE}</title>".encode() in page
                and b"FourBiomesWorld.loader.js" in page
                and (version is None or response.getheader("X-World-Build") == version))
    except (OSError, HTTPException):
        return False
    finally:
        conn.close()


def launch(port=18768, open_page=True):
    build = latest_landscape()
    version = build.parent.name
    required = ["index.html", "StreamingAssets/BiomeWorld/palette.bundle"]
    required.extend(f"Build/FourBiomesWorld.{ext}" for ext in ("loader.js", "framework.js", "data", "wasm"))
    required.extend(f"StreamingAssets/BiomeWorld/tile-{x}-{z}.bundle" for x in range(8) for z in range(10))
    for name in required:
        if not (build / name).is_file():
            raise FileNotFoundError(f"找不到游戏文件 {build / name}")

    class WorldHandler(PreviewHandler):
        def end_headers(self):
            self.send_header("X-World-Build", version)
            super().end_headers()

    handler = partial(WorldHandler, directory=str(build), title=TITLE,
                      controls="滚轮缩放 · 拖动地图 · 点击回城")
    ports = (18768, 18778, 18788, 18798, 18808, 18818, 18828) if port == 18768 else (port,)
    for candidate in ports:
        url = f"http://{HOST}:{candidate}/"
        try:
            server = CityServer((HOST, candidate), handler)
        except OSError:
            if not running_city(candidate, version):
                continue
            print(f"复用已启动的玩家城服务 {url}")
            if open_page:
                webbrowser.open(url)
            return
        if candidate != port:
            print(f"原端口已占用，改用 {candidate}。各端口的本机存档独立。")
        break
    else:
        raise OSError(f"无法启动玩家城，请检查端口 {ports} 是否被占用。")
    with server:
        print(f"游戏地址 {url}\n游戏期间请保留此窗口。按 Ctrl+C 或关闭窗口停止服务。", flush=True)
        if open_page:
            webbrowser.open(url)
        server.serve_forever()


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--no-open", action="store_true")
    parser.add_argument("--port", type=int, default=18768)
    opts = parser.parse_args()
    try:
        launch(opts.port, not opts.no_open)
    except KeyboardInterrupt:
        pass
    except OSError as error:
        sys.exit(str(error))
