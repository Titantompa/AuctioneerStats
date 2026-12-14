const { chromium } = require('playwright');
const assert = require('node:assert/strict');

async function run() {
    const url = process.argv[2];
    const cookie = require('node:fs').readFileSync(0, 'utf8').trim();
    const browser = await chromium.launch({ channel: process.env.WOWAHSTATS_BROWSER_CHANNEL });
    try {
        const context = await browser.newContext();
        const separator = cookie.indexOf('=');
        await context.addCookies([{ url, name: cookie.slice(0, separator), value: cookie.slice(separator + 1) }]);
        const page = await context.newPage();
        page.setDefaultTimeout(7500);
        const iconUrl = 'https://example.test/dust-eu.png';
        await page.route(iconUrl, route => route.abort());

        await page.goto(new URL('/?q=dust&region=eu&houseId=123', url).href);
        const failed = await readEmptyIcon(page, 1, true);
        assert.deepEqual(failed.dimensions, [24, 24]);
        assert.equal(failed.nameColor, 'rgb(251, 113, 133)');
        assert.notEqual(failed.borderColor, failed.nameColor);

        await page.goto(new URL('/?q=dust&region=eu&houseId=113', url).href);
        const missing = await readEmptyIcon(page, 2, false);
        assert.deepEqual(missing.dimensions, failed.dimensions);
        assert.equal(missing.nameColor, 'rgb(203, 213, 225)');
        assert.notEqual(missing.borderColor, missing.nameColor);
        assert.notEqual(missing.borderColor, failed.borderColor);

        await page.goto(new URL('/item/1?region=eu&houseId=123', url).href);
        const detail = await readEmptyIcon(page, 1, true);
        assert.deepEqual(detail.dimensions, [44, 44]);
        assert.equal(detail.borderColor, failed.borderColor);
    } finally {
        await browser.close();
    }
}

async function readEmptyIcon(page, itemId, imageFailed) {
    // Read the placeholder in one browser callback across Blazor's handoff from prerendering.
    const result = await page.waitForFunction(({ itemId, imageFailed }) => {
        const badge = document.querySelector(`.wow-item-badge[data-item-id="${itemId}"]`);
        const square = badge?.querySelector('.wow-item-icon');
        const image = square?.querySelector('img');
        if (!square || (imageFailed ? !image?.hidden || image.getClientRects().length : image)) {
            return false;
        }
        const { width, height } = square.getBoundingClientRect();
        if (!width || !height) {
            return false;
        }
        return { dimensions: [width, height], borderColor: getComputedStyle(square).borderColor,
            nameColor: getComputedStyle(badge).color };
    }, { itemId, imageFailed });
    return await result.jsonValue();
}

run().catch(error => { console.error(error); process.exitCode = 1; });
