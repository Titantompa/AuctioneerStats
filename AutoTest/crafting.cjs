const { chromium } = require('playwright');
const assert = require('node:assert/strict');

async function run() {
    const url = process.argv[2];
    const cookie = require('node:fs').readFileSync(0, 'utf8').trim();
    const separator = cookie.indexOf('=');
    const browser = await chromium.launch({ channel: process.env.WOWAHSTATS_BROWSER_CHANNEL });
    let page;
    try {
        const context = await browser.newContext({ timezoneId: 'Asia/Kathmandu', viewport: { width: 390, height: 844 } });
        await context.addCookies([{ url, name: cookie.slice(0, separator), value: cookie.slice(separator + 1) }]);
        page = await context.newPage();
        page.on('pageerror', error => console.error(error));
        page.setDefaultTimeout(7500);
        const house = page.getByLabel('Auction house');
        const profession = page.getByRole('button', { name: 'Alchemy', exact: true });
        const sort = page.getByLabel('Sort by');
        const recipes = page.locator('.recipe-toggle');
        const potion = recipes.filter({ hasText: /^Potion$/ });
        const retry = page.getByRole('button', { name: 'Retry prices' });

        await page.goto(new URL('/crafting', url).href);
        assert.equal(await house.inputValue(), 'eu-123');
        assert.equal(await profession.getAttribute('aria-expanded'), 'false');
        assert.equal(await page.locator('.estimate').count(), 0);
        await profession.click();
        await page.getByText('Loading craft estimates…').waitFor();
        assert.equal(await profession.isDisabled(), true);
        assert.equal(await profession.getAttribute('aria-busy'), 'true');

        await house.selectOption('eu-113');
        await profession.and(page.locator('[aria-expanded="false"]')).waitFor();
        await profession.click();
        await retry.click();
        await page.getByText('−14.5%', { exact: true }).waitFor();
        assert.deepEqual(await page.locator('.estimate dt').allTextContents(),
            ['Cost', 'Revenue', 'Profit', 'Avg volume', 'ROI']);
        assert.equal(await page.locator('.estimate dd').nth(3).textContent(), '6');
        assert.equal(await page.getByText('+42.5%', { exact: true }).count(), 0);
        assert.equal(await page.locator('.recipe-items').count(), 0);
        await potion.click();
        await page.getByText('Loading ingredients and outputs…').waitFor();
        assert.equal(await potion.isDisabled(), true);
        assert.equal(await potion.getAttribute('aria-busy'), 'true');
        assert.equal(await page.locator('.recipe-items').count(), 0);
        await page.getByRole('button', { name: 'Retry details' }).click();
        const details = page.getByRole('table', { name: 'Potion ingredients and outputs' });
        const root = details.getByRole('link', { name: 'Earth Root' });
        assert.equal(await root.getAttribute('href'), '/item/1?region=eu&houseId=113');

        await house.selectOption('eu-123');
        await profession.and(page.locator('[aria-expanded="false"]')).waitFor();
        await profession.click();
        await page.getByText('+42.5%', { exact: true }).waitFor();
        assert.deepEqual(await recipes.allTextContents(), ['Additional', 'Potion']);
        assert.equal(await page.locator('.recipe-items').count(), 0);
        await potion.click();
        await root.waitFor();
        assert.equal(await page.locator('.recipe-items').count(), 1);
        assert.equal(await potion.locator('..').locator('.estimate dd').nth(3).textContent(), '4');
        assert.equal(await root.getAttribute('href'), '/item/1?region=eu&houseId=123');
        assert.equal(await root.locator('img').getAttribute('src'), 'https://example.test/dust-eu.png');
        assert.deepEqual(await details.getByRole('columnheader').allTextContents(),
            ['Item', 'Quantity', 'P5 low', 'P5 median', 'P5 high', 'Avg volume']);
        const ingredient = details.getByRole('row').filter({ hasText: 'Earth Root' });
        const output = details.getByRole('row').filter({ hasText: 'Tonic' });
        assert.deepEqual((await ingredient.getByRole('cell').allTextContents()).map(text => text.trim()),
            ['1–3', '80c', '1s (vendor est. 5c)', '1s 20c', '3']);
        assert.equal(await output.getByRole('cell').last().textContent(), '4');
        await recipes.filter({ hasText: /^Additional$/ }).click();
        const otherInput = page.getByRole('row').filter({ hasText: 'Other Input' });
        assert.equal(await otherInput.getByRole('cell').last().textContent(), '0');
        await potion.click();
        await details.waitFor({ state: 'detached' });
        await potion.click();
        await root.waitFor();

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

        const recipe = page.getByRole('link', { name: 'View recipe statistics for Potion' });
        assert.equal(await recipe.getAttribute('href'), '/recipe/100?region=eu&houseId=123');
        await recipe.click();
        const lookback = page.getByLabel('Lookback');
        const days = page.getByLabel('Day group');
        await page.getByText(/Asia\/Kathmandu|Asia\/Katmandu/).waitFor();
        await page.getByRole('status').filter({ hasText: 'Loading recipe estimates' }).waitFor();
        await lookback.selectOption('SevenDays');
        const summaries = page.locator('.recipe-day-group');
        const allDays = summaries.and(page.getByRole('region', { name: 'All days', exact: true }));
        await allDays.locator('.recipe-buys').getByText('05:00', { exact: true }).waitFor();
        await allDays.getByText('at 05:00', { exact: true }).waitFor();
        assert.equal(await page.getByRole('table').count(), 1);
        await page.getByRole('table', { name: 'Ingredients and outputs' }).waitFor();
        const chart = page.locator('.recipe-chart');
        await chart.locator('.supply-cell').first().waitFor();
        assert.equal(await chart.locator('.price-curve.median').count(), 0);
        await chart.locator('.legend').getByText('Tonic', { exact: true }).waitFor();
        assert.equal(await chart.locator('.price-curve.p5.dot[data-series="Tonic"]').evaluate(node => getComputedStyle(node).stroke),
            'rgb(251, 191, 36)');
        assert.equal(await chart.locator('.ingredient-p5[data-series="Earth Root"]').first()
            .evaluate(node => getComputedStyle(node).stroke), 'rgb(165, 243, 252)');
        await chart.locator('.roi-axis[aria-label="Same-hour ROI (%)"]').waitFor();
        assert.deepEqual(await chart.locator('.roi-curve:not(.dot)').evaluate(node => {
            const style = getComputedStyle(node);
            return [style.stroke, style.strokeDasharray];
        }), ['rgb(252, 211, 77)', '6px, 4px']);
        assert.equal(await chart.locator('.vendor-sell-back').evaluate(node => getComputedStyle(node).stroke),
            'rgb(100, 116, 139)');
        assert.match((await chart.locator('.vendor-sell-key').textContent()).trim(), /^Vendor \(1s\s+10c\)$/);
        const inspect = chart.locator('[data-intraday-plot]');
        await inspect.focus();
        for (let hour = 0; hour < 5; hour++) await inspect.press('ArrowRight');
        const tooltip = chart.locator('[data-intraday-inspection]');
        await tooltip.getByText('Local hour 05:00').waitFor();
        await tooltip.getByText(/78\.1[23]%/).waitFor();
        await inspect.press('Escape');
        await days.selectOption('Compare');
        const weekdays = summaries.and(page.getByRole('region', { name: 'Weekdays', exact: true }));
        const weekends = summaries.and(page.getByRole('region', { name: 'Weekends', exact: true }));
        await weekdays.locator('.recipe-buys').getByText('05:00', { exact: true }).waitFor();
        await weekdays.getByText('at 05:00', { exact: true }).waitFor();
        await weekends.getByText('Vendor price estimate').waitFor();
        await weekdays.getByText(/vendor est\. 5c/).waitFor();
        assert.equal(await page.getByRole('table').count(), 1);
        await chart.locator('.vendor-price[data-series="Earth Root (vendor purchase)"]').waitFor({ state: 'attached' });
        assert.equal(await page.locator('output').textContent(), '2026-05-02 – 2026-05-08');
        await page.getByRole('navigation', { name: 'Recipe markets' }).getByRole('link', { name: /113/ }).click();
        const marketItem = page.getByRole('table', { name: 'Ingredients and outputs' })
            .getByRole('link', { name: 'Earth Root' }).and(page.locator('[href="/item/1?region=eu&houseId=113"]'));
        await marketItem.waitFor();
        await weekdays.getByText('at 05:00', { exact: true }).waitFor();
        assert.equal(await lookback.inputValue(), 'SevenDays');
        assert.equal(await days.inputValue(), 'Compare');
        await marketItem.click();
        await page.getByRole('heading', { name: 'Hourly trends' }).waitFor();
        assert.equal(await lookback.inputValue(), 'SevenDays');
        assert.equal(await days.inputValue(), 'Compare');

        await page.goto(new URL('/crafting?region=kr', url).href);
        await page.getByRole('button', { name: 'Vendor Alchemy' }).click();
        await page.getByRole('link', { name: 'View recipe statistics for Linen tailoring' }).click();
        await page.getByText('Vendor sell-back estimate', { exact: true }).waitFor();
        await page.getByText('Hourly auction statistics and scan capacity are unavailable in this market.').waitFor();
        assert.equal(await chart.locator('.vendor-price').count(), 1);
        assert.equal((await chart.locator('.vendor-sell-key').textContent()).trim(), 'Vendor (20c)');
        assert.equal(await chart.locator('.supply-cell').count(), 0);
        assert.equal(await chart.locator('.roi-axis').getByText('300%').count(), 1);
        assert.equal(await page.locator('a[href^="/item/"]').count(), 0);
    } catch (error) {
        console.error(await page?.locator('main').ariaSnapshot());
        throw error;
    } finally {
        await browser.close();
    }
}

run().catch(error => { console.error(error); process.exitCode = 1; });
