const { chromium } = require('playwright');
const assert = require('node:assert/strict');

(async () => {
    const browser = await chromium.launch({ headless: true });
    try {
        const page = await browser.newPage({ viewport: { width: 1280, height: 800 }, permissions: ['clipboard-read','clipboard-write'] });
        page.setDefaultTimeout(8000);
        const errors = [];
        page.on('pageerror', error => errors.push(error.message));
        // Failed loads are taken from the responses, which name the resource; their console message does not.
        page.on('console', m => { if (m.type() === 'error' && !m.text().startsWith('Failed to load resource')) errors.push(m.text().slice(0, 220)); });
        // Newer SDKs make the Development page ask for hot reload settings that only exist under dotnet watch.
        page.on('response', r => { if (r.status() >= 400 && !r.url().includes('/_framework/dotnet-browser-tools/')) errors.push(r.status() + ' ' + r.url().slice(0, 220)); });
        await page.addInitScript(() => localStorage.setItem('telephony-panel-language-v2', 'pt-BR'));
        const base = 'http://127.0.0.1:5169/board';
        const id = '11111111111171118111111111111111';
        const open = async query => {
            await page.goto(base + '?preview=true&' + query);
            await page.locator('.board-tile').first().waitFor();
        };
        const filters = page.locator('#board-options');
        const picker = page.locator('.representative-filter');
        const trigger = page.locator('.board-filter-trigger');
        const owners = page.locator('.board-grid .tile-company');
        await open('q=6101');
        await trigger.click();
        await picker.locator('summary').click();
        await picker.getByRole('textbox').fill('Rede');
        await picker.getByRole('button', { name:'Buscar representante' }).click();
        await picker.getByRole('button', { name:/Rede demonstração/ }).click();
        await owners.first().waitFor({state:'attached'});
        await page.waitForURL(url => url.searchParams.get('representativeid') === id);
        assert.equal(new URL(page.url()).searchParams.get('q'), null);
        assert.equal(await owners.count(),120);
        assert.equal(await owners.nth(0).innerText(),'Rede demonstração');
        assert.equal(await owners.nth(1).innerText(),'Empresa representada');
        await picker.getByRole('button', {name:'Copiar link da carteira'}).click();
        await page.waitForFunction(expected => navigator.clipboard.readText().then(text => text === expected), base+'?representativeid='+id);
        await page.keyboard.press('Escape');
        await filters.waitFor({state:'hidden'});
        for (const section of ['trunk','queue']) {
            const area = page.locator('#board-'+section+'-region');
            assert.equal(await area.locator('.board-tile').count(),40);
            await area.locator('.sui-pagination button').last().click();
            await area.locator('.tile-title').filter({hasText:/41/}).waitFor();
            assert.equal(await area.locator('.board-tile').count(),1);
        }
        await page.locator('#board-extension-region .board-paging button').last().click();
        await page.locator('.board-grid .tile-title').filter({hasText:'999'}).waitFor();
        assert.equal(await owners.count(),2);
        await page.reload();
        await page.locator('.board-grid .tile-title').filter({hasText:'999'}).waitFor();
        await trigger.click();
        await picker.getByRole('button', {name:'Limpar representante'}).click();
        await page.waitForURL(url => !url.searchParams.has('representativeid'));
        assert.equal(await owners.count(),0);
        await open('previewaccess=multiple&representativeid='+id);
        await owners.first().waitFor();
        assert.equal(await owners.count(),120);
        await trigger.click();
        assert.equal(await picker.getByRole('textbox').count(),0);
        await picker.getByRole('button', {name:'Copiar link da carteira'}).waitFor();
        await page.keyboard.press('Escape');
        for (const width of [1280, 768, 375]) {
            await page.setViewportSize({width,height:800});
            await page.waitForTimeout(180);
            assert(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), 'Overflow at '+width);
            if (process.env.PANEL_ARTIFACT_DIR)
                await page.screenshot({path: process.env.PANEL_ARTIFACT_DIR+'/portfolio-'+width+'.png'});
        }
        await trigger.click();
        assert(await filters.evaluate(el => el.scrollWidth <= el.clientWidth+1), 'Filter overflow');
        if (process.env.PANEL_ARTIFACT_DIR) await page.screenshot({path:process.env.PANEL_ARTIFACT_DIR+'/portfolio-mobile.png'});
        // Both companies use 6001. Only the representative's observed SIP peer has this complete number.
        const scope = 'previewaccess=multiple&representativeid='+id;
        await open(scope+'&q=6001');
        assert.equal(await owners.count(),2);
        await open(scope+'&q=0004756001');
        assert.equal(await owners.count(),1);
        assert.equal(await owners.first().innerText(),'Rede demonstração');
        const sip = page.locator('.board-grid .board-tile.tone-registered');
        assert.match(await sip.locator('.tile-title').innerText(), /6001 · Recepção/);
        assert.match(await sip.locator('.tile-node').innerText(), /^SIP · 0004756001 · /);
        assert(await sip.locator('.tile-node').evaluate(el => {
            const range = document.createRange();
            range.setStart(el.firstChild,0);
            range.setEnd(el.firstChild,el.innerText.indexOf('0004756001')+10);
            return range.getBoundingClientRect().right <= el.getBoundingClientRect().right;
        }), 'Full SIP number must fit on mobile');
        await page.goto('http://127.0.0.1:5169/?preview=true&tab=extensions&'+scope+'&q=0004756001');
        const result = page.locator('.resource-list .resource-title');
        await result.filter({hasText:'0004756001'}).first().waitFor();
        assert.equal(await result.count(),1);
        assert.match(await result.innerText(), /Rede demonstração/);
        for (const query of ['previewaccess=multiple&representativeid=22222222222272228222222222222222',
            'previewaccess=single&representativeid='+id, 'representativeid=invalid', 'representativeid='+id+'&contextid='+id]) {
            await page.goto(base+'?preview=true&'+query);
            await page.locator('h2').filter({hasText:/carregar|carregado|acesso/i}).first().waitFor();
            assert.equal(await page.locator('.board-tile').count(),0);
        }
        assert.deepEqual(errors,[]);
        console.log('OK · manager, representative, isolation, clean link, reload, 3 pagers, discovery and mobile');
    } finally { await browser.close(); }
})().catch(error => { console.error(error); process.exitCode = 1; });
