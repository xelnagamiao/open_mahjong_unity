const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs/promises');
const os = require('node:os');
const path = require('node:path');
const crypto = require('node:crypto');
const express = require('express');
const { createRouter } = require('./androidContent');
const { createContentStore, signedText } = require('../services/androidContent');
const { createAndroidUpdateStore } = require('../services/androidUpdate');

async function fixture(t) {
  const root = await fs.mkdtemp(path.join(os.tmpdir(), 'omu-content-'));
  const directory = path.join(root, 'hotupdate', '1', '33'); await fs.mkdir(directory, { recursive: true });
  const bytes = Buffer.from('PK\x03\x04verified-content-fixture');
  const sha256 = crypto.createHash('sha256').update(bytes).digest('hex');
  const m = { schemaVersion: 1, baseVersion: 1, releaseVersion: 33, baseline: 'b'.repeat(64),
    sha256, sizeBytes: bytes.length, unpackedBytes: 100, file: `content-${sha256}.zip`, signature: 'A'.repeat(512) };
  let target = { baseVersion: 1, releaseVersion: 33 };
  await fs.writeFile(path.join(directory, m.file), bytes);
  await fs.writeFile(path.join(directory, 'content-update.json'), JSON.stringify(m));
  const app = express();
  app.use('/api/client-updates/android', createRouter(createContentStore(root), async () => target, createAndroidUpdateStore(root)));
  const server = app.listen(0, '127.0.0.1'); await new Promise(r => server.once('listening', r));
  const origin = `http://127.0.0.1:${server.address().port}/api/client-updates/android`;
  t.after(async () => { await new Promise(r => server.close(r)); await fs.rm(root, { recursive: true, force: true }); });
  return { root, directory, origin, m, bytes, setTarget: v => { target = v; }, check: (base = 1, release = 32) => fetch(`${origin}/content?baseVersion=${base}&releaseVersion=${release}`) };
}
test('same framework updates content, matching content skips downloading', async t => {
  const f = await fixture(t);
  const response = await f.check(); assert.equal(response.headers.get('cache-control'), 'no-store');
  const m = await response.json(); assert.equal(m.status, 'available'); assert.equal(m.sha256, f.m.sha256);
  assert.equal((await (await f.check(1, 33)).json()).status, 'current');
});
test('default version lookup uses the configured game server', async t => {
  const candidate = express();
  candidate.get('/client-version', (_req, res) => res.json({ baseVersion: 3, releaseVersion: 40 }));
  const game = await new Promise(resolve => {
    const server = candidate.listen(0, '127.0.0.1', () => resolve(server));
  });
  const previous = process.env.CALC_SERVER_URL;
  process.env.CALC_SERVER_URL = `http://127.0.0.1:${game.address().port}/`;
  t.after(() => {
    if (previous === undefined) delete process.env.CALC_SERVER_URL;
    else process.env.CALC_SERVER_URL = previous;
    return new Promise(resolve => game.close(resolve));
  });
  const web = express();
  web.use('/android', createRouter());
  const site = await new Promise(resolve => {
    const server = web.listen(0, '127.0.0.1', () => resolve(server));
  });
  t.after(() => new Promise(resolve => site.close(resolve)));
  const response = await fetch(`http://127.0.0.1:${site.address().port}/android/version`);
  assert.equal(response.status, 200);
  assert.deepEqual(await response.json(), { baseVersion: 3, releaseVersion: 40 });
});
test('base mismatch requires APK; newer clients never auto-downgrade', async t => {
  const f = await fixture(t);
  f.setTarget({ baseVersion: 2, releaseVersion: 33 });
  assert.equal((await (await f.check()).json()).status, 'apk_required');
  f.setTarget({ baseVersion: 1, releaseVersion: 31 });
  assert.equal((await (await f.check()).json()).status, 'client_ahead');
  assert.equal((await (await f.check(2)).json()).status, 'client_ahead');
});
test('missing, partial, and corrupt uploads are pending, never offered', async t => {
  const f = await fixture(t), file = path.join(f.directory, f.m.file);
  await fs.writeFile(file, f.bytes.subarray(0, 5)); assert.equal((await (await f.check()).json()).status, 'pending');
  await fs.writeFile(file, Buffer.alloc(f.bytes.length)); assert.equal((await (await f.check()).json()).status, 'pending');
  await fs.unlink(file); assert.equal((await (await f.check()).json()).status, 'pending');
});
test('content downloads are exact, resumable, immutable and reject invalid ranges', async t => {
  const f = await fixture(t); const m = await (await f.check()).json();
  const url = new URL(m.downloadPath, f.origin);
  const full = await fetch(url); assert.deepEqual(Buffer.from(await full.arrayBuffer()), f.bytes);
  assert.match(full.headers.get('cache-control'), /immutable/);
  const partial = await fetch(url, { headers: { Range: 'bytes=5-' } }); assert.equal(partial.status, 206);
  assert.deepEqual(Buffer.from(await partial.arrayBuffer()), f.bytes.subarray(5));
  assert.equal((await fetch(url, { headers: { Range: 'bytes=9999-' } })).status, 416);
  assert.equal((await fetch(new URL('/api/client-updates/android/content/1/33/' + 'c'.repeat(64), f.origin))).status, 404);
});
test('old published bytes remain downloadable after target moves forward', async t => {
  const f = await fixture(t); const m = await (await f.check()).json();
  f.setTarget({ baseVersion: 1, releaseVersion: 34 });
  assert.equal((await (await f.check()).json()).status, 'pending');
  const old = await fetch(new URL(m.downloadPath, f.origin)); assert.equal(old.status, 200);
  assert.deepEqual(Buffer.from(await old.arrayBuffer()), f.bytes);
});
test('framework lookup accepts older bundled content and still enforces APK versionCode', async t => {
  const f = await fixture(t); const bytes = Buffer.from('APK test fixture');
  const apk = { schemaVersion: 1, versionName: '1.0', versionCode: 40, baseVersion: 1, releaseVersion: 32,
    packageName: 'cn.salasasa.mahjong', file: 'game.apk', sizeBytes: bytes.length, sha256: crypto.createHash('sha256').update(bytes).digest('hex') };
  await fs.writeFile(path.join(f.root, 'game.apk'), bytes); await fs.writeFile(path.join(f.root, 'android-update.json'), JSON.stringify(apk));
  assert.equal((await (await fetch(f.origin + '/framework?installedVersionCode=39')).json()).status, 'available');
  assert.equal((await (await fetch(f.origin + '/framework?installedVersionCode=40')).json()).status, 'pending');
  f.setTarget({ baseVersion: 2, releaseVersion: 33 });
  assert.equal((await (await fetch(f.origin + '/framework?installedVersionCode=39')).json()).status, 'pending');
});
test('invalid parameters and manifests are rejected', async t => {
  const f = await fixture(t); assert.equal((await f.check(-1)).status, 400);
  await fs.writeFile(path.join(f.directory, 'content-update.json'), JSON.stringify({ ...f.m, file: '../private.zip' }));
  assert.equal((await (await f.check()).json()).status, 'pending');
});
test('signing format matches the C# version manifest', () => {
  assert.equal(signedText({ schemaVersion: 1, baseVersion: 2, releaseVersion: 33, baseline: 'b', file: 'c.zip', sizeBytes: 20, unpackedBytes: 30, sha256: 'a' }), '1\n2\n33\nb\nc.zip\n20\n30\na');
  assert.equal(signedText({ schemaVersion: 2, baseVersion: 4, releaseVersion: 41, baseline: 'b', indexFile: 'content-index-a.json', indexSizeBytes: 120, indexSha256: 'a', unpackedBytes: 300, fileCount: 5 }), '2\n4\n41\nb\ncontent-index-a.json\n120\na\n300\n5');
});

async function incrementalFixture(t) {
  const root = await fs.mkdtemp(path.join(os.tmpdir(), 'omu-content-v2-'));
  const objectsDir = path.join(root, 'hotupdate', 'objects');
  const releaseDir = path.join(root, 'hotupdate', '4', '41');
  await fs.mkdir(objectsDir, { recursive: true });
  await fs.mkdir(releaseDir, { recursive: true });
  const hash = buf => crypto.createHash('sha256').update(buf).digest('hex');
  const bundleBytes = Buffer.from('UnityFS-shared-fonts-bundle-bytes');
  const codeBytes = Buffer.from('MZ-hot-update-dll-bytes');
  const bundleHash = hash(bundleBytes);
  const codeHash = hash(codeBytes);
  await fs.writeFile(path.join(objectsDir, bundleHash), bundleBytes);
  await fs.writeFile(path.join(objectsDir, codeHash), codeBytes);
  const indexObj = {
    baseVersion: 4,
    releaseVersion: 41,
    baseline: 'c'.repeat(64),
    assemblies: ['a00.dll'],
    metadata: [],
    bundles: ['bundles/res_fonts'],
    scene: 'Assets/Scenes/MainScene.unity',
    files: [
      { path: 'bundles/res_fonts', size: bundleBytes.length, sha256: bundleHash },
      { path: 'code/a00.dll', size: codeBytes.length, sha256: codeHash },
    ],
  };
  const indexBytes = Buffer.from(JSON.stringify(indexObj), 'utf8');
  const indexSha256 = hash(indexBytes);
  const indexFile = `content-index-${indexSha256}.json`;
  const manifest = {
    schemaVersion: 2,
    baseVersion: 4,
    releaseVersion: 41,
    baseline: 'c'.repeat(64),
    indexFile,
    indexSizeBytes: indexBytes.length,
    indexSha256,
    unpackedBytes: bundleBytes.length + codeBytes.length,
    fileCount: 2,
    signature: 'A'.repeat(512),
  };
  await fs.writeFile(path.join(releaseDir, indexFile), indexBytes);
  await fs.writeFile(path.join(releaseDir, 'content-update.json'), JSON.stringify(manifest));
  let target = { baseVersion: 4, releaseVersion: 41 };
  const app = express();
  app.use('/api/client-updates/android', createRouter(createContentStore(root), async () => target, createAndroidUpdateStore(root)));
  const server = app.listen(0, '127.0.0.1');
  await new Promise(r => server.once('listening', r));
  const origin = `http://127.0.0.1:${server.address().port}/api/client-updates/android`;
  t.after(async () => { await new Promise(r => server.close(r)); await fs.rm(root, { recursive: true, force: true }); });
  return { root, objectsDir, releaseDir, origin, manifest, indexBytes, bundleBytes, codeBytes, bundleHash, codeHash,
    setTarget: v => { target = v; },
    check: (base = 4, release = 40) => fetch(`${origin}/content?baseVersion=${base}&releaseVersion=${release}`) };
}

test('v2 incremental manifest advertises index and object pool endpoints with resumable immutable downloads', async t => {
  const f = await incrementalFixture(t);
  const res = await f.check();
  assert.equal(res.headers.get('cache-control'), 'no-store');
  const m = await res.json();
  assert.equal(m.status, 'available');
  assert.equal(m.schemaVersion, 2);
  assert.equal(m.indexDownloadPath, `/api/client-updates/android/content/4/41/index/${f.manifest.indexSha256}`);
  assert.equal(m.objectsBasePath, '/api/client-updates/android/objects');

  const indexRes = await fetch(new URL(m.indexDownloadPath, f.origin));
  assert.equal(indexRes.status, 200);
  assert.match(indexRes.headers.get('cache-control'), /immutable/);
  assert.deepEqual(Buffer.from(await indexRes.arrayBuffer()), f.indexBytes);

  const objUrl = new URL(`${m.objectsBasePath}/${f.bundleHash}`, f.origin);
  const objRes = await fetch(objUrl);
  assert.equal(objRes.status, 200);
  assert.match(objRes.headers.get('cache-control'), /immutable/);
  assert.deepEqual(Buffer.from(await objRes.arrayBuffer()), f.bundleBytes);

  const partial = await fetch(objUrl, { headers: { Range: 'bytes=7-' } });
  assert.equal(partial.status, 206);
  assert.deepEqual(Buffer.from(await partial.arrayBuffer()), f.bundleBytes.subarray(7));
  assert.equal((await fetch(objUrl, { headers: { Range: 'bytes=9999-' } })).status, 416);
  assert.equal((await fetch(new URL(`${m.objectsBasePath}/${'d'.repeat(64)}`, f.origin))).status, 404);
});

test('v2 release stays pending when any referenced object is missing or tampered', async t => {
  const f = await incrementalFixture(t);
  const objPath = path.join(f.objectsDir, f.codeHash);
  await fs.writeFile(objPath, Buffer.alloc(f.codeBytes.length, 9));
  assert.equal((await (await f.check()).json()).status, 'pending');
  assert.equal((await fetch(`${f.origin}/objects/${f.codeHash}`)).status, 404);
  await fs.unlink(objPath);
  assert.equal((await (await f.check()).json()).status, 'pending');
});
