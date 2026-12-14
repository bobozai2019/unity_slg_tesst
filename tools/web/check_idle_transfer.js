// Run with node tools/web/check_idle_transfer.js. No network or Unity editor required.
const assert = require("node:assert/strict");
const fs = require("node:fs");
const vm = require("node:vm");
const path = require("node:path");
const code = fs.readFileSync(path.join(__dirname,
    "../../sanguo/Assets/Game/Runtime/Platform/Plugins/WebGL/WorldIdle.jslib"), "utf8");
const asset = "http://local/StreamingAssets/BiomeWorld/tile-4-3.bundle?v=" + "a".repeat(64);

function fixture(search = "") {
    const document = new EventTarget();
    document.baseURI = "http://local/";
    const window = new EventTarget();
    window.AbortController = AbortController;
    const navigator = { onLine: true, connection: new EventTarget() };
    const requests = [];
    let time = 0;
    const api = {};
    vm.runInNewContext(code, {
        document, navigator, window, URL, URLSearchParams, AbortController,
        location: { origin: "http://local", search }, Module: {},
        LibraryManager: { library: api }, mergeInto: Object.assign, UTF8ToString: x => x,
        performance: { now: () => time }, setTimeout, clearTimeout,
        fetch: (url, options) => new Promise((resolve, reject) => {
            requests.push({url, options, resolve});
            options.signal.addEventListener("abort", () => reject(options.signal.reason));
        })
    });
    return {document, navigator, window, requests, run: api.WorldIdleTransfer, tick: t => time += t};
}

async function check() {
    const flush = () => new Promise(resolve => setImmediate(resolve));
    assert.equal(fixture("?idle=0").run(asset), 0);
    const f = fixture();
    for (const link of [{saveData:true}, {downlink:1}, {effectiveType:"3g"}]) {
        Object.assign(f.navigator.connection, link);
        assert.equal(f.run(asset), 0);
        for (const key of Object.keys(link)) delete f.navigator.connection[key];
    }
    f.document.hidden = true;
    assert.equal(f.run(asset), 0);
    f.document.hidden = false;
    assert.equal(f.run(asset.replace("local", "other")), 0);
    assert.equal(f.run(asset.replace("tile", "detail")), 0);
    for (const name of ["touchstart", "visibilitychange", "pointerdown", "wheel", "pagehide", "offline", "change", "battle"]) {
        assert.equal(f.run(asset), 1);
        assert.equal(f.run(asset), 0);
        const {options} = f.requests.at(-1);
        assert.equal(options.priority, "low");
        if (name === "battle") f.run(null);
        else if (name === "change") f.navigator.connection.dispatchEvent(new Event(name));
        else (["pagehide", "offline"].includes(name) ? f.window : f.document).dispatchEvent(new Event(name));
        assert.ok(options.signal.aborted);
        await flush();
        f.tick(1999);
        assert.equal(f.run(asset), 0);
        f.tick(1);
    }
    assert.equal(f.run(asset), 1);
    f.requests.at(-1).resolve({ok:false, status:503});
    await flush();
    f.tick(20000);
    assert.equal(f.run(asset), 0);
    console.log("PASS: idle opt-out, network, visibility, origin, single flight, cancellation, cooldown, failure");
}
check().catch(error => { console.error(error); process.exitCode = 1; });
