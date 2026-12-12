const { chromium } = require('playwright');
const assert = require('node:assert/strict');

async function run() {
    const url = process.argv[2];
    const cookie = require('node:fs').readFileSync(0, 'utf8').trim();
    const browser = await chromium.launch({ channel: process.env.WOWAHSTATS_BROWSER_CHANNEL });
    try {
        const context = await browser.newContext({ timezoneId: 'Europe/Stockholm' });
        await context.addCookies([{ url, name: cookie.split('=')[0], value: cookie.slice(cookie.indexOf('=') + 1) }]);
        const page = await context.newPage();
        page.setDefaultTimeout(7500);
        const item = new URL('/item/7?region=eu&houseId=123', url).href;
        const lookback = page.getByLabel('Lookback');
        const mode = page.getByLabel('Day group');
        const local = page.getByText('Europe/Stockholm', { exact: true });
        await page.goto(item);
        await local.waitFor();
        await page.getByText('2026-04-10 – 2026-05-09').waitFor();
        assert.equal(await lookback.inputValue(), 'ThirtyDays');
        assert.deepEqual(await lookback.locator('option').allTextContents(), ['30d', '7d']);
        assert.equal(await mode.inputValue(), 'All');
        await mode.selectOption('Weekdays');
        await mode.selectOption('Weekends');
        await mode.selectOption('Compare');
        await lookback.selectOption('SevenDays');
        await page.getByText('2026-05-03 – 2026-05-09').waitFor();
        await page.reload();
        await local.waitFor();
        assert.equal(await mode.inputValue(), 'Compare');
        assert.equal(await lookback.inputValue(), 'SevenDays');
        await page.getByRole('link', { name: /Horde PVP/ }).click();
        await page.getByText('2026-05-02 – 2026-05-08').waitFor();
        assert.equal(await mode.inputValue(), 'Compare');
        await page.addInitScript(() => { Intl.DateTimeFormat.prototype.resolvedOptions = () => ({ timeZone: 'Invalid/Zone' }); });
        await page.goto(item);
        await lookback.selectOption('ThirtyDays');
        await page.getByText('2026-04-09 – 2026-05-08').waitFor();
        assert.equal(await page.locator('.zone-badge').innerText(), 'UTC (fallback)');
        await page.getByRole('alert').getByText(/last three days/).waitFor();
    } finally {
        await browser.close();
    }
}

run().catch(error => { console.error(error); process.exitCode = 1; });
