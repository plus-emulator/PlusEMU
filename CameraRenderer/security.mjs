import { timingSafeEqual } from 'node:crypto';
import { isAbsolute, relative, sep } from 'node:path';
import { adImageAddress } from './ad-images.mjs';

export const MAX_BODY = 16 * 1024 * 1024;
export const MAX_PNG = 2 * 1024 * 1024;
export const MAX_ACTIVE = 2;
export const MAX_QUEUE = 4;
export const MAX_AVATAR_QUEUE = 128;
export const QUEUE_WAIT_MS = 5000;
export const JOB_DEADLINE_MS = 20000;
export const PREPARE_DEADLINE_MS = 12000;
export const CROP_MAIN = 320;
export const CROP_THUMBNAIL = 110;
export const SMALL_PNG_SIZE = 110;
export const mediaPath = /^\/camera\/(?:[a-f0-9]{32}|[a-f0-9]{8}-[a-f0-9]{4}-[a-f0-9]{4}-[a-f0-9]{4}-[a-f0-9]{12})(?:_small)?\.png$/;
export const GAMEDATA_FILES = Object.freeze(['FurnitureData.json', 'ProductData.json', 'FigureData.json', 'FigureMap.json', 'EffectMap.json', 'HabboAvatarActions.json']);
const ASSET_LAYOUTS = Object.freeze({
    nitro: {
        extension: 'nitro',
        folders: { furniture: 'furniture/nitro', figure: 'clothes/nitro', effect: 'effects/nitro', pet: 'pets' },
        gamedata: {
            'FurnitureData.json': 'furniture/json/FurnitureData.json', 'ProductData.json': 'furniture/json/ProductData.json',
            'FigureData.json': 'clothes/json/FigureData.json', 'FigureMap.json': 'clothes/json/FigureMap.json',
            'EffectMap.json': 'effects/json/EffectMap.json', 'HabboAvatarActions.json': 'gamedata/json/HabboAvatarActions.json'
        }
    },
    // The installer's hotel files pack.
    'hotel-files': {
        extension: 'hab',
        folders: { furniture: 'assets/furniture', figure: 'assets/figure', effect: 'assets/effect', pet: 'assets/pet' },
        gamedata: Object.fromEntries(GAMEDATA_FILES.map(name => [name, `gamedata/${name}`]))
    },
    // The art folder of Volt 2, which its page reads as the client does.
    volt: { extension: 'volt', folders: { furniture: 'furniture', figure: 'figure', effect: 'effect', pet: 'pet' }, gamedata: {} }
});

export function assetLayout(name) {
    name ||= 'nitro';
    if (!Object.hasOwn(ASSET_LAYOUTS, name)) throw new Error(`CAMERA_ASSET_LAYOUT must be one of: ${Object.keys(ASSET_LAYOUTS).join(', ')}`);
    return ASSET_LAYOUTS[name];
}

const PACKED_FILE = /^\/assets\/(packed\/(?:landscapes\/)?[A-Za-z0-9_-][A-Za-z0-9_.-]*\.(?:volt|txt|json))$/;
const ICON = /^\/icons\/([A-Za-z0-9_-][A-Za-z0-9_.-]*_icon\.png)$/;

// The name of a furniture icon in the icon folder, or null.
export const iconName = pathname => ICON.exec(pathname)?.[1] ?? null;

export function nitroAssetRelative(pathname, layout = ASSET_LAYOUTS.nitro) {
    const packed = PACKED_FILE.exec(pathname);
    if (packed && !pathname.includes('..')) return layout.extension === 'volt' ? packed[1] : null;
    const match = /^\/assets\/(furniture|figure|effect|pet)\/((?:[A-Za-z0-9_-]+\/)?[A-Za-z0-9_.-]+\.(?:nitro|hab|volt))$/.exec(pathname);
    if (!match || match[2].includes('..')) return null;
    // Only the figure art of Volt 2 has folders.
    if (match[2].includes('/') && (layout.extension !== 'volt' || match[1] !== 'figure')) return null;
    return `${layout.folders[match[1]]}/${match[2]}`;
}

export function containedPath(base, target) {
    if (typeof base !== 'string' || typeof target !== 'string' || !base || !target) return false;
    const rel = relative(base, target);
    return rel !== '' && !isAbsolute(rel) && !rel.startsWith(`..${sep}`) && !rel.split(sep).includes('..');
}

export function pageConfiguration(configuration, secret) {
    const copy = {};
    for (const [key, value] of Object.entries(configuration ?? {})) {
        if (/bearer|secret|password|token|authorization/i.test(key)) continue;
        if (typeof value === 'string' && secret && value.includes(secret)) continue;
        copy[key] = value;
    }
    return copy;
}
const EFFECT_NAME = /^[A-Za-z][A-Za-z0-9_]*$/;
const FRAME_EFFECTS = new Set(['frame_gold', 'frame_gray_4', 'frame_black_2', 'frame_wood_2', 'finger_nrm']);

export function isCameraEffectName(name) {
    return typeof name === 'string' && EFFECT_NAME.test(name);
}

// The allowlist is the configured camera catalogue. Asset filenames and paths never qualify.
export function buildEffectCatalogue(entries) {
    if (!Array.isArray(entries)) return [];
    const catalogue = [];
    const names = new Set();
    for (const effect of entries) {
        if (!effect || effect.enabled !== true || !isCameraEffectName(effect.name) || names.has(effect.name)) continue;
        if (!Number.isInteger(effect.minLevel) || effect.minLevel < 0 || effect.minLevel > 999) continue;
        const type = effect.type ?? (Array.isArray(effect.colorMatrix) && effect.colorMatrix.length ? 'colormatrix' : (FRAME_EFFECTS.has(effect.name) ? 'frame' : 'composite'));
        if (type !== 'colormatrix' && type !== 'composite' && type !== 'frame') continue;
        names.add(effect.name);
        catalogue.push({ name: effect.name, minLevel: effect.minLevel, type });
    }
    return catalogue;
}

// Browser traffic may only GET this origin's page, known gamedata, furniture/figure/effect/pet art, catalogue effect PNGs, and minted camera files.
export function allowedBrowserRequest(method, href, serviceOrigin, catalogue, layout) {
    let url;
    try { url = new URL(href); }
    catch { return false; }
    if (method !== 'GET' || url.origin !== serviceOrigin) return false;
    let path;
    try { path = decodeURIComponent(url.pathname); }
    catch { return false; }
    if (path.includes('\0') || path.includes('..') || path.includes('\\')) return false;
    if (path.startsWith('/page/')) return path.length > '/page/'.length;
    if (path.startsWith('/gamedata/')) return GAMEDATA_FILES.includes(path.slice(10));
    if (path.startsWith('/c_images/')) {
        try { cameraEffectAsset(path, catalogue); return true; }
        catch { return false; }
    }
    if (path.startsWith('/camera/')) return mediaPath.test(path);
    if (layout?.extension === 'volt' && iconName(path)) return true;
    return nitroAssetRelative(path, layout) !== null;
}

// Whether a request that failed also fails the photo. The room is complete before plugins draw in it, so from then
// on only the images of the photo effects count.
export function spoilsPhoto(href, drawing) {
    return !drawing || new URL(href).pathname.startsWith('/c_images/Habbo-Stories/');
}

// A page that reads room packets draws what a player sees: a stand-in for art the hotel does not have, and nothing
// for a picture from an address that is not allowed. Only its own files must be there; a wall photo is not one.
// Art that the hotel has but that could not load (any status but 404) spoils the photo, because its print may have it.
export function spoilsPacketPhoto(href, serviceOrigin, status = 404) {
    const { origin, pathname } = new URL(href);
    if (status !== 404 && origin === serviceOrigin && pathname.startsWith('/assets/')) return true;
    return origin === serviceOrigin && !iconName(pathname) && !/^\/(?:camera|assets\/(?:furniture|figure|effect|pet|packed\/landscapes))\//.test(pathname);
}

// Serves Habbo-Stories/<catalogue effect>.png only. Any other trusted asset filename is refused.
export function cameraEffectAsset(pathname, catalogue) {
    const match = /^\/c_images\/Habbo-Stories\/([A-Za-z][A-Za-z0-9_]*)\.png$/.exec(pathname);
    const effect = match && catalogue.find(entry => entry.name === match[1] && entry.type !== 'colormatrix');
    if (!effect) throw new Error('Camera effect asset is not a catalogue effect');
    return `Habbo-Stories/${effect.name}.png`;
}

export function renderedPngSize(cropWidth, cropHeight) {
    const main = cropWidth === CROP_MAIN && cropHeight === CROP_MAIN;
    const thumbnail = cropWidth === CROP_THUMBNAIL && cropHeight === CROP_THUMBNAIL;
    if (!Number.isInteger(cropWidth) || !Number.isInteger(cropHeight) || (!main && !thumbnail)) throw new Error('Invalid viewport crop');
    return cropWidth;
}

// Zoom stays a boolean. True is the centered 2x inside the 320 photo. It does not change the PNG size, and a 110 thumbnail cannot zoom.
function cameraZoom(zoom, cropWidth) {
    if (typeof zoom !== 'boolean' || (cropWidth === CROP_THUMBNAIL && zoom)) throw new Error('Invalid zoom');
    return zoom;
}

export function authorized(header, secret) {
    const actual = Buffer.from(header ?? '');
    const expected = Buffer.from(`Bearer ${secret}`);
    return actual.length === expected.length && timingSafeEqual(actual, expected);
}

export function validPng(base64, size) {
    if (typeof base64 !== 'string' || base64.length > Math.ceil(MAX_PNG / 3) * 4 || !/^[A-Za-z0-9+/]*={0,2}$/.test(base64)) throw new Error('Invalid PNG');
    const bytes = Buffer.from(base64, 'base64');
    if (bytes.length < 33 || bytes.length > MAX_PNG || !bytes.subarray(0, 8).equals(Buffer.from([137,80,78,71,13,10,26,10])) || bytes.toString('ascii', 12, 16) !== 'IHDR' || bytes.readUInt32BE(16) !== size || bytes.readUInt32BE(20) !== size) throw new Error('Invalid PNG dimensions');
    return bytes;
}

export function validateJob(job, catalogue) {
    if (!job || Object.keys(job).some(key => !['scene','viewport','effects','zoom','level'].includes(key))) throw new Error('Invalid render job');
    const view = validateViewport(job.viewport);
    job.zoom = cameraZoom(job.zoom, view.cropWidth);
    if (!Number.isInteger(job.level) || job.level < 0 || job.level > 1000 || !Array.isArray(job.effects) || job.effects.length > 8) throw new Error('Invalid effects');
    const names = new Set();
    let frames = 0;
    for (const selection of job.effects) {
        if (!selection || Object.keys(selection).some(key => !['name','strength'].includes(key)) || !isCameraEffectName(selection.name) || names.has(selection.name)) throw new Error('Invalid effect selection');
        const effect = catalogue.find(entry => entry.name === selection.name);
        if (!effect || effect.minLevel > job.level) throw new Error('Effect is unavailable');
        if (effect.type === 'frame') {
            if (++frames > 1) throw new Error('Only one frame is allowed');
            selection.strength = 1;
        } else if (!Number.isFinite(selection.strength) || selection.strength < 0 || selection.strength > 1) throw new Error('Invalid effect selection');
        names.add(selection.name);
    }
    validateScene(job.scene);
    return job;
}

// Preparation readies a scene ahead of its photo. It carries the scene and, once the camera knows it, the viewport.
export function validatePreparation(body) {
    if (!body || Object.keys(body).some(key => key !== 'scene' && key !== 'viewport')) throw new Error('Invalid preparation');
    validateScene(body.scene);
    if (body.viewport !== undefined) validateViewport(body.viewport);
    return body;
}

function validateViewport(view) {
    const numeric = ['width','height','offsetX','offsetY','x','y','cropWidth','cropHeight','scale','locationX','locationY','locationZ'];
    if (!view || Object.keys(view).length !== numeric.length || numeric.some(key => !Number.isFinite(view[key]))) throw new Error('Invalid viewport');
    if (view.scale !== 1 || !Number.isInteger(view.width) || !Number.isInteger(view.height) || view.width < 320 || view.height < 320 || view.width > 2048 || view.height > 2048) throw new Error('Invalid viewport dimensions');
    renderedPngSize(view.cropWidth, view.cropHeight);
    if (['x','y','offsetX','offsetY'].some(key => Math.abs(view[key]) > 4096) || ['locationX','locationY','locationZ'].some(key => Math.abs(view[key]) > 256)) throw new Error('Invalid viewport position');
    return view;
}

const MAX_PLUGINS = 64;
const WEB_ADDRESS = /(?:https?:|data:|blob:|javascript:|file:|\/\/)|\0/i;
const hasAddress = value => typeof value === 'string' ? WEB_ADDRESS.test(value) : value !== null && typeof value === 'object' && Object.values(value).some(hasAddress);

// What plugins draw in the photo. A drawing with a web address stays out; the photo itself still renders.
function pluginDrawings(plugins) {
    if (!Array.isArray(plugins) || plugins.length > MAX_PLUGINS || plugins.some(plugin => typeof plugin?.id !== 'string' || !/^[a-z][a-z0-9]{2,23}$/.test(plugin.id) || !plugin.data || typeof plugin.data !== 'object')) throw new Error('Invalid plugin drawing');
    return plugins.filter(plugin => !hasAddress(plugin.data));
}

function validateScene(scene) {
    if (!scene || !Number.isInteger(scene.roomId) || scene.roomId <= 0 || typeof scene.heightmap !== 'string' || scene.heightmap.length > 65536 || !Array.isArray(scene.items) || !Array.isArray(scene.users) || (scene.packets !== undefined && (typeof scene.packets !== 'string' || !/^[A-Za-z0-9_-]+$/.test(scene.packets)))) throw new Error('Invalid server scene');
    // URLs are never a scene instruction. Photographs refer only to previously minted files, and a room ad only to its image.
    const scan = value => { if (hasAddress(value)) throw new Error('URL in scene'); };
    if (scene.plugins !== undefined) scene.plugins = pluginDrawings(scene.plugins);
    const { items, packets, ...rest } = scene;
    scan(rest);
    scene.items = items.filter(item => {
        if (!item || typeof item !== 'object' || Array.isArray(item)) { scan(item); return true; }
        const { branding, ...fields } = item;
        scan(fields);
        return adShown(branding);
    });
    for (const user of scene.users) if (user && typeof user === 'object' && user.gesture === '0') user.gesture = '';
}

const BRANDING_NUMBERS = ['offsetX', 'offsetY', 'offsetZ', 'scale', 'alpha'];

// A room ad whose image address the camera cannot load stays out of the photo; the photo itself still renders.
function adShown(branding) {
    if (branding === undefined || branding === null) return true;
    if (typeof branding !== 'object' || Array.isArray(branding) || Object.keys(branding).length !== BRANDING_NUMBERS.length + 1
        || typeof branding.imageUrl !== 'string' || BRANDING_NUMBERS.some(key => !Number.isInteger(branding[key]))) throw new Error('Invalid room ad');
    return adImageAddress(branding.imageUrl) !== null;
}
