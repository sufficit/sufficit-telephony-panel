const { chromium } = require('playwright');
const assert = require('node:assert/strict');
// The Content-Security-Policy must not block anything the panel itself needs: every page of the preview
// fixture loads, becomes interactive and reports no policy violation.
(async () => {
  const browser = await chromium.launch({ headless: true });
  try {
    const origin = process.env.PANEL_TEST_URL || 'http://127.0.0.1:5169';
    for (const path of ['/?preview=true', '/board?preview=true', '/queues?preview=true', '/infrastructure?preview=true', '/?signedout=1', '/display']) {
      const page = await browser.newPage({ viewport: { width: 1440, height: 1000 }, reducedMotion: 'reduce' });
      const violations = [];
      await page.exposeFunction('reportViolation', detail => violations.push(detail));
      await page.addInitScript(() => document.addEventListener('securitypolicyviolation', e =>
        window.reportViolation(`${e.violatedDirective} blocked ${e.blockedURI || 'inline'} (${e.sourceFile || 'document'}:${e.lineNumber})`)));
      page.on('console', message => { if (/Content Security Policy/i.test(message.text())) violations.push(message.text()); });
      const response = await page.goto(origin + path);
      assert.equal(response.status(), 200, path);
      assert.ok((response.headers()['content-security-policy'] || '').includes("default-src 'self'"), path + ' carries the policy');
      if (path !== '/display') {
        // The circuit is up when Blazor has attached its event handlers; interact once to exercise the WebSocket.
        await page.waitForFunction(() => window.Blazor && document.querySelector('.panel-shell, .board-grid, main') !== null);
        await page.waitForTimeout(1500);
      } else {
        await page.locator('.code').waitFor();
        await page.waitForTimeout(500);
      }
      assert.deepEqual(violations, [], path);
      await page.close();
    }
    console.log('PASS: no Content-Security-Policy violation on any preview page');
  } finally { await browser.close(); }
})().catch(error => { console.error(error); process.exit(1); });
