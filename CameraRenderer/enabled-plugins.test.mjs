import assert from 'node:assert/strict';
import { mkdtemp, rm, utimes, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import test from 'node:test';
import { createEnabledPlugins } from './enabled-plugins.mjs';

async function withFile(check) {
    const folder = await mkdtemp(join(tmpdir(), 'camera-plugins-'));
    const file = join(folder, 'ui-config.json');
    let minute = 0;
    const save = async text => { await writeFile(file, text); await utimes(file, 0, ++minute * 60); };
    try { await check(createEnabledPlugins([join(folder, 'missing.json'), file]), save); }
    finally { await rm(folder, { recursive: true }); }
}

const drawings = [{ id: 'lampglow', data: {} }, { id: 'fishing', data: {} }];
const ids = plugins => plugins.map(plugin => plugin.id);

test('only the plugins of the client configuration draw in a photo', () => withFile(async (enabled, save) => {
    await save('{ /* comment */ "plugins.enabled": ["lampglow"] }');
    assert.deepEqual(ids(await enabled(drawings)), ['lampglow']);
}));

test('a change of the configuration counts for the next photo', () => withFile(async (enabled, save) => {
    await save('{ "plugins.enabled": [] }');
    assert.deepEqual(await enabled(drawings), []);
    await save('{ "plugins.enabled": ["fishing"] }');
    assert.deepEqual(ids(await enabled(drawings)), ['fishing']);
}));

test('without a list every plugin that runs draws in a photo', () => withFile(async (enabled, save) => {
    await save('{ "camera.url": "/camera/" }');
    assert.deepEqual(ids(await enabled(drawings)), ['lampglow', 'fishing']);
}));

test('a file that cannot be read now keeps the last list', () => withFile(async (enabled, save) => {
    await save('{ "plugins.enabled": ["lampglow"] }');
    await enabled(drawings);
    await save('{ "plugins.enabled": [');
    assert.deepEqual(ids(await enabled(drawings)), ['lampglow']);
}));

test('a photo without plugin drawings reads no file', async () => {
    assert.equal(await createEnabledPlugins(['/does/not/exist'])(undefined), undefined);
});
