import assert from 'node:assert/strict';
import test from 'node:test';
import { createBadgeImages } from './badge-images.mjs';

const gif = Buffer.from('GIF89a badge');
const origin = 'http://camera.local';
const configuration = { 'image.library.url': 'https://hotel.example/c_images/', 'badge.asset.url': '${image.library.url}album1584/%badgename%.gif' };

function badges({ settings = configuration, files = {}, downloads = {}, now } = {}) {
    const asked = [];
    const images = createBadgeImages({
        configuration: settings,
        origin,
        now,
        file: async name => { asked.push(`file ${name}`); if (!files[name]) throw new Error('No such file'); return files[name]; },
        download: async address => { asked.push(`download ${address}`); if (!downloads[address]) throw new Error('Not found'); return downloads[address]; }
    });
    return { images, asked };
}

test('the page asks this service for badges, with the file type of the hotel', () => {
    assert.equal(badges().images.pageAddress, 'http://camera.local/badges/%badgename%.gif');
    assert.equal(badges({ settings: { 'badge.asset.url': 'https://hotel.example/badges/%badgename%.png' } }).images.pageAddress, 'http://camera.local/badges/%badgename%.png');
    assert.equal(badges({ settings: {} }).images.pageAddress, 'http://camera.local/badges/%badgename%.gif');
});

test('only badge addresses of this service are badge requests', () => {
    const { images } = badges();
    assert.equal(images.has('http://camera.local/badges/ADM.gif'), true);
    assert.equal(images.has('http://camera.local/badges/a/../b.gif'), false);
    assert.equal(images.has('http://camera.local/c_images/album1584/ADM.gif'), false);
    assert.equal(images.has('https://hotel.example/badges/ADM.gif'), false);
});

test('a badge comes from the image folder first and is kept for a while', async () => {
    let time = 0;
    const { images, asked } = badges({ files: { 'album1584/ADM.gif': gif }, now: () => time });
    assert.deepEqual(await images.load('http://camera.local/badges/ADM.gif'), { body: gif, contentType: 'image/gif' });
    await images.load('http://camera.local/badges/ADM.gif');
    assert.deepEqual(asked, ['file album1584/ADM.gif']);
    time = 11 * 60 * 1000;
    await images.load('http://camera.local/badges/ADM.gif');
    assert.equal(asked.length, 2);
});

test('a badge that is not in the image folder is downloaded from the address of the hotel', async () => {
    const { images, asked } = badges({ downloads: { 'https://hotel.example/c_images/album1584/ADM.gif': gif } });
    assert.equal((await images.load('http://camera.local/badges/ADM.gif')).body, gif);
    assert.deepEqual(asked, ['file album1584/ADM.gif', 'download https://hotel.example/c_images/album1584/ADM.gif']);
});

test('badges outside the image library are only downloaded', async () => {
    const { images, asked } = badges({ settings: { ...configuration, 'badge.asset.url': 'https://badges.example/%badgename%.png' }, downloads: { 'https://badges.example/ADM.png': gif } });
    await images.load('http://camera.local/badges/ADM.png');
    assert.deepEqual(asked, ['download https://badges.example/ADM.png']);
});

test('a hotel without a web address for its images has them in the image folder', async () => {
    const { images, asked } = badges({ settings: { 'image.library.url': '/c_images/' } });
    await assert.rejects(images.load('http://camera.local/badges/ADM.gif'));
    assert.deepEqual(asked, ['file album1584/ADM.gif']);
});

test('a missing badge, a file that is no image and a name that is no badge code are refused', async () => {
    const { images, asked } = badges({ files: { 'album1584/PAGE.gif': Buffer.from('<html>') } });
    await assert.rejects(images.load('http://camera.local/badges/NONE.gif'));
    await assert.rejects(images.load('http://camera.local/badges/PAGE.gif'));
    asked.length = 0;
    for (const name of ['..%2Fsecret.gif', 'a%00b.gif', 'ADM.png', '.gif', `${'A'.repeat(65)}.gif`]) await assert.rejects(images.load(`http://camera.local/badges/${name}`));
    assert.deepEqual(asked, []);
});
