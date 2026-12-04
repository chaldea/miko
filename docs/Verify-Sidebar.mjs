import assert from 'node:assert/strict';

// ISSUE-174: changing the article must leave the scrolled desktop sidebar in place.
export async function verifySidebar(page, origin, base) {
    const firstUrl = origin + base + 'guide/introduction/';
    const lastUrl = origin + base + 'guide/known-limitations/';
    await page.goto(firstUrl);
    await page.evaluate(() => document.fonts.ready);
    const articlePosition = await page.evaluate(() => {
        window.scrollTo({top: 400, behavior: 'instant'});
        return window.scrollY;
    });
    const scrollToBottom = element => {
        element.scrollTop = element.scrollHeight;
        return element.scrollTop;
    };
    const sidebar = page.locator('.VPSidebar');
    const position = await sidebar.evaluate(scrollToBottom);
    assert(position > 0, 'The test requires a scrollable sidebar');
    const initialDocument = await page.evaluate(() => performance.timeOrigin);
    await sidebar.getByRole('link', {name: 'Known Limitations', exact: true}).click();
    await page.waitForURL(lastUrl);
    await page.locator('.vp-doc h1#known-limitations').waitFor();
    assert.equal(await sidebar.evaluate(element => element.scrollTop), position, 'Sidebar scroll position');
    assert.equal(await page.evaluate(() => performance.timeOrigin), initialDocument, 'Same browser document');
    assert.equal(await sidebar.locator('[aria-current="page"]').getAttribute('href'), new URL(lastUrl).pathname);
    assert.equal(await page.title(), 'Known Limitations | Miko');
    await page.waitForFunction(() => window.scrollY === 0);

    await page.goBack();
    await page.waitForURL(firstUrl);
    await page.locator('.vp-doc h1').filter({hasText: 'Miko'}).waitFor();
    await page.waitForFunction(top => window.scrollY === top, articlePosition);
    await page.goForward();
    await page.waitForURL(lastUrl);
    await page.locator('.vp-doc h1#known-limitations').waitFor();
    assert.equal(await sidebar.evaluate(element => element.scrollTop), position);

    await sidebar.getByRole('link', {name: 'MCP Server', exact: true}).click();
    await page.locator('.language-csharp code[data-highlighted="shiki"]').first().waitFor();
    assert.equal(await sidebar.evaluate(element => element.scrollTop), position);
    assert.equal(await page.evaluate(() => performance.timeOrigin), initialDocument);

    const legacy = await page.context().browser().newPage({viewport: page.viewportSize()});
    try {
        await legacy.addInitScript(() => Object.defineProperty(window, 'navigation', {value: undefined}));
        await legacy.goto(firstUrl);
        await legacy.evaluate(() => document.fonts.ready);
        const legacySidebar = legacy.locator('.VPSidebar');
        const offset = await legacySidebar.evaluate(scrollToBottom);
        await legacySidebar.getByRole('link', {name: 'Known Limitations', exact: true}).click();
        await legacy.waitForURL(lastUrl);
        assert.equal(await legacySidebar.evaluate(element => element.scrollTop), offset);
    } finally {
        await legacy.close();
    }
}
