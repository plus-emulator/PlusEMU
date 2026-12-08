// A page whose WebGL context was lost draws wrong pictures without an error, also after the browser restored the
// context. Chromium turns WebGL off for the rest of its life once its GPU process crashed a few times, and the
// pictures are black then. So each page keeps one WebGL context whose loss shows that the page must go.

// A handle to the WebGL context kept in the page, or null when the page has no WebGL.
export async function openGraphics(page) {
    const context = await page.evaluateHandle(() => {
        const canvas = document.createElement('canvas');
        canvas.width = canvas.height = 1;
        return canvas.getContext('webgl2') ?? canvas.getContext('webgl');
    });
    if (await graphicsWork(context)) return context;
    await context.dispose();
    return null;
}

// False once the browser took the context away or the page is gone.
export async function graphicsWork(context) {
    return context.evaluate(gl => !!gl && !gl.isContextLost()).catch(() => false);
}
