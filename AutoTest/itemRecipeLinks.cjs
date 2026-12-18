const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const { existsSync, readFileSync } = require('node:fs');
const { setTimeout: delay } = require('node:timers/promises');

async function run() {
    const url = process.argv[2];
    const pendingQuery = process.argv[3];
    const cookie = readFileSync(0, 'utf8').trim();
    const browser = await chromium.launch({ channel: process.env.WOWAHSTATS_BROWSER_CHANNEL });
    try {
        const context = await browser.newContext({ timezoneId: 'Europe/Stockholm' });
        const separator = cookie.indexOf('=');
        await context.addCookies([{ url, name: cookie.slice(0, separator), value: cookie.slice(separator + 1) }]);
        const page = await context.newPage();
        page.setDefaultTimeout(7500);
        await page.goto(new URL('/item/1?region=eu', url).href);

        const summary = page.getByRole('region', { name: 'Item analytics' });
        const related = page.getByRole('region', { name: 'Related recipes' });
        assert.equal(await related.count(), 0);
        await summary.getByRole('link', { name: /Alliance/ }).click();
        await related.getByText('Loading recipe links…').waitFor();
        for (let attempt = 0; attempt < 75 && !existsSync(pendingQuery); attempt++) {
            await delay(100);
        }
        assert(existsSync(pendingQuery), 'Item recipe lookup did not reach the cancellation gate');
        await page.getByLabel('Lookback').waitFor();
        await summary.getByRole('link', { name: /Horde/ }).click();
        await related.getByText('Recipe links could not be loaded.').waitFor();
        assert(await summary.isVisible());
        await page.getByRole('heading', { name: 'Liquidity depth' }).waitFor();
        await related.getByRole('button', { name: 'Retry recipe links' }).click();
        await related.getByText('No priced recipes produce this item.').waitFor();
        await related.getByText('No priced recipes use this item.').waitFor();
        assert.equal(await related.getByRole('link').count(), 0);

        await summary.getByRole('link', { name: /Alliance/ }).click();
        const zest = related.getByRole('link', { name: 'Zest', exact: true });
        await zest.waitFor();
        await related.getByRole('heading', { name: 'Produced by', exact: true }).waitFor();
        await related.getByRole('heading', { name: 'Used in', exact: true }).waitFor();
        assert.deepEqual((await zest.locator('..').locator('small').allTextContents()).map(label => label.trim()), ['Alliance']);
        assert(await related.evaluate(section => section.previousElementSibling.getAttribute('aria-label') === 'Item analytics'));
        const relatedLinks = await related.getByRole('link').evaluateAll(links => links.map(link => link.getAttribute('href')));
        await page.getByLabel('Lookback').selectOption('SevenDays');
        await page.getByText('2026-05-02 – 2026-05-08').waitFor();
        await page.getByLabel('Day group').selectOption('Compare');
        await page.getByRole('region', { name: 'Weekdays', exact: true }).waitFor();
        await page.getByRole('region', { name: 'Weekends', exact: true }).waitFor();
        assert.deepEqual(await related.getByRole('link').evaluateAll(links => links.map(link => link.getAttribute('href'))), relatedLinks);

        await zest.press('Enter');
        await page.waitForURL(/\/recipe\/100\?region=eu&houseId=123$/);
        const tonic = page.getByRole('link', { name: 'Alliance Tonic', exact: true }).first();
        await tonic.click();
        await page.waitForURL(/\/item\/2\?region=eu&houseId=123$/);
        await zest.waitFor();
        assert.equal(await zest.getAttribute('href'), '/recipe/100?region=eu&houseId=123');

        await page.goto(new URL('/item/2', url).href);
        await zest.waitFor();
        assert.equal(await zest.getAttribute('href'), '/recipe/100?region=eu&houseId=123');
    } finally {
        await browser.close();
    }
}

run().catch(error => { console.error(error); process.exitCode = 1; });
