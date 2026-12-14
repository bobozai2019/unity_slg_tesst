"""Z06. Test a versioned world build in a fresh persistent Chrome profile.

Run from the repository root with Python 3.12+, Playwright, Chrome and pywin32.
Serve the actual build on loopback. Disable the Cache API to exercise the HTTP
cache used by the private HTTP preview. Change only the loader in a temporary
overlay, leaving the original index, scripts and Unity assets untouched.
"""
import argparse
import gzip
import hashlib
import json
import os
import shutil
import stat
import uuid
from http.client import HTTPConnection
from http.server import ThreadingHTTPServer
from pathlib import Path
from threading import Thread
from urllib.parse import urlsplit

from playwright.sync_api import expect, sync_playwright

from serve_mobile_stress import FieldPackage, compressed_assets
from serve_preview import IMMUTABLE


ROOT = Path(__file__).resolve().parents[2]
TEMP = ROOT / ".tmp"


def version(path):
    return f"/Build/{path.name}?v={hashlib.sha256(path.read_bytes()).hexdigest()}"


class Preview(FieldPackage):
    """Use the production handler for both versions, including its hash checks."""

    def __init__(self, request, address, server):
        super().__init__(request, address, server, directory=str(server.build))

    def parse_request(self):
        # Select the same files for browser GET and direct policy-check HEAD.
        if not super().parse_request():
            return False
        if self.server.changed and urlsplit(self.path).path in ("/", "/index.html", self.server.loader):
            self.directory = str(self.server.overlay)
        else:
            self.directory = str(self.server.build)
        return True

    def do_GET(self):
        path = urlsplit(self.path).path
        if path == "/" or path.startswith("/Build/"):
            self.server.received.append(self.path)
        super().do_GET()


def switch_version(server, html, loader, original):
    # Only two small files are staged. The production header policy compares
    # the URL digest with the bytes on disk, including for stale URLs.
    script = server.overlay / "Build" / loader.name
    script.parent.mkdir(parents=True)
    script.write_bytes(loader.read_bytes() + b"\n;window.startupCacheRevision = 2;\n")
    updated = version(script)
    old = original.split("/")[-1]
    (server.overlay / "index.html").write_text(html.replace(old, updated.split("/")[-1]), encoding="utf-8")
    server.compressed[server.loader] = gzip.compress(script.read_bytes(), compresslevel=3, mtime=0)
    server.changed = True
    return updated


def check_headers(server, versions, old, report):
    # Send direct requests so a previously cached URL cannot conceal a bad policy.
    checks = report["header_checks"] = []
    for url in [old, *(v.split("?")[0] for v in versions),
                *(v.split("?")[0] + "?v=" + "0" * 64 for v in versions)]:
        conn = HTTPConnection(*server.server_address, timeout=15)
        try:
            conn.request("HEAD", url, headers={"Accept-Encoding": "gzip"})
            response = conn.getresponse()
            policy = response.getheader("Cache-Control", "")
            checks.append(dict(url=url, status=response.status, cache=policy))
            assert response.status == 200 and policy == "private, no-cache", checks[-1]
        finally:
            conn.close()


def visit(page, server, name, versions, expected, output, report):
    run = report["runs"][name] = {"responses": {}, "errors": []}
    server.received.clear()

    def response(r):
        path = urlsplit(r.url).path
        if path == "/" or path.startswith("/Build/"):
            run["responses"][path] = dict(status=r.status, cache=r.headers.get("cache-control"))
        if r.status >= 400:
            run["errors"].append(f"{r.status} {r.url}")

    page.on("response", response)
    try:
        if name in ("reload", "update"):
            page.reload(wait_until="domcontentloaded", timeout=60000)
        else:
            page.goto("about:blank")
            page.goto(f"http://127.0.0.1:{server.server_port}/", wait_until="domcontentloaded")
        expect(page.locator("#unity-canvas")).to_be_visible(timeout=30000)
        page.wait_for_function("""() => {
            const entries = performance.getEntriesByType('resource');
            return document.querySelector('#unity-loading-bar')?.style.display === 'none'
                && entries.some(e => e.name.includes('/tile-'))
                && performance.now() - Math.max(...entries.map(e => e.responseEnd)) > 1500;
        }""", timeout=120000)
        run.update(page.evaluate("""() => ({
            cacheAPI: typeof window.caches,
            revision: window.startupCacheRevision || 1,
            assets: performance.getEntriesByType('resource').filter(e => e.name.includes('/Build/'))
              .map(e => ({url:e.name.slice(location.origin.length), transfer:e.transferSize,
                          encoded:e.encodedBodySize, decoded:e.decodedBodySize,
                          control:config.cacheControl(e.name)}))
        })"""))
        run["server_requests"] = list(server.received)
        run["transfer"] = sum(e["transfer"] for e in run["assets"])
        if name in ("cold", "update"):
            page.screenshot(path=output / (name + ".png"), scale="css")
        print(name, run["transfer"], "bytes", run["server_requests"], flush=True)
        assert run["cacheAPI"] == "undefined" and not run["errors"] and not report["errors"], run
        assert run["revision"] == (2 if name == "update" else 1), run
        assert sorted(server.received) == sorted(["/", *expected]), run
        assert sorted(e["url"] for e in run["assets"]) == sorted(versions), run
        assert run["responses"]["/"]["cache"] == "private, no-cache", run
        for asset in run["assets"]:
            path = urlsplit(asset["url"]).path
            assert run["responses"][path] == dict(status=200, cache=IMMUTABLE), run
            assert asset["control"] == "immutable" and asset["decoded"] > 0, asset
            assert (asset["transfer"] > 0) == (asset["url"] in expected), asset
    finally:
        page.remove_listener("response", response)


def exercise(build, work, output, report):
    html = (build / "index.html").read_text(encoding="utf-8")
    files = [p for p in (build / "Build").iterdir()
             if p.name.endswith((".loader.js", ".framework.js", ".data", ".wasm"))]
    versions = [version(p) for p in files]
    assert len(versions) == 4 and all(url.split("/")[-1] in html for url in versions), versions
    loader = next(p for p in files if p.name.endswith(".loader.js"))
    old = version(loader)
    with ThreadingHTTPServer(("127.0.0.1", 0), Preview) as server, sync_playwright() as p:
        server.build, server.overlay = build, work / "revision"
        server.loader, server.changed = "/Build/" + loader.name, False
        server.compressed = compressed_assets(build)
        server.received = []
        Thread(target=server.serve_forever, daemon=True).start()
        try:
            context = p.chromium.launch_persistent_context(
                str(work / "profile"), channel="chrome", headless=True,
                args=["--no-proxy-server", "--enable-webgl", "--enable-unsafe-swiftshader"],
                viewport={"width": 390, "height": 844}, is_mobile=True, has_touch=True,
                device_scale_factor=2, user_agent=p.devices["Pixel 5"]["user_agent"])
            try:
                report["chrome"] = context.browser.version
                page = context.pages[0] if context.pages else context.new_page()
                page.add_init_script("Object.defineProperty(window,'caches',{value:undefined})")
                page.on("pageerror", lambda e: report["errors"].append(str(e)))
                page.on("requestfailed", lambda r: report["errors"].append(f"{r.url} {r.failure}"))
                for name in ("cold", "reload", "navigate"):
                    visit(page, server, name, versions, versions if name == "cold" else [], output, report)
                updated = switch_version(server, html, loader, old)
                versions[versions.index(old)] = updated
                visit(page, server, "update", versions, [updated], output, report)
                check_headers(server, versions, old, report)
            finally:
                context.close()
        finally:
            server.shutdown()


def recycle(work, record):
    """Only recycle the newly allocated test directory. Never unlink on error."""
    from win32com.client import Dispatch, GetObject
    from win32com.shell import shell, shellcon
    import pythoncom

    print("Chrome test directory to recycle:", work, flush=True)
    if work.resolve() != work or work.parent != TEMP or not work.name.startswith("startup-cache-"):
        raise RuntimeError("Unexpected temporary path")
    if any(path.name not in ("profile", "revision") for path in work.iterdir()):
        raise RuntimeError("Unexpected non-test files")
    processes = GetObject("winmgmts:").ExecQuery("SELECT CommandLine FROM Win32_Process WHERE Name='chrome.exe'")
    if any(str(work).lower() in (proc.CommandLine or "").lower() for proc in processes):
        raise RuntimeError("Profile still in use")
    size = 0
    def inaccessible(error):
        raise error

    for folder, dirs, files in os.walk(work, onerror=inaccessible):
        for name in dirs + files:
            meta = (Path(folder) / name).lstat()
            if meta.st_file_attributes & stat.FILE_ATTRIBUTE_REPARSE_POINT:
                raise RuntimeError(f"Reparse point in {folder}: {name}")
            size += meta.st_size
    record["size"] = size
    op = pythoncom.CoCreateInstance(shell.CLSID_FileOperation, None, pythoncom.CLSCTX_INPROC_SERVER,
                                   shell.IID_IFileOperation)
    recycle_only = 0x00080000  # FOFX_RECYCLEONDELETE
    op.SetOperationFlags(recycle_only | shellcon.FOF_SILENT | shellcon.FOF_NOERRORUI | shellcon.FOF_NOCONFIRMATION)
    op.DeleteItem(shell.SHCreateItemFromParsingName(str(work), None, shell.IID_IShellItem), None)
    op.PerformOperations()
    if op.GetAnyOperationsAborted() or work.exists():
        raise RuntimeError("Recycle operation incomplete")
    items = Dispatch("Shell.Application").NameSpace(10).Items()
    if not any(item.Name == work.name and item.ExtendedProperty("System.Recycle.DeletedFrom") == str(TEMP)
               for item in items):
        raise RuntimeError("Recycle bin entry not verified")
    record.update(recycled=True, released_bytes=0)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("build", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    args.output.mkdir(parents=True, exist_ok=False)
    work = TEMP / ("startup-cache-" + uuid.uuid4().hex)
    if TEMP.resolve() != TEMP:
        raise RuntimeError("Temporary root must be local to the repository")
    work.mkdir(parents=True)
    report = dict(case="Z06", build=str(args.build), runs={}, errors=[], passed=False,
                  cleanup=dict(path=str(work), recycled=False))
    try:
        exercise(args.build.resolve(), work, args.output, report)
        report["passed"] = True
    except Exception as exc:
        report["failure"] = repr(exc)
        raise
    finally:
        try:
            recycle(work, report["cleanup"])
        except Exception as exc:
            report["cleanup"]["warning"] = repr(exc)
            print("Review cleanup:", report["cleanup"], flush=True)
        report["cleanup"]["remaining_bytes"] = shutil.disk_usage(ROOT).free
        (args.output / "startup-cache.json").write_text(json.dumps(report, indent=2), encoding="utf-8")


if __name__ == "__main__":
    main()
