// Uses only the development fixture. No production contacts or authentication.
const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const path = require('node:path');

(async () => {
    const browser = await chromium.launch();
    try {
        for (const theme of ['dark', 'light']) {
            const page = await browser.newPage({ reducedMotion: 'reduce' });
            page.setDefaultTimeout(10000);
            await page.addInitScript(value => {
                localStorage.setItem('telephony-panel-language-v2', 'pt-BR');
                localStorage.setItem('telephony-panel-theme', value);
            }, theme);
            await page.goto('http://127.0.0.1:5169/board?preview=true&contactlimitpreview=true');
            const grid = page.locator(`[data-sui-theme="${theme}"] .board-grid`);
            const full = grid.locator('.board-tile').filter({ hasText: '6001 · Recepção' });
            const available = grid.locator('.board-tile').filter({ hasText: '6002 · Comercial' });
            const cgnat = grid.locator('.board-tile').filter({ hasText: '6003 · Atendimento' });
            await full.locator('.tile-contact-limit').waitFor();
            assert.equal(await page.locator('.tile-contact-limit').count(), 1);
            assert.equal(await available.locator('.tile-contact-limit').count(), 0);
            assert.equal(await cgnat.locator('.tile-contact-limit').count(), 0);
            assert.equal(await cgnat.locator('.tile-status').innerText(), await available.locator('.tile-status').innerText());
            assert.equal(await full.locator('.tile-status').innerText(), await available.locator('.tile-status').innerText());
            assert.equal(await grid.getByRole('button', { name: /Limite de contatos PJSIP atingido \(5\/5\)/ }).count(), 1);
            assert.equal(await grid.getByRole('button', { name: /Limite de contatos PJSIP atingido \(1\/1\)/ }).count(), 0);
            for (const width of [1280, 390, 320]) {
                await page.setViewportSize({ width, height: 820 });
                await page.evaluate(() => document.fonts.ready);
                const layout = await grid.evaluate(el => {
                    const gridBox = el.getBoundingClientRect();
                    const badges = [...el.querySelectorAll('.tile-contact-limit')];
                    return {
                        x: gridBox.x, y: gridBox.y, width: gridBox.width,
                        height: el.querySelectorAll('.board-card')[gridBox.width > 500 ? 7 : 5].getBoundingClientRect().bottom - gridBox.y + 4,
                        fits: el.scrollWidth <= el.clientWidth && badges.every(badge => {
                            const box = badge.getBoundingClientRect();
                            const card = badge.closest('.board-card');
                            const rect = card.getBoundingClientRect();
                            const menu = card.querySelector('.card-menu-trigger').getBoundingClientRect();
                            const node = card.querySelector('.tile-node').getBoundingClientRect();
                            return box.right <= rect.right && box.left >= node.right && box.top >= menu.bottom
                                && box.bottom <= rect.bottom && badge.scrollWidth <= badge.clientWidth;
                        })
                    };
                });
                if (process.env.SCREENSHOTS) await page.screenshot({
                    path: path.join(process.env.SCREENSHOTS, `contatos-${theme}-${width}.png`),
                    clip: { x: layout.x, y: layout.y, width: layout.width, height: layout.height }
                });
                assert.ok(layout.fits, `Contact warning must fit beside the node and below the menu at ${width}px`);
            }
            await full.locator('.tile-contact-limit').click();
            await page.locator('dialog.board-resource-dialog[open]').waitFor();
            await page.close();
        }
        console.log('PASS: contact limits, accessible labels, card actions and layout at three widths in both themes.');
    } finally {
        await browser.close();
    }
})().catch(error => { console.error(error); process.exitCode = 1; });
