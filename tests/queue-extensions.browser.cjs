const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const fs = require('node:fs');
(async () => {
 const browser = await chromium.launch({ headless: true });
 try {
  const page = await browser.newPage({ viewport: { width: 1440, height: 1000 } });
  const errors = []; page.on('pageerror', e => errors.push(e.message));
  await page.addInitScript(() => localStorage.setItem('telephony-panel-language-v2', 'pt-BR'));
  const url = 'http://127.0.0.1:5169/queues?preview=true&agentspreview=company';
  const card = page.locator('.queue-diagnostics'); const rows = card.locator('td[data-label="Ramal"]');
  await page.goto(url);
  await card.getByText('Escolha uma empresa ou uma fila para ver os ramais.').waitFor();
  assert.equal(await rows.count(), 0);
  assert.equal(await card.locator('.count').count(), 0, 'No false zero before a choice');
  await page.goto(url + '&contextid=11111111111141118111111111111111');
  await rows.first().waitFor();
  assert.equal(await rows.count(), 3);
  const text = await card.innerText();
  assert.match(text, /Registrado/); assert.match(text, /192\.0\.2\.7/); assert.match(text, /Sem registro encontrado/);
  assert.doesNotMatch(text, /\/0001/, 'No invented observation date');
  assert.match(await page.locator('.live-strip').innerText(), /Ramais registrados/);
  assert.match(await page.locator('.live-strip').innerText(), /1\s*\/\s*3/);
  fs.mkdirSync('.impeccable/review', { recursive: true });
  await page.screenshot({ path: '.impeccable/review/queue-extensions.png', fullPage: true });
  // Choosing a queue also names its company, without waiting for the next poll.
  await page.goto(url); await card.getByText('Escolha uma empresa').waitFor();
  await page.locator('.queue-queues .queue-tile').first().click();
  await card.getByText('Escolha uma empresa').waitFor({ state: 'detached', timeout: 3000 });
  assert.deepEqual(errors, []);
  console.log('PASS queue extensions: choice notice, registered devices as state, honest totals and queue selection');
 } finally { await browser.close(); }
})().catch(e => { console.error(e); process.exitCode = 1; });
