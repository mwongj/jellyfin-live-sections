// Starts and drives a disposable Jellyfin: a native one when JELLYFIN_BIN is set, otherwise a container.
import { execFileSync, spawn } from 'node:child_process';
import { mkdtempSync, mkdirSync, writeFileSync, cpSync, rmSync, readFileSync, openSync, closeSync, existsSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';

export const IMAGE = process.env.JELLYFIN_IMAGE ?? 'jellyfin/jellyfin:12.4';
const BIN = process.env.JELLYFIN_BIN;
export const providerHost = BIN ? '127.0.0.1' : 'host.docker.internal';
export const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const docker = (...args) => execFileSync('docker', args, { encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'], timeout: 30000, maxBuffer: 1 << 28 }).trim();

export async function until(what, check, seconds = 30) {
  const end = Date.now() + seconds * 1000;
  let last;
  while (Date.now() < end) {
    try { const value = await check(); if (value) return value; last = value; } catch (e) { last = e.message; }
    await sleep(200);
  }
  throw new Error(`Timed out waiting for ${what} (last: ${JSON.stringify(last)})`);
}

class Container {
  constructor(name, port) { this.name = name; this.port = port; this.media = '/media'; }
  create(dir) {
    this.remove();
    docker('create', '--name', this.name, '-p', `127.0.0.1:${this.port}:8096`, '--add-host', 'host.docker.internal:host-gateway', '-e', 'TZ=UTC', IMAGE);
    docker('cp', path.join(dir, 'media'), `${this.name}:/media`);
  }
  installPlugin(dir) { docker('cp', path.join(dir, 'plugins'), `${this.name}:/config/`); }
  start() { docker('start', this.name); }
  async stop() { docker('stop', '-t', '20', this.name); }
  async remove() { try { docker('rm', '-f', '-v', this.name); } catch { /* not there */ } }
  logs() { return docker('logs', this.name); }
}

class Native {
  constructor(name, port) { this.port = port; this.root = mkdtempSync(path.join(tmpdir(), `${name}-`)); this.media = path.join(this.root, 'media'); this.log = path.join(this.root, 'server.log'); }
  create(dir) {
    cpSync(path.join(dir, 'media'), this.media, { recursive: true });
    mkdirSync(path.join(this.root, 'config'));
    writeFileSync(path.join(this.root, 'config', 'network.xml'), `<?xml version="1.0" encoding="utf-8"?>\n<NetworkConfiguration><InternalHttpPort>${this.port}</InternalHttpPort><PublicHttpPort>${this.port}</PublicHttpPort><AutoDiscovery>false</AutoDiscovery><LocalNetworkAddresses><string>127.0.0.1</string></LocalNetworkAddresses></NetworkConfiguration>`);
  }
  installPlugin(dir) { cpSync(path.join(dir, 'plugins'), path.join(this.root, 'data', 'plugins'), { recursive: true }); }
  start() {
    const out = openSync(this.log, 'a');
    const web = path.join(path.dirname(BIN), 'jellyfin-web');
    this.child = spawn(BIN, ['--datadir', path.join(this.root, 'data'), '--configdir', path.join(this.root, 'config'), '--cachedir', path.join(this.root, 'cache'), '--logdir', path.join(this.root, 'log'),
      ...(existsSync(web) ? ['--webdir', web] : ['--nowebclient'])], { stdio: ['ignore', out, out], windowsHide: true, env: { ...process.env, TZ: 'UTC' } });
    closeSync(out);
  }
  async stop() {
    if (!this.child || this.child.exitCode !== null) return;
    const gone = new Promise((r) => this.child.once('exit', r));
    this.child.kill();
    await gone;
  }
  async remove() { await this.stop(); await sleep(300); rmSync(this.root, { recursive: true, force: true, maxRetries: 5, retryDelay: 300 }); }
  logs() { return readFileSync(this.log, 'utf8'); }
}

export class Jellyfin {
  constructor(name, port) { this.url = `http://127.0.0.1:${port}`; this.host = BIN ? new Native(name, port) : new Container(name, port); this.media = this.host.media; }

  #staged(fill, use) {
    const dir = mkdtempSync(path.join(tmpdir(), 'live-sections-stage-'));
    try { fill(dir); use(dir); } finally { rmSync(dir, { recursive: true }); }
  }

  create(media) {
    this.#staged((dir) => {
      for (const [file, content] of Object.entries(media)) {
        mkdirSync(path.dirname(path.join(dir, 'media', file)), { recursive: true });
        writeFileSync(path.join(dir, 'media', file), content);
      }
    }, (dir) => this.host.create(dir));
  }

  installPlugin(dll) {
    this.#staged((dir) => {
      const target = path.join(dir, 'plugins', 'Live Sections_1.0.0.0');
      mkdirSync(target, { recursive: true });
      cpSync(dll, path.join(target, path.basename(dll)));
    }, (dir) => this.host.installPlugin(dir));
  }

  async start() {
    this.host.start();
    await until('Jellyfin to start', async () => (await fetch(`${this.url}/System/Info/Public`)).ok && (await (await fetch(`${this.url}/health`)).text()) === 'Healthy', 60);
  }

  async restart() { await this.host.stop(); await this.start(); }
  remove() { return this.host.remove(); }
  logs() { return this.host.logs(); }

  async call(method, route, { token, body, raw } = {}) {
    const auth = `MediaBrowser Client="test", Device="test", DeviceId="test-${token ? 'u' : 'a'}", Version="1"` + (token ? `, Token="${token}"` : '');
    const res = await fetch(this.url + route, {
      method,
      headers: { Authorization: auth, ...(body !== undefined && { 'content-type': 'application/json' }) },
      body: body === undefined ? undefined : JSON.stringify(body),
      signal: AbortSignal.timeout(30000),
    });
    const text = await res.text();
    if (raw) return { status: res.status, text };
    if (!res.ok) throw new Error(`${method} ${route} -> ${res.status} ${text.slice(0, 300)}`);
    return text ? JSON.parse(text) : null;
  }

  async login(name, password) {
    const r = await this.call('POST', '/Users/AuthenticateByName', { body: { Username: name, Pw: password } });
    return { id: r.User.Id, token: r.AccessToken };
  }

  async setUp() {
    await until('the setup wizard', () => this.call('GET', '/Startup/User'));
    await this.call('POST', '/Startup/Configuration', { body: { UICulture: 'en-US', MetadataCountryCode: 'US', PreferredMetadataLanguage: 'en' } });
    await this.call('POST', '/Startup/User', { body: { Name: 'admin', Password: 'test-admin' } });
    await this.call('POST', '/Startup/Complete');
    this.admin = await this.login('admin', 'test-admin');
  }

  as(token = this.admin.token) {
    return {
      get: (r) => this.call('GET', r, { token }),
      post: (r, body) => this.call('POST', r, { token, body }),
      del: (r) => this.call('DELETE', r, { token }),
      raw: (m, r, body) => this.call(m, r, { token, body, raw: true }),
    };
  }

  async addLiveTv(base) {
    await this.as().post('/LiveTv/TunerHosts', { Type: 'm3u', Url: `${base}/playlist.m3u`, TunerCount: 0 });
    await this.as().post('/LiveTv/ListingProviders', { Type: 'xmltv', Path: `${base}/guide.xml`, EnableAllTuners: true });
  }

  async runTask(key) {
    const api = this.as();
    const find = async () => (await api.get('/ScheduledTasks')).find((t) => t.Key === key);
    await until(`task ${key} to be idle`, async () => (await find()).State === 'Idle');
    const before = (await find()).LastExecutionResult?.StartTimeUtc;
    await api.post(`/ScheduledTasks/Running/${(await find()).Id}`);
    const done = await until(`task ${key}`, async () => { const t = await find(); return t.State === 'Idle' && t.LastExecutionResult?.StartTimeUtc !== before && t; }, 60);
    if (done.LastExecutionResult.Status !== 'Completed') throw new Error(`${key}: ${JSON.stringify(done.LastExecutionResult)}`);
  }

  refreshGuide() { return this.runTask('RefreshGuide'); }
}
