const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const fs = require('node:fs');
(async () => {
 const browser = await chromium.launch({headless:true});
 try {
  const page = await browser.newPage({viewport:{width:1440,height:1000}});
  await page.addInitScript(() => localStorage.setItem('telephony-panel-language-v2','pt-BR'));
  const errors=[]; page.on('pageerror',e=>errors.push(e.message));
  const base='http://127.0.0.1:5169/board?preview=true&acdpreview=waiting';
  const region=page.locator('#board-queue-region');
  await page.addInitScript(() => {
   const states = window.queueStartupStates = [];
   const bounds = element => {
    const { width, height, top } = element.getBoundingClientRect();
    return { width, height, top };
   };
   new MutationObserver(() => {
    const region = document.getElementById('board-queue-region');
    if (!region || region.querySelector('.board-tile')) return;
    const total = region.querySelector('.board-totals');
    const status = region.querySelector('[role="status"]');
    const grid = region.querySelector('.board-queues');
    const style = getComputedStyle(grid);
    const state = { busy: grid.getAttribute('aria-busy'), total: total?.textContent.trim(),
     tooltip: total?.getAttribute('title'), status: status?.textContent.trim(), statusWidth: status?.getBoundingClientRect().width,
     placeholder: Boolean(region.querySelector('.sui-skeleton-loader[aria-hidden="true"]')),
     availableWidth: grid.clientWidth - parseFloat(style.paddingLeft) - parseFloat(style.paddingRight),
     gap: parseFloat(style.rowGap),
     dimensions: Array.from(region.querySelectorAll('.sui-skeleton'), bounds),
     empty: Boolean(region.querySelector('.board-empty:not([role])')) };
    if (JSON.stringify(states.at(-1)) !== JSON.stringify(state)) states.push(state);
   }).observe(document, { childList: true, subtree: true, attributes: true, characterData: true });
  });
  await page.goto(base+'&queuesummarypreview=partial');
  await region.locator('.board-tile').first().waitFor();
  const startup = await page.evaluate(() => window.queueStartupStates);
  assert(startup.length > 0, 'queue section renders before the first result');
  assert(startup.every(state => state.busy === 'true' && state.total === '—' && state.tooltip === null &&
    state.status === 'Carregando filas…' && state.statusWidth === 1 && state.placeholder && !state.empty),
   `Queue startup displayed a result before loading completed: ${JSON.stringify(startup)}`);
  assert.equal(await region.locator('.board-queues').getAttribute('aria-busy'), null);
  assert.equal((await region.locator('.board-totals').innerText()).trim(),'— / 2');
  assert.doesNotMatch(await region.innerText(), /Filas sem estado atual|Total em espera indisponível/);
  assert.match(await region.locator('.board-totals').getAttribute('title'), /Total em espera indisponível/);
  assert.match(await region.locator('.board-tile').first().innerText(), /Homologação Sufficit/);
  assert.equal(await region.locator('.board-tile').count(),3);
  assert.match(await region.locator('.board-tile').last().innerText(),/0000006500/);
  const queue = region.locator('.board-tile').filter({hasText:'Homologação Sufficit'});
  assert.equal(await queue.count(),1);
  assert.match(await queue.innerText(), /2 aguardando/);
  assert.match(await queue.innerText(), /6007/);
  assert.match(await queue.innerText(), /6008/);
  assert.equal(await queue.locator('.tile-node').count(),0);
  await queue.click();
  const dialog=page.getByRole('dialog'); await dialog.waitFor();
  assert.match(await dialog.innerText(),/11111111-1111-7111-8111-111111116599/);
  assert.equal(await dialog.locator('tbody tr').count(),2);
  assert.match(await dialog.innerText(), /SIP\/0000006007-000000ef/);
  assert.match(await dialog.innerText(), /SIP\/0000006008-000000ee/);
  assert.match(await dialog.innerText(),/google-voip/);
  assert.match(await dialog.innerText(),/apoint-voip/);
  assert.match(await dialog.getByRole('link',{name:'Gerenciar esta fila no Blazor'}).getAttribute('href'), /queueid=11111111111171118111111111116599/);
  await page.keyboard.press('Escape'); await dialog.waitFor({state:'detached'});
  await page.goto(base+'&queuesummarypreview=partial&node=apoint-voip');
  await region.locator('.board-tile').first().waitFor();
  assert.equal(await region.locator('.board-tile').count(),1);
  assert.match(await region.locator('.board-tile').innerText(), /1 aguardando/);
  assert.match(await region.locator('.board-tile').innerText(), /6008/);
  assert.doesNotMatch(await region.locator('.board-tile').innerText(), /6007/);
  await page.goto(base+'&queuesummarypreview=partial'); await queue.waitFor();
  fs.mkdirSync('.impeccable/review',{recursive:true});
  await region.screenshot({path:'.impeccable/review/queue-summary-desktop.png'});
  await page.setViewportSize({width:390,height:844});
  await region.scrollIntoViewIfNeeded();
  assert(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth));
  await page.screenshot({path:'.impeccable/review/queue-summary-mobile.png'});
  await page.goto(base+'&queuesummarypreview=partial&contextid=11111111111171118111111111111111');
  await region.locator('.board-tile').first().waitFor();
  assert.match(await region.locator('.board-tile').first().innerText(), /Atendimento geral/);
  await page.goto(base); await region.locator('.board-tile').first().waitFor();
  assert.match(await region.locator('.board-totals').innerText(),/^\d+ \/ 2$/);
  assert.equal(await region.getByRole('status').count(),0);
  await page.goto(base+'&q=no-matching-queue-fixture');
  await region.getByText('Nenhuma fila observada ou lembrada com estes filtros.').waitFor();
  assert.equal((await region.locator('.board-totals').innerText()).trim(),'0 / 0');
  await page.goto(base+'&queuesummarypreview=partial&q=no-matching-queue-fixture');
  await region.getByText('Dados das filas indisponíveis.').waitFor();
  assert.equal((await region.locator('.board-totals').innerText()).trim(),'—');
  for (const viewport of [{width:1440,height:1000}, {width:390,height:844}]) {
   await page.setViewportSize(viewport);
   await page.goto(base.replace('acdpreview=waiting','acdpreview=empty')+'&contextid=11111111111171118111111111111111');
   await queue.waitFor();
   const card = await queue.boundingBox();
   const { dimensions: placeholders, availableWidth, gap } = await page.evaluate(() => window.queueStartupStates[0]);
   assert.equal(placeholders?.length, 3);
   for (const placeholder of placeholders) {
    assert(Math.abs(placeholder.width - availableWidth) <= 1 && Math.abs(placeholder.height - card.height) <= 1,
     `Queue placeholder must match the idle card at ${viewport.width}px: ${JSON.stringify({placeholder, card})}`);
   }
   assert(Math.abs(placeholders[1].top - placeholders[0].top - card.height - gap) <= 1, 'Queue placeholder uses the card gap');
  }
  assert.deepEqual(errors,[]);
  console.log('PASS queue summary: partial coverage, distinct native replicas, retained history, current-first order, complete coverage and mobile overflow');
 } finally {await browser.close();}
})().catch(e=>{console.error(e);process.exitCode=1;});
