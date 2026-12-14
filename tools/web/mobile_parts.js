// Inlined by serve_preview.py for the opt-in mobile player.
const loadText = document.createElement("div");
loadText.style.cssText = "position:absolute;left:50%;top:105%;width:90vw;transform:translateX(-50%);text-align:center;color:white;font:14px/1.6 system-ui";
document.querySelector("#unity-loading-bar").appendChild(loadText);
const downloads = [];
function releaseParts() {
    downloads.forEach(url => URL.revokeObjectURL(url));
}
function showRetry(message) {
    loadText.textContent = message + " ";
    const retry = document.createElement("button");
    retry.textContent = "重试";
    retry.onclick = () => location.reload();
    loadText.appendChild(retry);
}
script.onerror = () => showRetry("启动脚本未下载，请检查 Tailscale");
async function preparePlayer(manifest) {
    const queue = [];
    let complete = 0, total = 0, next = 0, stopped = false;
    const bar = document.querySelector("#unity-progress-bar-full");
    function progress(note) {
        bar.style.width = 90 * complete / total + "%";
        loadText.textContent = note + "　" + (complete / 1e6).toFixed(1) + " / " +
            (total / 1e6).toFixed(1) + " MB";
    }
    for (const key of ["codeUrl", "dataUrl"]) {
        const parts = manifest[new URL(config[key], location.href).pathname];
        const buffers = new Array(parts.length);
        let remaining = parts.length;
        parts.forEach(([path, size, weight], index) => {
            total += weight;
            queue.push(async () => {
                for (let attempt = 0; !stopped; attempt++) {
                    const controller = new AbortController();
                    const timer = setTimeout(() => controller.abort(), 45000);
                    try {
                        const response = await fetch(path, {
                            signal: controller.signal, cache: attempt ? "reload" : "default"
                        });
                        if (!response.ok) throw new Error("HTTP " + response.status);
                        const data = await response.arrayBuffer();
                        if (data.byteLength !== size) throw new Error("Incomplete download");
                        buffers[index] = data;
                        complete += weight;
                        if (!stopped) progress("下载游戏");
                        break;
                    } catch (error) {
                        if (attempt >= 4 || stopped) throw error;
                        progress("连接中断，正在补传");
                        await new Promise(resolve => setTimeout(resolve, 1000 * (attempt + 1)));
                    } finally {
                        clearTimeout(timer);
                    }
                }
                if (!stopped && --remaining === 0) {
                    const type = key === "codeUrl" ? "application/wasm" : "application/octet-stream";
                    config[key] = URL.createObjectURL(new Blob(buffers, {type}));
                    downloads.push(config[key]);
                    buffers.length = 0;
                }
            });
        });
    }
    progress("下载游戏");
    try {
        await Promise.all(Array.from({length: 3}, async () => {
            while (!stopped && next < queue.length) await queue[next++]();
        }));
        if (!window.isSecureContext || !window.caches) config.cacheControl = () => "no-store";
        loadText.textContent = "下载完成，正在启动地图";
        return true;
    } catch (error) {
        stopped = true;
        releaseParts();
        showRetry("下载中断，请检查 Tailscale");
        return false;
    }
}
