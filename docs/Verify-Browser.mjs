// Optional QA: node docs/Verify-Browser.mjs <site-root> <base-path> <playwright-module> [browser-executable]
// The static server intentionally has no SPA fallback or ASP.NET middleware.
import { createServer } from 'node:http';
import { readFile, stat, mkdir } from 'node:fs/promises';
import { resolve, extname, sep } from 'node:path';
import { pathToFileURL } from 'node:url';
import assert from 'node:assert/strict';
import { verifyHighlighting } from './Verify-Highlighting.mjs';
import { verifySidebar } from './Verify-Sidebar.mjs';

const [siteArg, base = '/', playwrightModule, executablePath] = process.argv.slice(2);
assert(siteArg && playwrightModule, 'Supply site-root, base-path and an installed playwright-core module.');
const site = resolve(siteArg);
const { chromium } = await import(pathToFileURL(resolve(playwrightModule)).href);
const mime = { '.html': 'text/html; charset=utf-8', '.js': 'text/javascript', '.css': 'text/css', '.wasm': 'application/wasm', '.json': 'application/json', '.svg': 'image/svg+xml' };
const server = createServer(async (request, response) => {
    try {
        const url = new URL(request.url, 'http://localhost');
        if (!url.pathname.startsWith(base)) { response.writeHead(404).end(); return; }
        let file = resolve(site, decodeURIComponent(url.pathname.slice(base.length)));
        if (file !== site && !file.startsWith(site + sep)) { response.writeHead(403).end(); return; }
        if ((await stat(file)).isDirectory()) {
            if (!url.pathname.endsWith('/')) { response.writeHead(301, { Location: url.pathname + '/' }).end(); return; }
            file = resolve(file, 'index.html');
        }
        response.writeHead(200, { 'Content-Type': mime[extname(file)] ?? 'application/octet-stream' });
        response.end(await readFile(file));
    } catch { response.writeHead(404).end('Not found'); }
});
await new Promise(ready => server.listen(0, '127.0.0.1', ready));
const origin = 'http://127.0.0.1:' + server.address().port;
let browser;
try {
    browser = await chromium.launch({ headless: true, ...(executablePath ? {executablePath} : {}) });
    const page = await browser.newPage({ viewport: {width: 1440, height: 1000} });
    const errors = [];
    const wasm = [];
    page.context().on('weberror', event => errors.push(event.error().message));
    page.context().on('requestfailed', request => errors.push(request.url() + ': ' + request.failure()?.errorText));
    page.context().on('response', response => {
        if (new URL(response.url()).pathname.endsWith('.wasm')) wasm.push(response);
    });
    await page.goto(origin + base);
    await page.locator('.VPHomeHero').waitFor();
    const actions = page.locator('.VPHomeHero .actions a');
    assert.deepEqual(await actions.allTextContents(), ['Get Started', 'Live Demo', 'Showcase']);
    assert.equal(await actions.last().getAttribute('href'), 'https://chaldea.github.io/miko-apps/');
    const screenshots = resolve('artifacts/docs-browser', base === '/' ? 'root' : 'subpath');
    await mkdir(screenshots, {recursive:true});
    await page.screenshot({path:resolve(screenshots,'home.png'),fullPage:true});
    async function openNewTab(link) {
        assert.equal(await link.getAttribute('target'), '_blank');
        const destination = new URL(await link.getAttribute('href'), page.url());
        const [tab] = await Promise.all([page.waitForEvent('popup'), link.click()]);
        await tab.waitForURL(destination.href);
        assert.equal(await tab.evaluate(() => window.opener), null);
        assert.equal(page.url(), origin + base);
        return tab;
    }
    // Verify the external destination without relying on another site's availability.
    await page.context().route('https://chaldea.github.io/miko-apps/', route => route.fulfill({body: 'Showcase'}));
    const showcase = await openNewTab(actions.last());
    await showcase.close();
    const demo = await openNewTab(actions.nth(1));
    // The playground draws on a canvas; the loading overlay is removed after the first presented frame.
    await demo.locator('#miko-app').waitFor({timeout:60000});
    await demo.locator('#miko-loading').waitFor({state:'detached', timeout:120000});
    assert.equal(new URL(demo.url()).pathname, base + 'demo/');
    assert.equal(await demo.locator('#miko-loading.miko-error').count(), 0);
    assert(wasm.length > 0, 'The demo must download actual WebAssembly binaries');
    for (const response of wasm) {
        assert(response.ok(), response.url());
        assert(new URL(response.url()).pathname.startsWith(base + 'demo/_framework/'));
        assert.match(response.headers()['content-type'], /application\/wasm/);
    }
    assert.equal(await demo.locator('script[src*="assets/miko.js"]').count(), 0);
    assert.equal(await demo.locator('link[href*="assets/miko.css"]').count(), 0);
    assert.equal(await demo.evaluate(async () => (await navigator.serviceWorker.getRegistrations()).length), 0);
    await demo.screenshot({path:resolve(screenshots,'demo.png'),fullPage:true});
    await demo.reload();
    await demo.locator('#miko-loading').waitFor({state:'detached', timeout:120000});
    await demo.close();
    await page.locator('.VPHomeHero').waitFor();
    assert.equal(new URL(page.url()).pathname, base);
    const versions = JSON.parse(await readFile(resolve(site, 'versions.json'), 'utf8'));
    const dropdown = page.locator('.version-menu');
    await dropdown.locator('summary').click();
    await dropdown.locator('[aria-current="page"]').waitFor();
    assert.deepEqual(await dropdown.locator('a').allTextContents(), versions.map(entry => entry.version));
    await page.keyboard.press('Escape');
    assert(!(await dropdown.evaluate(element => element.open)));
    await verifySidebar(page, origin, base);
    // An assembled deployment includes the available routes for each release.
    const release = versions.find(entry => entry.version !== 'latest' && entry.pages);
    if (release) {
        const article = 'guide/introduction/';
        const route = release.pages.includes('zh-CN/' + article) && versions[0].pages.includes('zh-CN/' + article)
            ? 'zh-CN/' + article : article;
        await page.goto(origin + base + route);
        await dropdown.locator('summary').click();
        await dropdown.getByText(release.version, { exact: true }).click();
        const destination = release.pages.includes(route) ? route : '';
        await page.waitForURL(origin + base + release.version + '/' + destination);
        assert.equal(await dropdown.getAttribute('data-version'), release.version);
        await dropdown.locator('summary').click();
        await dropdown.locator('a', { hasText: 'latest' }).click();
        await page.waitForURL(origin + base + destination);
    }
    await page.goto(origin + base + 'guide/introduction/');
    await page.evaluate(() => document.fonts.ready);
    assert(await page.evaluate(() => document.fonts.check('16px Inter')), 'The local Inter font must load');
    assert.equal(await page.locator('.VPNavBarSearch .search-label').innerText(), 'Search');
    assert.equal(await page.locator('.social-link[aria-label="GitHub"]').count(), 1);
    assert((await page.locator('.vp-doc').innerText()).includes('🪶'), 'Supplementary Unicode must be preserved');
    assert.equal(await page.locator('.VPDocAsideOutline .level-3').count(), 0);
    const sidebarGroup = page.locator('.VPSidebar details').first();
    await sidebarGroup.locator('summary').click();
    const expanded = await sidebarGroup.evaluate(element => element.open);
    // The native details toggle event persists the state and synchronizes the mobile group asynchronously.
    await page.waitForFunction(open => document.querySelector('#mobile-nav .VPSidebarItem[data-nav-key]').open === open, expanded);
    await page.reload();
    assert.equal(await page.locator('.VPSidebar details').first().evaluate(element => element.open), expanded);
    const nav = page.locator('.VPNavBarMenu');
    assert.deepEqual(await nav.locator('a').allTextContents(), ['Guide', 'Engine API', 'Components', 'Live Demo']);
    for (const selector of ['.VPNavBarMenu', '#mobile-nav']) {
        const demoLink = page.locator(selector + ' a').filter({hasText:'Live Demo'});
        assert.equal(await demoLink.getAttribute('target'), '_blank');
        assert.equal(await demoLink.getAttribute('href'), base + 'demo/');
    }
    assert.equal(await page.locator('.VPNavBarMenu + .version-menu').count(), 1);
    const groups = await page.locator('.VPSidebar .level-0 > summary .text').allTextContents();
    assert.deepEqual(groups.slice(2, 7), ['Ionic Components', 'Miko Components', 'Charts', 'Native Capabilities', 'Publishing']);
    if (await page.locator('.language-menu').count()) {
        assert.equal(await page.locator('.version-menu + .language-menu').count(), 1);
    }
    await dropdown.locator('summary').click();
    await page.screenshot({path:resolve(screenshots,'versions.png')});
    await page.keyboard.press('Escape');
    await page.locator('#search-open').click();
    await page.locator('#search-input').fill('razor');
    await page.waitForFunction(() => document.querySelector('#search-results a'));
    assert.match(await page.locator('#search-status').innerText(), /^Found \d+ results$/);
    await page.keyboard.press('Escape');
    await page.locator('#theme-toggle').click();
    assert.equal(await page.locator('#theme-toggle').getAttribute('aria-label'), 'Switch to light theme');
    await page.locator('#theme-toggle').click();
    await page.screenshot({path:resolve(screenshots,'introduction.png')});
    await verifyHighlighting(page, origin, base, screenshots);
    await page.goto(origin + base + 'components/ionic/button/');
    await page.locator('.vp-doc').waitFor();
    assert(!(await page.locator('.vp-doc').innerText()).includes('<!-- miko:'));
    await page.screenshot({path:resolve(screenshots,'component.png'),fullPage:true});
    const missing = await fetch(origin + base + 'missing-page');
    assert.equal(missing.status, 404);
    const redirect = await fetch(origin + base + 'demo', {redirect:'manual'});
    assert.equal(redirect.status, 301);
    assert.equal(redirect.headers.get('location'), base + 'demo/');
    await page.setViewportSize({width:390,height:844});
    await page.goto(origin + base + 'guide/introduction/');
    assert(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth + 1), 'Document must fit mobile viewport');
    await page.locator('#menu-toggle').click();
    assert(await page.locator('#mobile-nav').isVisible());
    await page.keyboard.press('Escape');
    assert(!(await page.locator('#mobile-nav').isVisible()));
    await page.screenshot({path:resolve(screenshots,'introduction-mobile.png')});
    await page.goto(origin + base);
    assert(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth + 1), 'Homepage must fit mobile viewport');
    await page.screenshot({path:resolve(screenshots,'home-mobile.png'),fullPage:true});
    assert.deepEqual(errors, []);
    console.log(JSON.stringify({base, wasmResponses:wasm.length, browserErrors:errors, screenshots, result:'passed'}));
} finally {
    await browser?.close();
    await new Promise(done => server.close(done));
}
