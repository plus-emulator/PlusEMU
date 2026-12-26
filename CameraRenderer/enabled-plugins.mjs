import { readFile, stat } from 'node:fs/promises';
import stripJsonComments from 'strip-json-comments';

const KEY = 'plugins.enabled';

// Only plugins in `plugins.enabled` draw in photos. A changed file counts from the next photo. A file that is
// missing or half written keeps its last list.
export function createEnabledPlugins(files) {
    const known = files.map(file => ({ file, version: null, list: undefined }));

    async function refresh(entry) {
        try {
            const { mtimeMs, size } = await stat(entry.file);
            const version = `${mtimeMs}:${size}`;
            if (version === entry.version) return;
            entry.list = JSON.parse(stripJsonComments(await readFile(entry.file, 'utf8')))[KEY];
            entry.version = version;
        } catch (error) {
            console.error(`Camera cannot read ${KEY} from ${entry.file}: ${error.message}`);
        }
    }

    return async plugins => {
        if (!plugins?.length) return plugins;
        await Promise.all(known.map(refresh));
        const list = known.findLast(entry => entry.list !== undefined)?.list;
        return plugins.filter(plugin => Array.isArray(list) && list.includes(plugin.id));
    };
}
