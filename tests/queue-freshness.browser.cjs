const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const fs = require('node:fs');
(async () => {
 const browser = await chromium.launch({ headless: true });
 try {
  const page = await browser.newPage({ viewport: { width: 1440, height: 900 } });
  const errors = []; page.on('pageerror', e => errors.push(e.message));
  await page.addInitScript(() => localStorage.setItem('telephony-panel-language-v2', 'pt-BR'));
  const url = 'http://127.0.0.1:5169/queues?preview=true'; const chip = page.locator('.queue-freshness');
  const state = async value => { await page.locator(`.queue-freshness[data-state="${value}"]`).waitFor(); return chip.innerText(); };
  fs.mkdirSync('.impeccable/review', { recursive: true });
  await page.goto(url);
  assert.match(await state('partial'), /^Parcial · atualizado há \d+ s · sem dados de apoint-voip$/);
  await page.screenshot({ path: '.impeccable/review/queue-freshness.png' });
  await page.goto(url + '&node=eveo-voip');
  assert.match(await state('live'), /^Ao vivo · atualizado há \d+ s$/);
  // The seconds move between readings and return to zero with the next one.
  const seen = new Set();
  for (let i = 0; i < 14; i++) { seen.add(Number((await chip.innerText()).match(/(\d+) s/)[1])); await page.waitForTimeout(500); }
  assert(seen.size >= 3 && Math.max(...seen) <= 7, 'Seconds since the reading: ' + [...seen]);
  await page.goto(url + '&node=apoint-voip');
  assert.equal(await state('stopped'), 'Sem atualização · nenhuma leitura recebida');
  await page.setViewportSize({ width: 390, height: 844 });
  await page.goto(url); await state('partial');
  assert(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), 'No horizontal scroll on a phone');
  // A name searched in every company cannot be answered: the page says what to do.
  await page.goto(url + '&agentspreview=company&q=recepcao');
  await page.locator('.queue-diagnostics').getByText('Escolha uma empresa ou uma fila').waitFor();
  assert.deepEqual(errors, []);
  console.log('PASS queue freshness: live, partial and stopped readings, moving seconds, phone width and search notice');
 } finally { await browser.close(); }
})().catch(e => { console.error(e); process.exitCode = 1; });
