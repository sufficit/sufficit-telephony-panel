const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const { assertPreviewTrunks } = require('./board-preview.cjs');
const fs = require('node:fs');

async function assertExtensionColors(page, theme) {
    const grid = page.locator(`[data-sui-theme="${theme}"] .board-grid`);
    await grid.locator('.tone-registered').first().waitFor();
    const [unknown, registered, online] = await grid.evaluate(element => {
        // Normalize color-mix() results to 8-bit sRGB, regardless of CSS serialization.
        const context = document.createElement('canvas').getContext('2d');
        return ['unknown', 'registered', 'online'].map(tone => {
            const tile = element.querySelector('.tone-' + tone);
            context.fillStyle = getComputedStyle(tile).backgroundColor;
            context.fillRect(0, 0, 1, 1);
            const [red, green, blue] = context.getImageData(0, 0, 1, 1).data;
            return {
                green: green - Math.max(red, blue),
                check: getComputedStyle(tile.querySelector('.tile-dot'), '::before').content !== 'none',
                label: tile.querySelector('.tile-status').innerText
            };
        });
    });
    assert(unknown.green <= 0, 'Missing evidence stays neutral');
    assert(registered.green >= 12, 'Registration must be visible across the card, beyond a subtle tint');
    assert(online.green > registered.green, 'Confirmed reachability has the strongest green');
    assert.deepEqual([unknown.check, registered.check, online.check], [false, false, true]);
    assert.equal(new Set([unknown.label, registered.label, online.label]).size, 3);
}

(async () => {
    const browser = await chromium.launch({ headless: true });
    try {
        const page = await browser.newPage({ viewport: { width: 1977, height: 1043 }, reducedMotion: 'reduce' });
        const errors = [];
        const filters = async () => { if (!(await page.locator('#board-options').isVisible())) await page.locator('.board-filter-trigger').click(); };
        const lists = async () => { await page.getByRole('link', { name: 'Telefonia ao vivo', exact: true }).click(); await page.locator('.live-tabs').waitFor(); };
        const board = async () => { await page.getByRole('link', { name: 'Mesa de operação', exact: true }).click(); await page.locator('.board-grid').waitFor(); };
        page.on('pageerror', e => errors.push(e.message));
        await page.addInitScript(() => {
            localStorage.setItem('telephony-panel-language-v2', 'pt-BR');
            localStorage.setItem('telephony-panel-theme', 'light');
        });
        await page.goto('http://127.0.0.1:5169/?preview=true');
        await page.locator('.board-grid .board-tile').first().waitFor();
        assert.equal(await page.locator('.board-grid .board-tile').count(), 75);
        await assertPreviewTrunks(page);
        assert.equal(await page.locator('#board-active').count(), 0, 'No duplicate channel section');
        const channelsOnly = page.getByRole('button', { name: 'Só com canais observados', exact: true });
        await filters();
        assert.equal(await channelsOnly.getAttribute('aria-pressed'), 'false', 'All resources shown by default');
        await channelsOnly.focus(); await channelsOnly.press('Space');
        await page.waitForFunction(() => document.querySelectorAll('.board-grid .board-tile').length === 1);
        assert.equal(await channelsOnly.getAttribute('aria-pressed'), 'true');
        assert.equal(await page.locator('.board-trunks .board-tile').count(), 0);
        assert.equal(await page.locator('.board-queues .board-tile').count(), 1, 'Waiting queue callers remain visible with the observed-channel filter');
        await page.getByRole('textbox', { name: 'Filtrar recursos' }).fill('6101');
        await page.waitForFunction(() => document.querySelectorAll('.board-tile').length === 0);
        await page.getByRole('textbox', { name: 'Filtrar recursos' }).fill('');
        await page.waitForFunction(() => document.querySelectorAll('.board-grid .board-tile').length === 1);
        await lists(); await page.getByRole('button', { name: /^Canais / }).click();
        await page.locator('.live-table tbody tr').first().waitFor();
        assert.equal(await page.locator('.live-table tbody tr').count(), 4, 'Board filter does not hide diagnostic channels');
        await board(); await filters();
        assert.equal(await channelsOnly.getAttribute('aria-pressed'), 'true', 'Filter survives tab switch');
        await channelsOnly.click();
        await page.waitForFunction(() => document.querySelectorAll('.board-grid .board-tile').length === 75);
        await assertPreviewTrunks(page);
        assert.equal(await page.locator('.board-queues .board-tile').count(), 1);
        assert.equal(await page.locator('.board-grid .board-tile').filter({ hasText: 'Local/' }).count(), 0, 'Technical channels are not extension tiles');
        await lists(); await page.getByRole('button', { name: /^Ramais e endpoints/ }).click();
        assert.equal(await page.locator('.resource').filter({ hasText: 'Local/' }).count(), 0, 'Manager endpoint tab also excludes Local cards');
        await page.getByRole('button', { name: /^Canais / }).click();
        await page.locator('.live-table tbody tr').first().waitFor();
        assert.equal(await page.locator('.live-table tbody tr').filter({ hasText: 'Local/' }).count(), 2, 'Both internal channel legs remain diagnosable');
        await board();
        fs.mkdirSync('.impeccable/review', { recursive: true });
        await page.screenshot({ path: '.impeccable/review/board-user-1977.png', fullPage: true });
        await assertExtensionColors(page, 'light');
        await page.setViewportSize({ width: 1440, height: 1100 });
        await page.screenshot({ path: '.impeccable/review/board-desktop.png', fullPage: true });
        const first = page.locator('.board-grid .board-tile').first();
        await first.focus(); await page.keyboard.press('Enter');
        const dialog = page.getByRole('dialog');
        await dialog.waitFor();
        assert(await dialog.evaluate(el => el.contains(document.activeElement)), 'Details open in a focused popup');
        await dialog.getByRole('button', { name: 'Fechar detalhes', exact: true }).click();
        await dialog.waitFor({ state: 'detached' });
        await filters();
        const filter = page.getByRole('textbox', { name: 'Filtrar recursos' });
        await filter.fill('6101');
        await page.waitForFunction(() => document.querySelectorAll('.board-grid .board-tile').length === 1);
        await filter.fill('missing-endpoint');
        await page.getByText('Nenhum ramal ou endpoint corresponde aos filtros.', { exact: true }).waitFor();
        await filter.fill('');
        await page.waitForFunction(() => document.querySelectorAll('.board-grid .board-tile').length === 75);
        await page.getByRole('button', { name: 'Tema escuro', exact: true }).click();
        await page.getByRole('button', { name: 'Tema claro', exact: true }).waitFor();
        await assertExtensionColors(page, 'dark');
        await page.screenshot({ path: '.impeccable/review/board-dark.png', fullPage: true });
        await page.setViewportSize({ width: 390, height: 844 });
        await page.screenshot({ path: '.impeccable/review/board-mobile.png', fullPage: true });
        assert(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth), 'No mobile page overflow');
        assert.equal(errors.length, 0, errors.join('\n'));
        await filters(); await channelsOnly.click();
        await page.waitForFunction(() => document.querySelectorAll('.board-grid .board-tile').length === 1);
        await page.screenshot({ path: '.impeccable/review/board-mobile-filter.png', fullPage: true });
        assert(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth), 'No mobile filter overflow');
        console.log('PASS operator board: channel toggle, no duplicate rail, diagnostic isolation, keyboard, composed filters, desktop/dark/mobile');
    } finally { await browser.close(); }
})().catch(e => { console.error(e); process.exitCode = 1; });
