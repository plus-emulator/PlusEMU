import { createAssetCache } from './asset-cache.mjs';
import { imageType } from './ad-images.mjs';

const KEEP_MS = 10 * 60 * 1000;
const PLACE = '%badgename%';
const BADGE = /^[A-Za-z0-9_-]{1,64}$/;

function resolved(configuration, key) {
    let value = configuration[key];
    for (let depth = 0; depth < 5 && typeof value === 'string' && value.includes('${'); depth++) value = value.replace(/\$\{([^}]+)\}/g, (_, name) => configuration[name] ?? '');
    return typeof value === 'string' ? value : '';
}

// The page asks this service for a badge by its code. Only the hotel's configuration says where badges are, so a
// scene cannot choose an address. `file` reads from the image folder, `download` from the hotel's image address.
export function createBadgeImages({ configuration, origin, file, download, now = Date.now }) {
    const library = resolved(configuration, 'image.library.url');
    const address = resolved(configuration, 'badge.asset.url') || `${library}album1584/${PLACE}.gif`;
    const extension = /\.(?:gif|png|webp)$/i.exec(address)?.[0].toLowerCase() ?? '.gif';
    const prefix = `${origin}/badges/`;
    const inFolder = library && address.startsWith(library) ? address.slice(library.length) : null;

    const cache = createAssetCache({
        load: async (code, signal) => {
            const body = (inFolder ? await file(inFolder.replaceAll(PLACE, code)).catch(() => null) : null)
                ?? (/^https?:\/\//i.test(address) ? await download(address.replaceAll(PLACE, code), signal) : null);
            if (!body || !imageType(body)) throw new Error('Badge has no image');
            return { body, freshMs: KEEP_MS };
        },
        maxBytes: 16 * 1024 * 1024,
        maxDownloads: 4,
        now
    });
    return {
        pageAddress: `${prefix}${PLACE}${extension}`,
        has: href => href.startsWith(prefix) && new URL(href).href === href,
        async load(href, signal) {
            const name = decodeURIComponent(href.slice(prefix.length));
            const code = name.slice(0, -extension.length);
            if (!name.endsWith(extension) || !BADGE.test(code)) throw new Error('Not a badge code');
            const body = await cache(code, signal);
            return { body, contentType: imageType(body) };
        }
    };
}
