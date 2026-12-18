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
        const context = await browser.newContext({ timezoneId: 'Asia/Kolkata', viewport: { width: 1200, height: 900 } });
        const separator = cookie.indexOf('=');
        await context.addCookies([{ url, name: cookie.slice(0, separator), value: cookie.slice(separator + 1) }]);
        const page = await context.newPage();
        page.setDefaultTimeout(7500);
        await page.goto(new URL('/?q=root&region=eu&houseId=123', url).href);

        const items = page.getByRole('table', { name: 'Item search results' });
        const recipes = page.getByRole('table', { name: 'Recipe search results' });
        const rows = recipes.locator('tbody tr');
        const lookback = page.getByLabel('Lookback');
        const days = page.getByLabel('Day group');
        await items.getByRole('columnheader', { name: 'P5 spread' }).waitFor();
        await page.getByText('Loading recipe estimates…').waitFor();
        for (let attempt = 0; attempt < 75 && !existsSync(pendingQuery); attempt++) {
            await delay(100);
        }
        assert(existsSync(pendingQuery), 'The first recipe cache read did not reach the cancellation gate');
        await lookback.selectOption('SevenDays');
        await page.getByText('Recipe estimates could not be loaded.').waitFor();
        assert(await items.isVisible());
        await page.getByRole('button', { name: 'Retry prices' }).click();

        await rows.first().getByText(/Horde output/).waitFor();
        assert.match(await rows.first().innerText(), /\+900\.0%/);
        const sort = page.getByLabel('Sort recipes by');
        await sort.selectOption('name');
        await rows.first().getByText(/Alliance output/).waitFor();
        assert.match(await rows.first().innerText(), /07:00.*\+5\.0%/s);
        await sort.selectOption('roi');
        await rows.first().getByText(/Horde output/).waitFor();
        await page.getByLabel('Sort items by').selectOption('supply');
        assert.equal(await sort.inputValue(), 'roi');

        await days.selectOption('Compare');
        await recipes.getByText(/Alliance output · Weekends/).waitFor();
        await page.getByText('2026-05-04 – 2026-05-10').waitFor();
        assert.equal(await rows.count(), 4);
        assert(await items.isVisible());
        await page.setViewportSize({ width: 360, height: 780 });
        assert(await recipes.evaluate(table => table.parentElement.scrollWidth > table.parentElement.clientWidth));
        assert(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth));
        await recipes.getByRole('link', { name: 'Faction Elixir' }).first().click();
        await page.waitForURL(/\/recipe\/100\?region=eu&houseId=123$/);
        await page.getByRole('heading', { name: 'Faction Elixir', exact: true }).waitFor();
        assert.equal(await lookback.inputValue(), 'SevenDays');
        assert.equal(await days.inputValue(), 'Compare');

        await page.goto(new URL('/?q=root&region=eu&houseId=123', url).href);
        await recipes.getByText(/Alliance output · Weekends/).waitFor();
        const search = page.getByRole('searchbox', { name: 'Name' });
        await search.fill('unpriced elixir');
        await page.getByText('Matching recipes have no complete same-hour estimate for this period.').waitFor();
        await search.fill('unknown recipe');
        await page.getByText(/No recipes matched/).waitFor();
        await search.fill('root');
        await page.getByRole('combobox', { name: /^Auction house/ }).selectOption('us-123');
        await recipes.getByRole('link', { name: 'US Elixir' }).waitFor();
        await items.getByRole('link', { name: 'US Root' }).waitFor();
        assert.equal(await recipes.getByRole('link', { name: 'Faction Elixir' }).count(), 0);
        assert.equal(await recipes.getByRole('link', { name: 'US Elixir' }).getAttribute('href'), '/recipe/100?region=us&houseId=123');
    } finally {
        await browser.close();
    }
}

run().catch(error => { console.error(error); process.exitCode = 1; });
