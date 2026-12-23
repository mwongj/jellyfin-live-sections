// Adds a release to the plugin manifest. Usage: node manifest.mjs <version> <zip> <download-url> [changelog]
import { createHash } from 'node:crypto';
import { readFileSync, writeFileSync } from 'node:fs';

const [version, zip, sourceUrl, changelog = ''] = process.argv.slice(2);
if (!/^\d+\.\d+\.\d+\.\d+$/.test(version ?? '') || !zip || !sourceUrl) throw new Error('Expected <x.y.z.w> <zip> <download-url>');
const file = new URL('../manifest.json', import.meta.url);
const plugin = JSON.parse(readFileSync(file, 'utf8'))[0] ?? {
  guid: '4b0d5b57-0b7c-4c56-9d0e-6f7f2f0c9a31',
  name: 'Live Sections',
  overview: 'Live TV home rows built from channel groups',
  description: 'Home rows built from Live TV channel groups, for Moonfin. Event rows show only while something is on or starting soon. Rows for news, weather and other always-on channels show all day or during set hours.',
  owner: 'mwongj',
  category: 'Live TV',
  imageUrl: 'https://raw.githubusercontent.com/mwongj/jellyfin-live-sections/main/assets/live-sections-logo.jpeg',
  versions: [],
};
const entry = {
  version,
  changelog,
  targetAbi: '12.4.0.0',
  sourceUrl,
  checksum: createHash('md5').update(readFileSync(zip)).digest('hex'), // the format Jellyfin checks
  timestamp: new Date().toISOString().replace(/\.\d+Z$/, 'Z'),
};
const key = (v) => v.version.split('.').reduce((sum, part) => sum * 100000n + BigInt(part), 0n);
plugin.versions = [entry, ...plugin.versions.filter((v) => v.version !== version)].sort((a, b) => (key(b) > key(a) ? 1 : -1));
writeFileSync(file, `${JSON.stringify([plugin], null, 2)}\n`);
