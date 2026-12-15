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
        const sort = page.getByLabel('Sort by');
        const recipes = page.locator('.recipe-list summary');
        const potion = recipes.filter({ hasText: /^Potion$/ });
        const retry = page.getByRole('button', { name: 'Retry prices' });

        await page.goto(new URL('/crafting', url).href);
        assert.equal(await house.inputValue(), 'eu-123');
        assert.equal(await profession.getAttribute('aria-expanded'), 'false');
        assert.equal(await page.locator('.estimate').count(), 0);
        await profession.click();
        await page.getByText('Loading craft estimates…').waitFor();

        await house.selectOption('eu-113');
        await profession.and(page.locator('[aria-expanded="false"]')).waitFor();
        await profession.click();
        await retry.click();
        await page.getByText('−14.5%', { exact: true }).waitFor();
        assert.deepEqual(await page.locator('.estimate dt').allTextContents(),
            ['Cost', 'Revenue', 'Profit', 'Avg volume', 'ROI']);
        assert.equal(await page.locator('.estimate dd').nth(3).textContent(), '6');
        assert.equal(await page.getByText('+42.5%', { exact: true }).count(), 0);
        await potion.click();
        const details = page.getByRole('table', { name: 'Potion ingredients and outputs' });
        const root = details.getByRole('link', { name: 'Earth Root' });
        assert.equal(await root.getAttribute('href'), '/item/1?region=eu&houseId=113');

        await house.selectOption('eu-123');
        await profession.and(page.locator('[aria-expanded="false"]')).waitFor();
        await profession.click();
        await page.getByText('+42.5%', { exact: true }).waitFor();
        assert.deepEqual(await recipes.allTextContents(), ['Additional', 'Potion']);
        await potion.click();
        assert.equal(await potion.locator('xpath=../..').locator('.estimate dd').nth(3).textContent(), '4');
        assert.equal(await root.getAttribute('href'), '/item/1?region=eu&houseId=123');
        assert.equal(await root.locator('img').getAttribute('src'), 'https://example.test/dust-eu.png');
        assert.deepEqual(await details.getByRole('columnheader').allTextContents(),
            ['Item', 'Quantity', 'P5 low', 'P5 median', 'P5 high', 'Avg volume']);
        const ingredient = details.getByRole('row').filter({ hasText: 'Earth Root' });
        const output = details.getByRole('row').filter({ hasText: 'Tonic' });
        assert.deepEqual((await ingredient.getByRole('cell').allTextContents()).map(text => text.trim()),
            ['1–3', '80c', '1s', '1s 20c', '3']);
        assert.equal(await output.getByRole('cell').last().textContent(), '4');
        await recipes.filter({ hasText: /^Additional$/ }).click();
        const otherInput = page.getByRole('row').filter({ hasText: 'Other Input' });
        assert.equal(await otherInput.getByRole('cell').last().textContent(), '0');

        await page.getByText('1–3', { exact: true }).waitFor();
        await page.getByText('Uses quantity range midpoints.', { exact: true }).waitFor();
        for (const hidden of ['Attunement', 'Unpriced', 'Price data incomplete']) {
            assert.equal(await page.getByText(hidden, { exact: true }).count(), 0);
        }
        assert.equal(await page.getByText('Horde only', { exact: true }).count(), 0);
        for (const tierName of ['Basics', 'More', 'Shared']) {
            assert.equal(await page.getByText(tierName, { exact: true }).count(), 0);
        }
        await sort.selectOption('roi');
        await recipes.first().filter({ hasText: /^Potion$/ }).waitFor();
        assert.deepEqual(await recipes.allTextContents(), ['Potion', 'Additional']);
        await root.waitFor();
        await sort.selectOption('name');
        await recipes.first().filter({ hasText: /^Additional$/ }).waitFor();
        assert.deepEqual(await recipes.allTextContents(), ['Additional', 'Potion']);

        await profession.click();
        await potion.waitFor({ state: 'detached' });
        await profession.click();
        await page.getByText('+42.5%', { exact: true }).waitFor();
    } catch (error) {
        console.error(await page?.locator('main').ariaSnapshot());
        throw error;
    } finally {
        await browser.close();
    }
}

run().catch(error => { console.error(error); process.exitCode = 1; });
