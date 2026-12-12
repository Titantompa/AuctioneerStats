const { chromium } = require('playwright');
const assert = require('node:assert/strict');

async function run() {
    const url = process.argv[2];
    const cookie = require('node:fs').readFileSync(0, 'utf8').trim();
    const browser = await chromium.launch({ channel: process.env.WOWAHSTATS_BROWSER_CHANNEL });
    try {
        const sessionCookie = { url, name: cookie.split('=')[0], value: cookie.slice(cookie.indexOf('=') + 1) };
        const context = await browser.newContext({ timezoneId: 'Europe/Stockholm', viewport: { width: 1400, height: 900 } });
        await context.addCookies([sessionCookie]);
        const page = await context.newPage();
        page.setDefaultTimeout(7500);
        const item = new URL('/item/7?region=eu&houseId=123', url).href;
        const lookback = page.getByLabel('Lookback');
        const mode = page.getByLabel('Day group');
        const local = page.getByText('Europe/Stockholm', { exact: true });
        const weekday = page.getByRole('region', { name: 'Weekdays', exact: true });
        const weekend = page.getByRole('region', { name: 'Weekends', exact: true });
        const layout = page.getByLabel('Comparison layout');
        const tooltip = page.getByLabel('Chart inspection');
        const explanation = tooltip.getByRole('button', { name: 'Reading the chart' });
        await page.goto(item);
        await local.waitFor();
        await page.getByText('2026-04-10 – 2026-05-09').waitFor();
        assert.equal(await lookback.inputValue(), 'ThirtyDays');
        assert.deepEqual(await lookback.locator('option').allTextContents(), ['30d', '7d']);
        assert.equal(await mode.inputValue(), 'All');
        await mode.selectOption('Weekdays');
        await weekday.locator('.supply-cell[x="10"]').waitFor();
        await mode.selectOption('Weekends');
        await weekend.locator('.supply-cell[x="1"]').waitFor();
        assert.deepEqual((await weekend.locator('.price-tick').allTextContents()).map(text => text.trim().replace(/\s+/g, ' ')),
            ['1s 1c', '1s', '99c']);
        await mode.selectOption('Compare');
        await weekday.locator('.supply-cell[x="10"]').waitFor();
        await weekend.locator('.supply-cell[x="1"]').waitFor();
        assert.equal(await layout.inputValue(), 'SideBySide');
        assert.equal(await weekday.locator('.price-axis').innerText(), await weekend.locator('.price-axis').innerText());
        assert.equal(await weekday.locator('.hour-axis').innerText(), await weekend.locator('.hour-axis').innerText());
        const topCell = weekday.locator('.supply-cell[x="13"]');
        const bottomCell = weekend.locator('.supply-cell[x="1"]');
        assert.equal(await topCell.getAttribute('y'), '0');
        assert.equal(Number(await bottomCell.getAttribute('y')) + Number(await bottomCell.getAttribute('height')), 100);
        assert.equal(await weekday.locator('.hour-axis span').last().innerText(), '24:00');
        assert.equal((await weekday.locator('.plot-area').boundingBox()).height, 540);
        assert.equal((await weekday.boundingBox()).y, (await weekend.boundingBox()).y);
        await page.setViewportSize({ width: 540, height: 900 });
        assert.ok((await weekday.boundingBox()).y < (await weekend.boundingBox()).y);
        await page.setViewportSize({ width: 1400, height: 900 });
        assert.equal((await weekday.boundingBox()).y, (await weekend.boundingBox()).y);

        await inspectWithMouse(weekday, 10);
        await tooltip.getByText('Local hour 10:00').waitFor();
        await tooltip.getByText('Calculated P5', { exact: true }).waitFor();
        await tooltip.getByText('No listings for this hour.', { exact: true }).waitFor();
        assert.equal(await weekday.locator('.inspected-cell').getAttribute('x'), '10');
        assert.equal(await weekday.locator('.inspected-cell').getAttribute('y'), await weekend.locator('.inspected-cell').getAttribute('y'));
        const source = await weekday.locator('[data-intraday-plot]').boundingBox();
        const inspected = await tooltip.boundingBox();
        const cellCenter = { x: source.x + 10.5 * source.width / 24, y: source.y + source.height / 2 };
        assert.ok(cellCenter.x < inspected.x || cellCenter.x > inspected.x + inspected.width
            || cellCenter.y < inspected.y || cellCenter.y > inspected.y + inspected.height);
        assert.equal(await explanation.getAttribute('aria-expanded'), 'true');
        await explanation.click();
        await explanation.and(page.locator('[aria-expanded="false"]')).waitFor();
        await layout.selectOption('Stacked');
        await lookback.selectOption('SevenDays');
        await page.getByText('2026-05-03 – 2026-05-09').waitFor();
        await weekday.locator('.supply-cell[x="12"]').waitFor();
        assert.equal(await weekday.locator('.supply-cell[x="10"]').count(), 0);
        assert.match(await weekday.locator('.p5:not(.dot)').getAttribute('d'), /^M 12\.5 .* L 13\.5 /);
        assert.equal(await weekday.locator('.p5.dot').count(), 0);
        await page.reload();
        await local.waitFor();
        await weekday.locator('[data-intraday-plot]').waitFor();
        assert.equal(await mode.inputValue(), 'Compare');
        assert.equal(await lookback.inputValue(), 'SevenDays');
        assert.equal(await layout.inputValue(), 'Stacked');
        assert.ok((await weekday.boundingBox()).y < (await weekend.boundingBox()).y);
        await inspectWithMouse(weekday, 12);
        await tooltip.getByText('Local hour 12:00').waitFor();
        assert.equal(await explanation.getAttribute('aria-expanded'), 'false');
        await page.getByRole('link', { name: /Horde PVP/ }).click();
        await page.getByText('2026-05-02 – 2026-05-08').waitFor();
        assert.equal(await mode.inputValue(), 'Compare');
        await weekend.getByText('No listings for this view.').waitFor();
        assert.equal(await layout.inputValue(), 'Stacked');
        await page.addInitScript(() => { Intl.DateTimeFormat.prototype.resolvedOptions = () => ({ timeZone: 'Invalid/Zone' }); });
        await page.goto(item);
        await lookback.selectOption('ThirtyDays');
        await page.getByText('2026-04-09 – 2026-05-08').waitFor();
        assert.equal(await page.locator('.zone-badge').innerText(), 'UTC (fallback)');
        await page.getByRole('alert').getByText(/last three days/).waitFor();

        const touch = await browser.newContext({ timezoneId: 'Europe/Stockholm', viewport: { width: 540, height: 900 }, hasTouch: true });
        await touch.addCookies([sessionCookie]);
        const touchPage = await touch.newPage();
        await touchPage.goto(item);
        const target = touchPage.getByRole('region', { name: 'Weekdays', exact: true }).locator('[data-intraday-plot]');
        await target.scrollIntoViewIfNeeded();
        const bounds = await target.boundingBox();
        const x = hour => bounds.x + (hour + 0.5) * bounds.width / 24;
        const y = bounds.y + bounds.height / 2;
        await touchPage.touchscreen.tap(x(12), y);
        const details = touchPage.locator('[data-inspection="inline"]').getByLabel('Chart inspection');
        await details.getByText('Local hour 12:00').waitFor();
        const lastPlot = touchPage.locator('.plot-area').last();
        assert.ok((await details.boundingBox()).y > (await lastPlot.boundingBox()).y + (await lastPlot.boundingBox()).height);
        const cdp = await touch.newCDPSession(touchPage);
        await cdp.send('Input.dispatchTouchEvent', { type: 'touchStart', touchPoints: [{ x: x(12), y }] });
        await cdp.send('Input.dispatchTouchEvent', { type: 'touchMove', touchPoints: [{ x: x(13), y }] });
        await cdp.send('Input.dispatchTouchEvent', { type: 'touchEnd', touchPoints: [] });
        await details.getByText('Local hour 13:00').waitFor();

        await page.goto(new URL('/item/6?region=eu&houseId=123', url).href);
        await mode.selectOption('All');
        await page.getByRole('region', { name: 'All days', exact: true })
            .getByText('No listings for this view.', { exact: true }).waitFor();
        await page.getByRole('heading', { name: 'Liquidity depth' }).waitFor();
    } finally {
        await browser.close();
    }
}

async function inspectWithMouse(plot, hour) {
    const target = plot.locator('[data-intraday-plot]');
    await target.hover({ position: { x: (hour + 0.5) * (await target.boundingBox()).width / 24, y: 270 } });
}

run().catch(error => { console.error(error); process.exitCode = 1; });
