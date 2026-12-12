const assert = require('node:assert/strict');

// Endpoint rules can replace the operator trunk. Catalogue entries are independent.
async function assertPreviewTrunks(page, operator = 'Operadora · saída') {
    const titles = page.locator('.board-trunks .board-tile .tile-title strong');
    await titles.first().waitFor();
    assert.deepEqual((await titles.allTextContents()).sort(), [
        operator,
        'DID · 551140001234 · Recepção',
        'DID · 551140005678 · Linha antiga',
        'WhatsApp · +5511999991234 · Comercial',
    ].sort());
}

module.exports = { assertPreviewTrunks };
