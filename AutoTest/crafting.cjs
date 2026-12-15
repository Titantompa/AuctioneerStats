const { chromium } = require('playwright');
const assert = require('node:assert/strict');

async function run() {
    const url = process.argv[2];
    const cookie = require('node:fs').readFileSync(0, 'utf8').trim();
    const separator = cookie.indexOf('=');
    const browser = await chromium.launch({ channel: process.env.WOWAHSTATS_BROWSER_CHANNEL });
    let page;
    try {
        const context = await browser.newContext();
        await context.addCookies([{ url, name: cookie.slice(0, separator), value: cookie.slice(separator + 1) }]);
        page = await context.newPage();
        page.on('pageerror', error => console.error(error));
        page.setDefaultTimeout(7500);
        const house = page.getByLabel('Auction house');
        const profession = page.getByRole('button', { name: 'Alchemy', exact: true });
        const tier = page.getByRole('button', { name: 'Basics', exact: true });
        const retry = page.getByRole('button', { name: 'Retry prices' });

        await page.goto(new URL('/crafting', url).href);
        assert.equal(await house.inputValue(), 'eu-123');
        assert.equal(await profession.getAttribute('aria-expanded'), 'false');
        await profession.click();
        assert.equal(await tier.getAttribute('aria-expanded'), 'false');
        assert.equal(await page.locator('.estimate').count(), 0);
        await tier.click();
        await page.getByText('Loading craft estimates…').waitFor();

        await house.selectOption('eu-113');
        await profession.and(page.locator('[aria-expanded="false"]')).waitFor();
        await profession.click();
        await tier.click();
        await retry.click();
        await page.getByText('−14.5%', { exact: true }).waitFor();
        assert.deepEqual(await page.locator('.estimate dt').allTextContents(),
            ['Cost', 'Revenue', 'Profit', 'Average available volume', 'ROI']);
        assert.equal(await page.locator('.estimate dd').nth(3).textContent(), '6.0');
        assert.equal(await page.getByText('+42.5%', { exact: true }).count(), 0);
        await page.locator('summary').filter({ hasText: /^Potion$/ }).click();
        const root = page.getByRole('link', { name: 'Earth Root' });
        assert.equal(await root.getAttribute('href'), '/item/1?region=eu&houseId=113');

        await house.selectOption('eu-123');
        await profession.and(page.locator('[aria-expanded="false"]')).waitFor();
        await profession.click();
        await tier.click();
        await page.getByText('+42.5%', { exact: true }).waitFor();
        assert.equal(await page.locator('.estimate dd').nth(3).textContent(), '3.5');
        await page.locator('summary').filter({ hasText: /^Potion$/ }).click();
        assert.equal(await root.getAttribute('href'), '/item/1?region=eu&houseId=123');
        assert.equal(await root.locator('img').getAttribute('src'), 'https://example.test/dust-eu.png');

        await page.getByText('1–3', { exact: true }).waitFor();
        await page.getByText('Uses quantity range midpoints.', { exact: true }).waitFor();
        for (const hidden of ['Attunement', 'Unpriced', 'Price data incomplete']) {
            assert.equal(await page.getByText(hidden, { exact: true }).count(), 0);
        }
        assert.equal(await page.getByText('Horde only', { exact: true }).count(), 0);
        await tier.click();
        await page.getByRole('button', { name: 'Shared', exact: true }).click();
        await page.getByText('+42.5%', { exact: true }).waitFor();
    } catch (error) {
        console.error(await page?.locator('main').ariaSnapshot());
        throw error;
    } finally {
        await browser.close();
    }
}

run().catch(error => { console.error(error); process.exitCode = 1; });
