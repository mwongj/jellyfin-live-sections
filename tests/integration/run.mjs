// End-to-end check against a real Jellyfin. Usage: node run.mjs [plugin.dll]
// Three servers run side by side. SUITE=compat, sections or overtime runs one, and KEEP=1 leaves it up.
import { spawn } from 'node:child_process';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { startProvider } from './provider.mjs';
import { Jellyfin, providerHost, sleep, until } from './server.mjs';

const here = path.dirname(fileURLToPath(import.meta.url));
const dll = process.argv[2] ?? path.join(here, '../../src/Jellyfin.Plugin.LiveSections/bin/Release/net10.0/Jellyfin.Plugin.LiveSections.dll');
const suite = process.env.SUITE;
const began = Date.now();
const took = () => `${((Date.now() - began) / 1000).toFixed(0)}s`;

if (!suite) {
  const run = (name) => new Promise((done) => {
    const child = spawn(process.execPath, [fileURLToPath(import.meta.url), dll], { env: { ...process.env, SUITE: name }, stdio: ['ignore', 'pipe', 'pipe'] });
    let text = '';
    child.stdout.on('data', (d) => { text += d; });
    child.stderr.on('data', (d) => { text += d; });
    child.once('exit', (code) => { console.log(`== ${name}\n${text}`); done(code); });
  });
  const codes = await Promise.all(['compat', 'sections', 'overtime'].map(run));
  console.log(`finished in ${took()}`);
  process.exit(codes.some(Boolean) ? 1 : 0);
}

const PLUGIN = '4b0d5b57-0b7c-4c56-9d0e-6f7f2f0c9a31';
const at = (minutes) => new Date(Date.now() + minutes * 60000);
const days = ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday'];
let failures = 0;
function check(name, actual, expected) {
  const ok = JSON.stringify(actual) === JSON.stringify(expected);
  if (!ok) failures++;
  console.log(`${ok ? 'ok  ' : 'FAIL'} [${took()}] ${name}${ok ? '' : `\n       expected ${JSON.stringify(expected).slice(0, 400)}\n       actual   ${JSON.stringify(actual)?.slice(0, 400)}`}`);
}

const offset = { compat: 0, sections: 10, overtime: 20 }[suite];
const provider = await startProvider(18099 + offset, providerHost);
const jf = new Jellyfin(`live-sections-${suite}`, 18096 + offset);
const channel = (id, number, group, name = id) => ({ id, number, group, name });
const news = [channel('news1', 10, 'News'), channel('news2', 11, 'News')];
const newsPrograms = news.map((c) => ({ channel: c.id, title: `${c.id} hour`, start: at(-30), stop: at(600), art: c.id === 'news1' }));

// Jellyfin with movies, live TV and a collection of the user's own that shares a section's name.
async function prepare() {
  await jf.start();
  await jf.setUp();
  const admin = jf.as();
  await admin.post('/Library/VirtualFolders?name=Movies&collectionType=movies&refreshLibrary=true&paths=' + encodeURIComponent(jf.media), { LibraryOptions: { TypeOptions: [{ Type: 'Movie', MetadataFetchers: [], ImageFetchers: [] }] } });
  provider.state.channels = [channel('gameA', 1, 'NFL'), channel('gameB', 2, 'NFL'), channel('gameC', 3, 'NBA'), ...news, channel('bare', 12, 'News')];
  provider.state.programs = [
    { channel: 'gameA', title: 'Bears at Lions', start: at(-20), stop: at(120), art: true },
    { channel: 'gameB', title: 'Jets at Bills', start: at(20), stop: at(200) },
    { channel: 'gameC', title: 'Bulls at Heat', start: at(90), stop: at(240) },
    ...newsPrograms];
  await jf.addLiveTv(provider.base);
  await jf.refreshGuide();
  await jf.runTask('RefreshLibrary');
  const movies = (await until('the movies', async () => { const r = await admin.get('/Items?recursive=true&includeItemTypes=Movie&sortBy=SortName'); return r.TotalRecordCount === 2 && r; })).Items;
  const own = (await admin.post(`/Collections?name=NFL&ids=${movies[0].Id}`)).Id;
  return { admin, movies, own };
}

async function compat() {
  jf.create({ 'Movie A (2001)/Movie A (2001).mp4': 'x', 'Movie B (2002)/Movie B (2002).mp4': 'x' });
  const { admin, movies, own } = await prepare();
  const root = (await admin.get(`/Items/${movies[0].Id}`)).ParentId;
  const normal = [`/Items?parentId=${own}`, `/Items?parentId=${own}&sortBy=SortName&limit=15`, `/Items?parentId=${root}`, '/Items?recursive=true&includeItemTypes=Movie&sortBy=SortName',
    `/Items?ids=${movies.map((m) => m.Id)}`, '/Items?searchTerm=Movie&recursive=true', `/Users/${jf.admin.id}/Items?parentId=${own}`, '/LiveTv/Channels', `/Items?parentId=${own}&userId=00000000000000000000000000000001`];
  const snapshot = async () => { const out = []; for (const r of normal) { const x = await admin.raw('GET', r); out.push([r, x.status, x.text.replace(/"(DateLastMediaAdded|ServerId|Etag|DateCreated)":"[^"]*",?/g, '')]); } return out; };
  await sleep(2000);
  const before = await snapshot();

  jf.installPlugin(dll);
  await jf.restart();
  const plugin = (await admin.get('/Plugins')).find((p) => p.Name === 'Live Sections');
  check('plugin is active', plugin?.Status, 'Active');
  const after = await snapshot();
  before.forEach((b, i) => check(`unchanged with plugin: ${b[0].replace(/[0-9a-f]{32}/g, 'ID')}`, after[i], b));
}

async function sections() {
  jf.create({ 'Movie A (2001)/Movie A (2001).mp4': 'x', 'Movie B (2002)/Movie B (2002).mp4': 'x' });
  jf.installPlugin(dll);
  const { admin, movies, own } = await prepare();
  const groups = await admin.get('/LiveSections/Groups');
  check('groups are listed', groups, [{ Name: 'NBA', ChannelCount: 1 }, { Name: 'News', ChannelCount: 3 }, { Name: 'NFL', ChannelCount: 2 }]);

  const id = (n) => `0000000${n}-0000-4000-8000-000000000000`;
  const section = (n, Name, Groups, Visibility, extra = {}) => ({ Id: id(n), Name, Groups, Visibility, Enabled: true, StartingSoonMinutes: 30, Overrun: 'KeepUntilChannelRemoved', IncludeChannelsWithoutGuide: Visibility !== 'WhenEventsAir', ExcludeTitlePattern: '', Hours: [], ...extra });
  const hhmm = (d) => d.toISOString().slice(11, 16);
  const allDays = { Days: days };
  const config = { TimeZoneId: 'UTC', Sections: [
    section(1, 'NFL', ['NFL'], 'WhenEventsAir'),
    section(2, 'All Sports', ['NFL', 'NBA'], 'WhenEventsAir', { StartingSoonMinutes: 120 }),
    section(3, 'News', ['News'], 'Always'),
    section(4, 'News now', ['News'], 'DuringHours', { Hours: [{ Start: hhmm(at(-60)), End: hhmm(at(60)), ...allDays }] }),
    section(5, 'News later', ['News'], 'DuringHours', { Hours: [{ Start: hhmm(at(120)), End: hhmm(at(180)), ...allDays }] })] };
  const save = (c) => admin.raw('POST', `/Plugins/${PLUGIN}/Configuration`, c);
  const load = () => admin.get(`/Plugins/${PLUGIN}/Configuration`);
  check('settings save', (await save(config)).status, 204);
  const ready = () => until('collections', async () => { const c = await load(); return c.PendingCollectionDeletes.length === 0 && c.Sections.every((s) => !/^0*(-0*)*$/.test(s.CollectionId)) && c; });
  let ids = (await ready()).Sections.map((s) => s.CollectionId);
  check('sections get their own collections', new Set([...ids.map((x) => x.replace(/-/g, '')), own]).size, 6);
  check('an hours section without hours is rejected', (await save({ ...config, Sections: [section(9, 'Bad', ['News'], 'DuringHours')] })).status, 400);

  // The same request Moonfin sends for a collection row.
  const row = (n, api = admin, extra = '') => api.get(`/Items?parentId=${ids[n - 1]}&recursive=false&startIndex=0&limit=15&fields=Overview,PrimaryImageAspectRatio&enableImageTypes=Primary,Backdrop,Thumb&imageTypeLimit=1${extra}`);
  const names = (r) => r.Items.map((i) => i.Name);
  const nfl = await row(1);
  check('live first, then starting soon', names(nfl), ['Bears at Lions', 'Upcoming: Jets at Bills']);
  check('artwork decides the card', nfl.Items.map((i) => i.Type), ['Program', 'TvChannel']);
  check('a program card names its channel', !!nfl.Items[0].ChannelId, true);
  check('both cards have an image', nfl.Items.map((i) => !!i.ImageTags.Primary), [true, true]);
  check('two groups in one section', names(await row(2)), ['Bears at Lions', 'Upcoming: Jets at Bills', 'Upcoming: Bulls at Heat']);
  check('linear section', names(await row(3)), ['news1 hour', 'news2 hour', 'bare']);
  check('inside hours', (await row(4)).TotalRecordCount, 3);
  check('outside hours', await row(5), { Items: [], TotalRecordCount: 0, StartIndex: 0 });
  check('paging', [names(await row(3, admin, '&limit=1').catch(() => admin.get(`/Items?parentId=${ids[2]}&startIndex=1&limit=1`))).length > 0, names(await admin.get(`/Items?parentId=${ids[2]}&startIndex=1&limit=1`)), (await admin.get(`/Items?parentId=${ids[2]}&startIndex=1&limit=1`)).TotalRecordCount], [true, ['news2 hour'], 3]);
  check('legacy route', names(await admin.get(`/Users/${jf.admin.id}/Items?parentId=${ids[0]}`)).length, 2);

  // Permissions
  const makeUser = async (name, policy) => {
    const u = await admin.post('/Users/New', { Name: name, Password: 'test-user' });
    await admin.post(`/Users/${u.Id}/Policy`, { ...u.Policy, ...policy });
    return { id: u.Id, api: jf.as((await jf.login(name, 'test-user')).token) };
  };
  const viewer = await makeUser('viewer', {});
  const noTv = await makeUser('notv', { EnableLiveTvAccess: false });
  const channels = (await admin.get('/LiveTv/Channels')).Items;
  const blocked = await admin.get(`/Items/${channels.find((c) => c.Name === 'news2').Id}`);
  await admin.post(`/Items/${blocked.Id}`, { ...blocked, Tags: ['adults'] });
  const limited = await makeUser('limited', { BlockedTags: ['adults'] });
  check('an ordinary user sees the row', names(await row(1, viewer.api)).length, 2);
  check('no Live TV access, no items', (await row(1, noTv.api)).TotalRecordCount, 0);
  check('blocked channels stay hidden', names(await row(3, limited.api)), ['news1 hour', 'bare']);
  const spoof = await viewer.api.raw('GET', `/Items?parentId=${ids[0]}&userId=${jf.admin.id}`);
  check("another user's items are refused", [spoof.status >= 400, /Bears/.test(spoof.text)], [true, false]);
  check('no token, no items', (await jf.call('GET', `/Items?parentId=${ids[0]}`, { raw: true })).status, 401);
  check('settings need an admin', (await viewer.api.raw('GET', '/LiveSections/Groups')).status, 403);

  // Restarts, renames, hand-deleted collections and removed sections
  await admin.del(`/Items/${ids[2]}`);
  await jf.restart();
  let c = await ready();
  check('collection IDs survive a restart and a manual delete', c.Sections.map((s) => s.CollectionId), ids);
  check('the row still works', names(await row(3)).length, 3);
  await save({ ...c, Sections: [{ ...c.Sections[0], Name: 'Football', CollectionId: own }, c.Sections[2]] });
  c = await until('the rename', async () => { const x = await ready(); return (await admin.get(`/Items/${ids[0]}`)).Name === 'Football' && x; });
  check('a client cannot repoint a section', c.Sections.map((s) => s.CollectionId), [ids[0], ids[2]]);
  const left = async () => (await admin.get('/Items?recursive=true&includeItemTypes=BoxSet&sortBy=SortName')).Items.map((i) => i.Name);
  await until('removed sections to go', async () => (await left()).length === 3, 20);
  await jf.runTask('RefreshLibrary');
  check('only the plugin\'s collections were removed, and names survive a scan', await left(), ['Football', 'News', 'NFL']);
  check("the user's own NFL collection is intact", (await admin.get(`/Items?parentId=${own}`)).Items.map((i) => i.Id), [movies[0].Id]);


  const errors = jf.logs().split('\n').filter((l) => /\[(ERR|FTL)\]/.test(l) && /LiveSections/.test(l));
  check('no plugin errors in the log', errors, []);
}

async function overtime() {
  jf.create({ 'Movie A (2001)/Movie A (2001).mp4': 'x', 'Movie B (2002)/Movie B (2002).mp4': 'x' });
  jf.installPlugin(dll);
  const { admin, own } = await prepare();
  const id = (n) => `0000000${n}-0000-4000-8000-000000000000`;
  const section = (n, Name, Groups, Visibility, extra = {}) => ({ Id: id(n), Name, Groups, Visibility, Enabled: true, StartingSoonMinutes: 30, Overrun: 'KeepUntilChannelRemoved', IncludeChannelsWithoutGuide: Visibility !== 'WhenEventsAir', ExcludeTitlePattern: '', Hours: [], ...extra });
  const hhmm = (d) => d.toISOString().slice(11, 16);
  const allDays = { Days: days };
  const config = { TimeZoneId: 'UTC', Sections: [
    section(1, 'NFL', ['NFL'], 'WhenEventsAir'),
    section(2, 'All Sports', ['NFL', 'NBA'], 'WhenEventsAir', { StartingSoonMinutes: 120 }),
    section(3, 'News', ['News'], 'Always'),
    section(4, 'News now', ['News'], 'DuringHours', { Hours: [{ Start: hhmm(at(-60)), End: hhmm(at(60)), ...allDays }] }),
    section(5, 'News later', ['News'], 'DuringHours', { Hours: [{ Start: hhmm(at(120)), End: hhmm(at(180)), ...allDays }] })] };
  const save = (c) => admin.raw('POST', `/Plugins/${PLUGIN}/Configuration`, c);
  const load = () => admin.get(`/Plugins/${PLUGIN}/Configuration`);
  check('settings save', (await save(config)).status, 204);
  const ready = () => until('collections', async () => { const c = await load(); return c.PendingCollectionDeletes.length === 0 && c.Sections.every((s) => !/^0*(-0*)*$/.test(s.CollectionId)) && c; });
  let ids = (await ready()).Sections.map((s) => s.CollectionId);
  check('sections get their own collections', new Set([...ids.map((x) => x.replace(/-/g, '')), own]).size, 6);
  check('an hours section without hours is rejected', (await save({ ...config, Sections: [section(9, 'Bad', ['News'], 'DuringHours')] })).status, 400);

  // The same request Moonfin sends for a collection row.
  const row = (n, api = admin, extra = '') => api.get(`/Items?parentId=${ids[n - 1]}&recursive=false&startIndex=0&limit=15&fields=Overview,PrimaryImageAspectRatio&enableImageTypes=Primary,Backdrop,Thumb&imageTypeLimit=1${extra}`);
  const names = (r) => r.Items.map((i) => i.Name);
  // A game ends but runs long, the guide forgets it, then the channel goes away.
  const end = new Date(Math.ceil(Date.now() / 1000) * 1000 + 15000);
  provider.state.channels = [channel('gameD', 4, 'NFL'), ...news];
  provider.state.programs = [{ channel: 'gameD', title: 'Packers at Rams', start: at(-180), stop: end }, ...newsPrograms];
  await jf.refreshGuide();
  await until('the new game', async () => names(await row(1)).join() === 'Packers at Rams', 20);
  check('finished channels leave after a guide refresh', names(await row(1)), ['Packers at Rams']);
  check('seen live before its guide end', Date.now() < end.getTime(), true);
  await sleep(Math.max(0, end - Date.now()) + 1000);
  provider.state.programs = newsPrograms;
  await jf.refreshGuide();
  await sleep(16000);
  check('an overrun outlasts its guide entry', names(await row(1)), ['Packers at Rams']);
  provider.state.channels = news;
  await jf.refreshGuide();
  await until('the row to empty', async () => (await row(1)).TotalRecordCount === 0, 20);
  check('the row is empty once the channel is gone', (await row(1)).Items, []);

}

try {
  await ({ compat, sections, overtime }[suite]());
} catch (e) {
  failures++;
  console.error('FAIL', e.message);
  try { console.error(jf.logs().split('\n').filter((l) => /\[(ERR|FTL|WRN)\]|LiveSections/.test(l)).slice(-8).join('\n')); } catch { /* no container */ }
} finally {
  provider.close();
  if (!process.env.KEEP) await jf.remove();
}
console.log(failures ? `${failures} failed` : 'all passed', `in ${took()}`);
process.exit(failures ? 1 : 0);
