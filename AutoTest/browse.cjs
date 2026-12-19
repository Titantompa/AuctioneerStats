const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const { existsSync, readFileSync } = require('node:fs');
const { setTimeout: delay } = require('node:timers/promises');

async function run() {
    const [url, pendingQuery] = process.argv.slice(2);
    const cookie = readFileSync(0, 'utf8').trim();
    const browser = await chromium.launch({ channel: process.env.WOWAHSTATS_BROWSER_CHANNEL });
    try {
        const context = await browser.newContext({ viewport: { width: 390, height: 844 } });
        const separator = cookie.indexOf('=');
        await context.addCookies([{ url, name: cookie.slice(0, separator), value: cookie.slice(separator + 1) }]);
        const page = await context.newPage();
        page.setDefaultTimeout(7500);
        await page.goto(new URL('/browse', url).href);

        const picker = page.getByLabel('Auction house');
        const table = page.getByRole('table', { name: 'Category items' });
        const category = page.locator('summary').filter({ hasText: /Trade Goods\s+64/ });
        const herbs = page.getByRole('button', { name: 'Herbs 64' });
        const firstRange = page.getByRole('button', { name: 'A–C 30', exact: true });
        await page.getByText('Select a subclass to see its items.').waitFor();
        await picker.and(page.locator('select:enabled')).waitFor();
        assert.equal(await picker.inputValue(), 'eu-123');
        await category.click();
        await herbs.click();
        await page.getByText('Select an alphabetical range to see its items.').waitFor();
        assert.equal(await table.count(), 0);
        assert(!existsSync(pendingQuery), 'Opening the tree must not query statistics');

        await firstRange.click();
        await page.getByText('Loading item statistics…').waitFor();
        for (let attempt = 0; attempt < 75 && !existsSync(pendingQuery); attempt++)
            await delay(100);
        assert(existsSync(pendingQuery), 'Browse query did not reach the cancellation gate');
        await picker.selectOption('us-123');
        await page.getByText('Select a subclass to see its items.').waitFor();
        assert.equal(await table.count(), 0);
        assert.equal(await herbs.count(), 0);

        await picker.selectOption('eu-123');
        await category.click();
        await herbs.click();
        await firstRange.click();
        await page.getByText('Item statistics could not be loaded.').waitFor();
        await page.getByRole('button', { name: 'Retry item statistics' }).click();
        await page.getByText('30 matching items').waitFor();
        const firstItem = table.getByRole('link', { name: 'Aster 01' });
        assert.equal(await firstItem.getAttribute('href'), '/item/1?region=eu&houseId=123');
        const firstRow = table.getByRole('row').filter({ has: page.getByRole('link', { name: 'Aster 01', exact: true }) });
        assert.equal(await firstRow.locator('.currency-copper').textContent(), '30c');
        assert(await firstRow.locator('.spread-badge.high').isVisible());
        assert(await table.getByRole('row', { name: /Aster 05/ }).getByLabel('Unavailable').isVisible());

        await page.getByLabel('Sort by').selectOption('p5');
        await table.locator('tbody tr').first().getByRole('link', { name: 'Aster 04' }).waitFor();
        await page.getByLabel('Filter items').fill('ASTER 02');
        await page.getByText('1 matching item', { exact: true }).waitFor();
        assert.equal(await table.getByRole('link').count(), 1);
        await page.getByRole('button', { name: 'H 32', exact: true }).click();
        await page.getByText('32 matching items').waitFor();
        assert.equal(await firstItem.count(), 0);
        assert(await table.getByRole('link', { name: 'herb 31', exact: true }).isVisible());
        assert(await table.getByRole('link', { name: 'Herb 62' }).isVisible());
        for (const width of [390, 1280]) {
            await page.setViewportSize({ width, height: 844 });
            const layout = await page.evaluate(() => {
                const tree = document.querySelector('.browse-tree');
                const results = document.querySelector('.browse-results');
                const inset = panel => panel.querySelector('h2').getBoundingClientRect().left - panel.getBoundingClientRect().left;
                return {
                    treeInset: inset(tree),
                    resultsInset: inset(results),
                    stacked: results.getBoundingClientRect().top >= tree.getBoundingClientRect().bottom,
                    hasHorizontalOverflow: document.documentElement.scrollWidth > window.innerWidth
                };
            });
            assert(layout.treeInset >= 16 && layout.resultsInset >= 16, 'Panel headings need space from their borders');
            assert.equal(layout.stacked, width === 390);
            assert(!layout.hasHorizontalOverflow);
        }

        await picker.selectOption('eu-113');
        await page.locator('summary').filter({ hasText: /Trade Goods\s+32/ }).click();
        await page.getByRole('button', { name: 'Herbs 32' }).click();
        await page.getByRole('button', { name: 'H 32', exact: true }).waitFor();
        await page.getByText('Select an alphabetical range to see its items.').waitFor();
        assert.equal(await table.count(), 0);
    } finally {
        await browser.close();
    }
}

run().catch(error => { console.error(error); process.exitCode = 1; });
