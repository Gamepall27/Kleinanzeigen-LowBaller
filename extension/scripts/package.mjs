/**
 * Packages the built extension (dist/) for a browser store.
 *
 *   node scripts/package.mjs chrome   -> dist-chrome/ + release/lowballer-chrome-<version>.zip
 *   node scripts/package.mjs edge     -> dist-edge/   + release/lowballer-edge-<version>.zip
 *
 * Microsoft Edge is Chromium-based: it runs Manifest V3 and the chrome.* APIs unchanged, so the
 * code is identical for both targets. Only the manifest is adjusted per target (see TARGETS).
 * The zip has manifest.json at its root, as the Chrome Web Store and Edge Partner Center require.
 * No zip tool is needed, so this also works on Windows without extra software.
 */
import { cpSync, existsSync, mkdirSync, readFileSync, readdirSync, rmSync, statSync, writeFileSync } from 'node:fs';
import { join, relative, resolve, sep } from 'node:path';
import { crc32, deflateRawSync } from 'node:zlib';

const root = resolve(import.meta.dirname, '..');
const distDir = join(root, 'dist');

/** Per-target manifest changes. Keep the code identical; only metadata differs. */
const TARGETS = {
  chrome: {
    manifest: (m) => m,
  },
  edge: {
    manifest: (m) => {
      // Chrome-only key. Edge versions follow Chromium's, but Edge documents no use for it,
      // so it is dropped to keep the Partner Center validation free of warnings.
      const { minimum_chrome_version: _unused, ...rest } = m;
      return rest;
    },
  },
};

const target = process.argv[2];
if (!TARGETS[target]) {
  console.error(`Usage: node scripts/package.mjs <${Object.keys(TARGETS).join('|')}>`);
  process.exit(1);
}
if (!existsSync(join(distDir, 'manifest.json')) || !existsSync(join(distDir, 'content.js'))) {
  console.error('dist/ is missing or incomplete. Run "npm run build" first.');
  process.exit(1);
}

const outDir = join(root, `dist-${target}`);
rmSync(outDir, { recursive: true, force: true });
cpSync(distDir, outDir, { recursive: true, filter: (src) => !src.endsWith('.map') });

const manifestPath = join(outDir, 'manifest.json');
const manifest = TARGETS[target].manifest(JSON.parse(readFileSync(manifestPath, 'utf8')));
// Release build (CI on a tag): the version of the tag, so the extension sees after an update that it must reload.
const version = process.env.LOWBALLER_VERSION?.trim();
if (version) {
  if (!/^\d+(\.\d+){1,3}$/.test(version)) {
    console.error(`LOWBALLER_VERSION must look like 0.2.0, got "${version}".`);
    process.exit(1);
  }
  manifest.version = version;
  const name = process.env.LOWBALLER_VERSION_NAME?.trim();
  if (name && name !== version) manifest.version_name = name;
}
writeFileSync(manifestPath, `${JSON.stringify(manifest, null, 2)}\n`);

const files = listFiles(outDir).sort();
const zipPath = join(root, 'release', `lowballer-${target}-${manifest.version}.zip`);
mkdirSync(join(root, 'release'), { recursive: true });
writeFileSync(
  zipPath,
  createZip(files.map((file) => ({ name: relative(outDir, file).split(sep).join('/'), data: readFileSync(file) }))),
);

console.log(`Unpacked: ${relative(root, outDir)}${sep}`);
console.log(`Package:  ${relative(root, zipPath)} (${files.length} files)`);

function listFiles(dir) {
  return readdirSync(dir).flatMap((name) => {
    const path = join(dir, name);
    return statSync(path).isDirectory() ? listFiles(path) : [path];
  });
}

/** Minimal ZIP writer (deflate, no zip64): enough for an extension package. */
function createZip(entries) {
  const local = [];
  const central = [];
  let offset = 0;
  // Fixed timestamp keeps the archive reproducible: 2026-01-01 00:00.
  const dosTime = 0;
  const dosDate = ((2026 - 1980) << 9) | (1 << 5) | 1;

  for (const { name, data } of entries) {
    const nameBytes = Buffer.from(name, 'utf8');
    const compressed = deflateRawSync(data, { level: 9 });
    const crc = crc32(data);

    const header = Buffer.alloc(30);
    header.writeUInt32LE(0x04034b50, 0);
    header.writeUInt16LE(20, 4); // version needed
    header.writeUInt16LE(0x0800, 6); // UTF-8 names
    header.writeUInt16LE(8, 8); // deflate
    header.writeUInt16LE(dosTime, 10);
    header.writeUInt16LE(dosDate, 12);
    header.writeUInt32LE(crc, 14);
    header.writeUInt32LE(compressed.length, 18);
    header.writeUInt32LE(data.length, 22);
    header.writeUInt16LE(nameBytes.length, 26);
    header.writeUInt16LE(0, 28);
    local.push(header, nameBytes, compressed);

    const entry = Buffer.alloc(46);
    entry.writeUInt32LE(0x02014b50, 0);
    entry.writeUInt16LE(20, 4); // version made by
    entry.writeUInt16LE(20, 6);
    entry.writeUInt16LE(0x0800, 8);
    entry.writeUInt16LE(8, 10);
    entry.writeUInt16LE(dosTime, 12);
    entry.writeUInt16LE(dosDate, 14);
    entry.writeUInt32LE(crc, 16);
    entry.writeUInt32LE(compressed.length, 20);
    entry.writeUInt32LE(data.length, 24);
    entry.writeUInt16LE(nameBytes.length, 28);
    entry.writeUInt32LE(offset, 42);
    central.push(entry, nameBytes);

    offset += header.length + nameBytes.length + compressed.length;
  }

  const centralSize = central.reduce((sum, b) => sum + b.length, 0);
  const end = Buffer.alloc(22);
  end.writeUInt32LE(0x06054b50, 0);
  end.writeUInt16LE(entries.length, 8);
  end.writeUInt16LE(entries.length, 10);
  end.writeUInt32LE(centralSize, 12);
  end.writeUInt32LE(offset, 16);
  return Buffer.concat([...local, ...central, end]);
}
