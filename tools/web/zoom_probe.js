// Diagnostic overlay for the private phone preview. No input or metrics leave the browser.
(() => {
    const label = document.createElement("output");
    label.style.cssText = "position:fixed;top:12%;left:3%;max-width:91%;z-index:9999;background:#102123dc;color:white;font:13px/18px monospace;white-space:pre-line;padding:5px;pointer-events:none;user-select:none";
    label.textContent = "放远至全图，再双指放大";
    document.body.appendChild(label);
    // Residency outlives a gesture. Release removes both layers, even in overview mode.
    const surfaces = new Map(), decorations = new Map();
    let run;

    function render() {
        if (!run || run.start === undefined) return;
        const { start, visible, frames, loads, firstCover, covered } = run;
        const count = visible ? visible.filter(key => run.installed.has(key)).length : loads;
        let text = firstCover === undefined ? "补充地表 · " + frames + " 帧" :
            "覆盖 " + Math.round(firstCover - start) + " ms · 等待 " + frames + " 帧 · 新装 " + count + " 块";
        if (visible?.length) {
            // Only the current footprint contributes. Already-resident tiles cost zero,
            // but cannot be seen before Unity stops showing the overview.
            function status(name, layer) {
                let n = 0, ready = covered;
                for (const key of visible) {
                    if (!layer.has(key)) continue;
                    n++;
                    if (ready !== undefined) ready = Math.max(ready, layer.get(key));
                }
                const time = n === visible.length && ready !== undefined ?
                    " " + Math.round(ready - start) + " ms" : "";
                return name + " " + n + "/" + visible.length + time;
            }
            text += "\n" + status("地表", surfaces) + " · " + status("装饰", decorations);
        }
        if (label.textContent !== text) label.textContent = text;
    }

    const log = console.log;
    console.log = function (...args) {
        log.apply(this, args);
        const line = args[0];
        if (typeof line !== "string" || !line.includes("[BiomeWorld]")) return;
        const event = line.match(/\[BiomeWorld\] (load|decorate|unload) (tile-\d+-\d+)\b/);
        if (event) {
            const [, action, key] = event;
            if (action === "decorate") {
                decorations.set(key, performance.now());
            } else {
                decorations.delete(key);
                if (action === "load") {
                    surfaces.set(key, performance.now());
                    if (run) {
                        run.loads++;
                        run.installed.add(key);
                    }
                } else {
                    surfaces.delete(key);
                    run?.installed.delete(key);
                }
            }
            if (run?.visible?.includes(key)) render();
        } else if (line.includes("overview only=True")) {
            run = { frames: 0, loads: 0, installed: new Set() };
            label.textContent = "全图 · 等待放大";
        } else if (run && line.includes("overview only=False")) {
            const current = run;
            current.start = performance.now();
            const tick = () => {
                if (run !== current || current.firstCover !== undefined) return;
                current.frames++;
                render();
                requestAnimationFrame(tick);
            };
            requestAnimationFrame(tick);
        } else if (run && line.includes("] visible tiles=")) {
            run.visible = line.match(/tile-\d+-\d+/g) || [];
            render();
        } else if (run?.start !== undefined && line.includes("] covered=")) {
            run.covered = line.includes("covered=True") ? performance.now() : undefined;
            if (run.firstCover === undefined) run.firstCover = run.covered;
            render();
            if (!run.visible && run.firstCover !== undefined) run = undefined;
        }
    };
})();
