import assert from 'node:assert/strict';
import test from 'node:test';
import { chromium } from 'playwright';
import { graphicsWork, openGraphics } from './graphics.mjs';

// These tests need the browser of "npx playwright install chromium".
const installed = await chromium.launch({ headless: true }).then(browser => browser.close().then(() => true), () => false);
const skip = installed ? false : 'Chromium is not installed';
const SOFTWARE_WEBGL = ['--use-gl=angle', '--use-angle=swiftshader', '--enable-unsafe-swiftshader'];

async function withPage(args, check) {
    const browser = await chromium.launch({ headless: true, args });
    try { await check(await browser.newPage()); }
    finally { await browser.close(); }
}

test('a page with WebGL can draw', { skip }, () => withPage(SOFTWARE_WEBGL, async page => {
    const context = await openGraphics(page);
    assert.ok(context);
    assert.equal(await graphicsWork(context), true);
}));

test('a page in a browser without WebGL cannot draw', { skip }, () => withPage(['--disable-3d-apis'], async page => {
    assert.equal(await openGraphics(page), null);
}));

test('a page whose WebGL context was taken away cannot draw any more', { skip }, () => withPage(SOFTWARE_WEBGL, async page => {
    const context = await openGraphics(page);
    await context.evaluate(gl => gl.getExtension('WEBGL_lose_context').loseContext());
    assert.equal(await graphicsWork(context), false);
}));

test('a page that lost its WebGL context stays unable to draw when the browser offers it back', { skip }, () => withPage(SOFTWARE_WEBGL, async page => {
    const context = await openGraphics(page);
    await context.evaluate(async gl => {
        const loss = gl.getExtension('WEBGL_lose_context');
        const lost = new Promise(done => gl.canvas.addEventListener('webglcontextlost', done, { once: true }));
        loss.loseContext();
        await lost;
        // The browser allows a restore only after the loss event has ended.
        await new Promise(done => setTimeout(done));
        loss.restoreContext();
        await new Promise(done => setTimeout(done, 250));
    });
    assert.equal(await graphicsWork(context), false);
}));

test('a closed page cannot draw', { skip }, () => withPage(SOFTWARE_WEBGL, async page => {
    const context = await openGraphics(page);
    await page.close();
    assert.equal(await graphicsWork(context), false);
}));
