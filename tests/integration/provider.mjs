// A stand-in IPTV provider: an M3U, an XMLTV guide and artwork that tests can change while running.
import http from 'node:http';
import zlib from 'node:zlib';

const stamp = (d) => d.toISOString().replace(/[-:T]/g, '').slice(0, 14) + ' +0000';
const esc = (s) => s.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/"/g, '&quot;');

function png(width, height) {
  const crc = (buf) => { let c = ~0; for (const b of buf) { c ^= b; for (let k = 0; k < 8; k++) c = (c >>> 1) ^ (0xedb88320 & -(c & 1)); } return ~c >>> 0; };
  const chunk = (type, data) => {
    const body = Buffer.concat([Buffer.from(type), data]);
    const out = Buffer.alloc(body.length + 8);
    out.writeUInt32BE(data.length); body.copy(out, 4); out.writeUInt32BE(crc(body), body.length + 4);
    return out;
  };
  const head = Buffer.alloc(13); head.writeUInt32BE(width); head.writeUInt32BE(height, 4); head.set([8, 2, 0, 0, 0], 8);
  const row = Buffer.alloc(1 + width * 3, 0x60); row[0] = 0;
  return Buffer.concat([Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]), chunk('IHDR', head),
    chunk('IDAT', zlib.deflateSync(Buffer.concat(Array(height).fill(row)))), chunk('IEND', Buffer.alloc(0))]);
}

export async function startProvider(port, publicHost) {
  const base = `http://${publicHost}:${port}`;
  const state = { channels: [], programs: [], stream: null };
  const image = png(320, 180);
  const server = http.createServer((req, res) => {
    if (req.url.startsWith('/playlist.m3u')) {
      res.setHeader('content-type', 'audio/x-mpegurl');
      return res.end('#EXTM3U\n' + state.channels.map((c) =>
        `#EXTINF:-1 tvg-id="${c.id}" tvg-chno="${c.number}" tvg-logo="${base}/art.png" group-title="${c.group}",${c.name}\n${base}/stream/${c.id}.ts\n`).join(''));
    }
    if (req.url.startsWith('/guide.xml')) {
      res.setHeader('content-type', 'application/xml');
      return res.end('<?xml version="1.0" encoding="UTF-8"?>\n<tv>\n'
        + state.channels.map((c) => `<channel id="${c.id}"><display-name>${esc(c.name)}</display-name></channel>\n`).join('')
        + state.programs.map((p) => `<programme start="${stamp(p.start)}" stop="${stamp(p.stop)}" channel="${p.channel}"><title>${esc(p.title)}</title>${p.art ? `<icon src="${base}/art.png"/>` : ''}</programme>\n`).join('') + '</tv>');
    }
    if (req.url.startsWith('/art.png')) { res.setHeader('content-type', 'image/png'); return res.end(image); }
    if (req.url.startsWith('/stream/') && state.stream) { res.setHeader('content-type', 'video/mp2t'); return state.stream(res, req); }
    res.statusCode = 404; res.end();
  });
  await new Promise((ok, fail) => server.once('error', fail).listen(port, ok));
  return { base, state, close: () => { server.closeAllConnections(); server.close(); } };
}
