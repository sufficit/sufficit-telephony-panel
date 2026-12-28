// Development-only fixture: why an extension did not ring in a queue. No real calls.
const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const path = require('node:path');
(async () => {
  const browser = await chromium.launch({ headless: true });
  try {
    const page = await browser.newPage({ viewport: { width: 1280, height: 900 }, reducedMotion: 'reduce' });
    page.setDefaultTimeout(15000);
    await page.addInitScript(() => localStorage.setItem('telephony-panel-language-v2', 'pt-BR'));
    const errors = []; page.on('pageerror', e => errors.push(e.message));
    const shot = name => process.env.SCREENSHOTS ? page.screenshot({ path: path.join(process.env.SCREENSHOTS, name) }) : null;
    await page.goto('http://127.0.0.1:5169/board?preview=true');
    await page.locator('.board-grid .board-tile').filter({ hasText: 'Hugo' }).first().click();
    const dialog = page.locator('dialog.board-resource-dialog');
    await dialog.getByRole('tab', { name: 'Filas', exact: true }).click();
    const rows = dialog.locator('.endpoint-absences tbody tr');
    await rows.first().waitFor();
    assert.equal(await rows.count(), 2);
    assert.match(await rows.first().innerText(), /Sem retorno registrado/, 'Newest period first, still open');
    assert.match(await rows.nth(1).innerText(), /1 h 0 min/);
    await shot('ausencias-desktop.png');
    await page.setViewportSize({ width: 360, height: 780 });
    assert(await dialog.evaluate(e => e.scrollWidth <= e.clientWidth), 'No horizontal overflow on a phone');
    await shot('ausencias-celular.png');

    await page.setViewportSize({ width: 1280, height: 900 });
    await page.goto('http://127.0.0.1:5169/queues?preview=true');
    await page.locator('details.queue-history > summary').click();
    const history = page.locator('.queue-call-diagnostics');
    const time = history.getByLabel('Horário da chamada (opcional)');
    await time.fill('2020-01-01T10:00'); await time.press('Tab');
    await history.getByRole('button', { name: 'Consultar chamadas' }).click();
    await history.getByText('Escolha um horário dos últimos 7 dias.').waitFor();
    await time.fill(''); await time.press('Tab');
    await history.getByRole('button', { name: 'Consultar chamadas' }).click();
    await history.getByRole('button', { name: 'Ver linha do tempo' }).click();
    const line = history.locator('.queue-call-timeline li').filter({ hasText: 'Ramal não chamado' });
    await line.waitFor();
    assert.match(await line.innerText(), /6020/);
    assert.match(await line.innerText(), /Sem aparelho registrado/);
    await line.scrollIntoViewIfNeeded(); await shot('linha-do-tempo.png');
    assert.deepEqual(errors, []);
    console.log('PASS: extension absences, narrow layout, call time validation and skipped extension in the timeline');
  } finally { await browser.close(); }
})().catch(e => { console.error(e); process.exitCode = 1; });
