// Chromium turns WebGL off for the rest of its life once its GPU process crashed a few times. A page then draws
// black pictures without an error, so each page keeps one WebGL context whose loss shows it.

// A handle to the WebGL context kept in the page, or null when the page has no WebGL.
export async function openGraphics(page) {
    throw new Error('Not implemented');
}

// False once the browser took the context away.
export async function graphicsWork(context) {
    throw new Error('Not implemented');
}
