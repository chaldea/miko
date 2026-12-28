// node docs/Benchmark-Browser.mjs <publish/wwwroot> <playwright-core/index.mjs> [chromium] [dpr] [rounds] [webgl|software|fallback]
import { createServer } from 'node:http';
import { readFile } from 'node:fs/promises';
import { resolve, extname, sep } from 'node:path';
import { pathToFileURL } from 'node:url';
import assert from 'node:assert/strict';

const [root, playwright, executablePath, dpr = '1', rounds = '3', mode = 'webgl'] = process.argv.slice(2);
assert(['webgl', 'software', 'fallback'].includes(mode));
assert(Number(dpr) > 0 && Number.isInteger(+rounds) && Number(rounds) > 0);
const { chromium } = await import(pathToFileURL(resolve(playwright)).href);
const site = resolve(root);
const mime = { '.html': 'text/html', '.js': 'text/javascript', '.wasm': 'application/wasm', '.json': 'application/json' };
const server = createServer(async (request, response) => {
    try {
        const path = new URL(request.url, 'http://localhost').pathname;
        const file = resolve(site, path === '/' ? 'index.html' : decodeURIComponent(path.slice(1)));
        if (!file.startsWith(site + sep)) throw new Error();
        const body = await readFile(file);
        response.writeHead(200, { 'Content-Type': mime[extname(file)] ?? 'application/octet-stream' }).end(body);
    } catch { response.writeHead(404).end(); }
});
const browser = await chromium.launch({
    executablePath: executablePath || undefined,
    args: mode === 'fallback' ? ['--disable-webgl'] : [],
});
await new Promise(ready => server.listen(0, '127.0.0.1', ready));
// Check actual composited pixels after measurement. Route changes alone can succeed
// even if the GPU samples an empty texture or the Wasm compiler corrupts glyph UVs.
async function checkPreview(page) {
    const image = await page.screenshot({ scale: 'css' });
    const [button, letters] = await page.evaluate(async png => {
        const data = Uint8Array.from(atob(png), c => c.charCodeAt(0));
        const bitmap = await createImageBitmap(new Blob([data], { type: 'image/png' }));
        const ctx = new OffscreenCanvas(76, 28).getContext('2d');
        ctx.drawImage(bitmap, -745, -416);
        const rgba = ctx.getImageData(0, 0, 76, 28).data;
        let purple = 0, white = 0;
        for (let i = 0; i < rgba.length; i += 4) {
            if (rgba[i + 2] > 160 && rgba[i + 1] < 100) purple++;
            if (rgba[i] > 200 && rgba[i + 1] > 200) white++;
        }
        return [purple, white];
    }, image.toString('base64'));
    assert(button > 1500 && letters > 25, 'Expected the preview button and its text');
}

const samples = [];
try {
    for (let i = 0; i < Number(rounds); ++i) {
        const page = await browser.newPage({ viewport: { width: 1440, height: 960 }, deviceScaleFactor: Number(dpr) });
        const errors = [];
        page.on('pageerror', e => errors.push(e.message));
        page.on('console', m => { if (m.type() === 'error') errors.push(m.text()); });
        await page.addInitScript(() => {
            // Only count callbacks which actually present the application's canvas.
            const raf = window.requestAnimationFrame;
            let input, backend;
            window.readbacks = 0;
            const read = WebGL2RenderingContext.prototype.readPixels;
            WebGL2RenderingContext.prototype.readPixels = function (...args) {
                if (this.canvas.id === 'miko-app') readbacks++;
                return read.apply(this, args);
            };
            window.paints = [];
            for (const event of ['pointerup', 'wheel']) {
                window.addEventListener(event, () => { input = performance.now(); }, true);
            }
            for (const [type, method] of [[CanvasRenderingContext2D, 'putImageData'], [WebGL2RenderingContext, 'blitFramebuffer']]) {
                const call = type.prototype[method];
                type.prototype[method] = function (...args) {
                    if (this.canvas.id === 'miko-app') backend = method;
                    return call.apply(this, args);
                };
            }
            window.requestAnimationFrame = fn => raf(timestamp => {
                const start = performance.now();
                backend = null;
                fn(timestamp);
                if (backend) {
                    const end = performance.now();
                    paints.push({ backend, start, end, frame: end - start, latency: end - input, hash: location.hash });
                    input = undefined;
                }
            });
        });
        await page.goto('http://127.0.0.1:' + server.address().port);
        await page.waitForFunction(() => paints.length || document.querySelector('.miko-error'), null, { timeout: 60000 });
        assert.deepEqual(errors, []);
        await page.waitForTimeout(250);
        const first = await page.evaluate(() => paints[0]);
        assert.equal(first.backend, mode === 'webgl' ? 'blitFramebuffer' : 'putImageData');
        const clicks = [];
        for (let cycle = 0; cycle < 3; ++cycle) {
            for (const [y, route] of [[491, 'card'], [529, 'checkbox'], [149, 'accordion'], [453, '']]) {
                await page.mouse.click(85, y);
                await page.waitForFunction(hash => paints.some(p => p.hash === hash && Number.isFinite(p.latency)), '#/' + route);
                clicks.push(await page.evaluate(() => paints.findLast(p => Number.isFinite(p.latency))));
                await page.evaluate(() => { paints.length = 0; });
            }
        }
        const scroll = await page.evaluate(async () => {
            const canvas = document.getElementById('miko-app');
            const raf = () => new Promise(resolve => requestAnimationFrame(resolve));
            await raf();
            paints.length = 0;
            for (let i = 0; i < 40; ++i) {
                canvas.dispatchEvent(new WheelEvent('wheel', { clientX: 80, clientY: 450, deltaY: i < 20 ? 18 : -18 }));
                await raf();
            }
            return paints;
        });
        assert(scroll.length >= 39, 'Missing scrolling frames');
        assert.deepEqual(errors, []);
        assert.equal(await page.evaluate(() => readbacks), 0);
        samples.push({ first, clicks, scroll });
        if (i === 0) {
            await checkPreview(page);
            for (const width of [1280, 1440]) {
                await page.setViewportSize({ width, height: 960 });
                await page.waitForFunction(w => document.querySelector('#miko-app').width === w, Math.round(width * dpr));
            }
            if (mode === 'webgl') {
                await page.evaluate(async () => {
                    const canvas = document.querySelector('#miko-app');
                    const gl = canvas.getContext('webgl2');
                    if (gl.getError() !== gl.NO_ERROR) throw new Error('WebGL error before context loss');
                    const ext = gl.getExtension('WEBGL_lose_context');
                    const lost = new Promise(resolve => canvas.addEventListener('webglcontextlost', resolve, { once: true }));
                    ext.loseContext();
                    await lost;
                    paints.length = 0;
                    // Finish dispatching the cancellable loss event before requesting restoration.
                    setTimeout(() => ext.restoreContext(), 0);
                });
                await page.waitForFunction(() => paints.length > 0);
            }
            await checkPreview(page);
            assert.deepEqual(errors, []);
        }
        await page.close();
    }
} finally {
    await browser.close();
    server.close();
}
function stats(values) {
    values.sort((a, b) => a - b);
    const percentile = p => +values[Math.ceil(p * values.length) - 1].toFixed(2);
    return { n: values.length, median: percentile(.5), p95: percentile(.95) };
}
console.log(JSON.stringify({
    root, dpr, browser: browser.version(), backend: samples[0].first.backend,
    navigationToFirstPresentMs: stats(samples.map(s => s.first.end)),
    firstFrameMs: stats(samples.map(s => s.first.frame)),
    clickToPresentMs: stats(samples.flatMap(s => s.clicks.map(c => c.latency))),
    clickFrameMs: stats(samples.flatMap(s => s.clicks.map(c => c.frame))),
    scrollFrameMs: stats(samples.flatMap(s => s.scroll.map(c => c.frame))),
    scrollFps: stats(samples.map(({ scroll }) => (scroll.length - 1) * 1000 / (scroll.at(-1).end - scroll[0].end))),
}, null, 2));
