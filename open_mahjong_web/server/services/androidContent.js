const fs = require('node:fs/promises');
const path = require('node:path');
const crypto = require('node:crypto');

const hashPattern = /^[a-f0-9]{64}$/;
const integer = v => Number.isSafeInteger(v) && v > 0 && v <= 2147483647;
const signedText = m => (m && m.schemaVersion === 2
  ? [m.schemaVersion, m.baseVersion, m.releaseVersion, m.baseline,
    m.indexFile, m.indexSizeBytes, m.indexSha256, m.unpackedBytes, m.fileCount].join('\n')
  : [m.schemaVersion, m.baseVersion, m.releaseVersion, m.baseline,
    m.file, m.sizeBytes, m.unpackedBytes, m.sha256].join('\n'));

function validateContent(m) {
  if (!m || !integer(m.baseVersion) || !integer(m.releaseVersion)
    || !hashPattern.test(m.baseline)
    || !Number.isSafeInteger(m.unpackedBytes) || m.unpackedBytes < 1 || m.unpackedBytes > 4294967296
    || typeof m.signature !== 'string' || !/^[A-Za-z0-9+/=]{128,1024}$/.test(m.signature)) {
    throw new Error('Invalid content manifest');
  }
  if (m.schemaVersion === 1) {
    if (!hashPattern.test(m.sha256) || m.file !== `content-${m.sha256}.zip`
      || !Number.isSafeInteger(m.sizeBytes) || m.sizeBytes < 1 || m.sizeBytes > 2147483648) {
      throw new Error('Invalid content manifest');
    }
    return m;
  }
  if (m.schemaVersion === 2) {
    if (!hashPattern.test(m.indexSha256)
      || m.indexFile !== `content-index-${m.indexSha256}.json`
      || !Number.isSafeInteger(m.indexSizeBytes) || m.indexSizeBytes < 2 || m.indexSizeBytes > 16 * 1024 * 1024
      || !Number.isSafeInteger(m.fileCount) || m.fileCount < 1 || m.fileCount > 50000) {
      throw new Error('Invalid content manifest');
    }
    return m;
  }
  throw new Error('Invalid content manifest');
}

// A single publication directory contains both the APK sidecar and hotupdate/.
// Preserve every published hash directory and objects/ while clients may still download them.
function createContentStore(directory) {
  const root = () => path.resolve(typeof directory === 'function' ? directory() : directory);
  const verified = new Map();
  const pending = new Map();
  const verifiedIndexes = new Map();

  async function openVerifiedFile(file, expectedDir, expectedSha256, expectedSize = null) {
    if (path.dirname(await fs.realpath(file)) !== await fs.realpath(expectedDir)) {
      throw new Error('Invalid location');
    }
    const handle = await fs.open(file, 'r');
    try {
      const stat = await handle.stat();
      if (!stat.isFile()) throw new Error('Not a regular file');
      if (expectedSize !== null && stat.size !== expectedSize) throw new Error('Incomplete upload');
      const fingerprint = s => `${s.size}:${s.mtimeMs}:${s.ctimeMs}:${s.ino}:${expectedSha256}`;
      const key = fingerprint(stat);
      if (verified.get(file) !== key) {
        const taskKey = file + ':' + key;
        let task = pending.get(taskKey);
        if (!task) {
          task = (async () => {
            const hash = crypto.createHash('sha256');
            for await (const data of handle.createReadStream({ autoClose: false, start: 0 })) hash.update(data);
            if (hash.digest('hex') !== expectedSha256 || fingerprint(await handle.stat()) !== key) {
              throw new Error('Content checksum mismatch');
            }
            if (verified.size > 4096) verified.clear();
            verified.set(file, key);
          })();
          pending.set(taskKey, task);
        }
        try { await task; } finally { if (pending.get(taskKey) === task) pending.delete(taskKey); }
      }
      return { handle, sizeBytes: stat.size };
    } catch (e) {
      await handle.close();
      throw e;
    }
  }

  async function verifyIndexObjects(indexFile, m, indexHandle) {
    const objectsDir = path.join(root(), 'hotupdate', 'objects');
    const stat = await indexHandle.stat();
    const indexKey = `${indexFile}:${stat.size}:${stat.mtimeMs}:${stat.ctimeMs}:${stat.ino}:${m.indexSha256}`;
    let requiredObjects = verifiedIndexes.get(indexKey);
    if (!requiredObjects) {
      const chunks = [];
      for await (const data of indexHandle.createReadStream({ autoClose: false, start: 0 })) chunks.push(data);
      const index = JSON.parse(Buffer.concat(chunks).toString('utf8'));
      if (!index || index.baseVersion !== m.baseVersion || index.releaseVersion !== m.releaseVersion
        || index.baseline !== m.baseline || !Array.isArray(index.files) || index.files.length !== m.fileCount) {
        throw new Error('Content index mismatch');
      }
      let total = 0;
      const unique = new Map();
      for (const entry of index.files) {
        if (!entry || typeof entry.path !== 'string' || !hashPattern.test(entry.sha256)
          || !Number.isSafeInteger(entry.size) || entry.size < 0) {
          throw new Error('Invalid index entry');
        }
        total += entry.size;
        if (unique.has(entry.sha256)) {
          if (unique.get(entry.sha256) !== entry.size) throw new Error('Conflicting object size');
        } else {
          unique.set(entry.sha256, entry.size);
        }
      }
      if (total !== m.unpackedBytes) throw new Error('Index size total mismatch');
      requiredObjects = Array.from(unique.entries());
      if (verifiedIndexes.size > 64) verifiedIndexes.clear();
      verifiedIndexes.set(indexKey, requiredObjects);
    }
    for (const [sha256, size] of requiredObjects) {
      const opened = await openVerifiedFile(path.join(objectsDir, sha256), objectsDir, sha256, size);
      await opened.handle.close();
    }
  }

  async function readTarget(base, release) {
    const releaseDir = path.join(root(), 'hotupdate', String(base), String(release));
    const filename = path.join(releaseDir, 'content-update.json');
    const stat = await fs.stat(filename);
    if (stat.size > 32768) throw new Error('Manifest too large');
    const m = validateContent(JSON.parse(await fs.readFile(filename, 'utf8')));
    if (m.baseVersion !== base || m.releaseVersion !== release) throw new Error('Wrong release');
    if (m.schemaVersion === 1) {
      const opened = await openVerifiedFile(path.join(releaseDir, m.file), releaseDir, m.sha256, m.sizeBytes);
      return { manifest: m, handle: opened.handle };
    }
    const indexPath = path.join(releaseDir, m.indexFile);
    const opened = await openVerifiedFile(indexPath, releaseDir, m.indexSha256, m.indexSizeBytes);
    try {
      await verifyIndexObjects(indexPath, m, opened.handle);
      return { manifest: m, handle: opened.handle };
    } catch (e) {
      await opened.handle.close();
      throw e;
    }
  }

  async function openObject(sha256) {
    if (!hashPattern.test(sha256)) throw new Error('Invalid object hash');
    const objectsDir = path.join(root(), 'hotupdate', 'objects');
    const file = path.join(objectsDir, sha256);
    const opened = await openVerifiedFile(file, objectsDir, sha256, null);
    return { sha256, sizeBytes: opened.sizeBytes, handle: opened.handle };
  }

  return { readTarget, openObject };
}

module.exports = { createContentStore, validateContent, signedText, integer, hashPattern };
