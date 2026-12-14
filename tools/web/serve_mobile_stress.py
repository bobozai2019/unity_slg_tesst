"""Temporarily preview the stress package or --field map on this PC and one tailnet phone."""
import argparse
import gzip
import subprocess
import time
from functools import partial
from http.server import ThreadingHTTPServer
from ipaddress import IPv4Address, IPv4Network
from io import BytesIO
from pathlib import Path
from urllib.parse import parse_qs, urlsplit

from launch_battle import Preview
from launch_city import complete_world, latest_landscape


class Package(Preview):
    def list_directory(self, path):
        self.send_error(404)

    def send_head(self):
        path = urlsplit(self.path).path
        data = getattr(self.server, "compressed", {}).get(path)
        if data is None or "gzip" not in self.headers.get("Accept-Encoding", "").lower().replace(" ", "").split(","):
            return super().send_head()
        self.send_response(200)
        self.send_header("Content-Type", self.guess_type(path))
        self.send_header("Content-Encoding", "gzip")
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        return BytesIO(data)

    def end_headers(self):
        if urlsplit(self.path).path in getattr(self.server, "compressed", {}):
            self.send_header("Vary", "Accept-Encoding")
        super().end_headers()


def compressed_assets(folder):
    # Precompress once on the host so a cold pinch does not wait for server-side compression.
    files = list((folder / "Build").glob("*")) + list((folder / "StreamingAssets/BiomeWorld").glob("*.bundle"))
    return {"/" + file.relative_to(folder).as_posix(): gzip.compress(file.read_bytes(), compresslevel=3, mtime=0)
            for file in files if file.suffix in {".js", ".wasm", ".data", ".bundle"} and file.is_file()}


class FieldPackage(Package):
    def do_GET(self):
        if urlsplit(self.path).path not in ("/", "/index.html"):
            return super().do_GET()
        html = Path(self.directory, "index.html").read_text(encoding="utf-8")
        if parse_qs(urlsplit(self.path).query).get("streaming") == ["1"]:
            probe = Path(__file__).with_name("zoom_probe.js").read_text(encoding="utf-8")
            html = html.replace("<body>", "<body><script>" + probe + "</script>", 1)
        data = html.encode("utf-8")
        self.send_response(200)
        self.send_header("Content-Type", "text/html; charset=utf-8")
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
        self.wfile.write(data)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--phone", type=IPv4Address, required=True)
    parser.add_argument("--port", type=int, default=18756)
    parser.add_argument("--field", action="store_true", help="Serve the latest full world instead of battle stress")
    args = parser.parse_args()
    host = IPv4Address(subprocess.check_output(["tailscale", "ip", "-4"], text=True).strip())
    network = IPv4Network("100.64.0.0/10")
    if host not in network or args.phone not in network:
        parser.error("Expected Tailscale IPv4 addresses")
    root = Path(__file__).resolve().parents[2] / "artifacts/builds/web"
    folder = latest_landscape() if args.field else max(d for d in root.glob("*-mobile-stress") if (d / "index.html").is_file()
                 and complete_world(d)
                 and any((d / "Build").glob("*.wasm")))
    if not folder.resolve().is_relative_to(root.resolve()) or folder.is_junction() or folder.is_symlink() or any(
            p.is_symlink() or p.is_junction() for p in folder.rglob("*")):
        parser.error("Expected a self-contained build")

    class PhoneServer(ThreadingHTTPServer):
        def verify_request(self, request, client_address):
            return client_address[0] in {str(host), str(args.phone)}

    handler = FieldPackage if args.field else Package
    with PhoneServer((str(host), args.port), partial(handler, directory=str(folder))) as server:
        server.compressed = compressed_assets(folder)
        query = "?streaming=1" if args.field else ""
        print(folder, f"http://{host}:{server.server_port}/{query}", flush=True)
        server.timeout = 2
        until = time.monotonic() + 8 * 3600
        while time.monotonic() < until:
            server.handle_request()


if __name__ == "__main__":
    main()
