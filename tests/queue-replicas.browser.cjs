const { chromium } = require('playwright');
const assert = require('node:assert/strict');
(async () => {
 const browser=await chromium.launch({headless:true});
 try {
  const page=await browser.newPage({viewport:{width:1440,height:1000}});
  const errors=[];page.on('pageerror',e=>errors.push(e.message));
  await page.addInitScript(()=>localStorage.setItem('telephony-panel-language-v2','pt-BR'));
  await page.goto('http://127.0.0.1:5169/?preview=true&tab=queues&acdpreview=replicas');
  const replicas=page.locator('details.resource',{hasText:'Homologação Sufficit'});
  await replicas.nth(1).waitFor();
  assert.equal(await replicas.count(),2,'One card per node of the same queue');
  const events=page.locator('nav.live-tabs button',{hasText:'Eventos'});
  // Re-rendering the list used to end the circuit: duplicate keys. The page stayed visible and stopped answering.
  await page.locator('nav.live-tabs button',{hasText:'Filas'}).click();
  await replicas.nth(1).locator('summary').click();
  await events.click();
  await page.locator('nav.live-tabs button.active',{hasText:'Eventos'}).waitFor({timeout:5000});
  assert.deepEqual(errors,[]);
  console.log('PASS queue replicas: one card per node and the page keeps answering');
 } finally {await browser.close();}
})().catch(e=>{console.error(e);process.exit(1)});
