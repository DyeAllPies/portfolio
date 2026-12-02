import test from 'node:test';
import assert from 'node:assert/strict';
import net from 'node:net';
import { readFileSync, writeFileSync, mkdtempSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';
import { frame, unframe, send, main } from '../mllp-client.mjs';

const here = dirname(fileURLToPath(import.meta.url));

const ack = (code) =>
  `MSH|^~\\&|LABGATEWAY|DEMO|SYNTHLAB|SYNTH-HOSP|20261130143001||ACK^R01|ACK1|P|2.5.1\rMSA|${code}|MSG00001\r`;

/**
 * Fake MLLP server on an ephemeral port. It accepts a message only if the bytes
 * start with VT and end with FS CR; otherwise it closes the socket. `reply`
 * takes the received message and the socket and answers (default: one framed ACK).
 */
async function fakeServer({ code = 'AA', reply } = {}) {
  const received = [];
  const server = net.createServer((socket) => {
    let buf = Buffer.alloc(0);
    socket.on('error', () => {});
    socket.on('data', (chunk) => {
      buf = Buffer.concat([buf, chunk]);
      if (buf[0] !== 0x0b) return socket.destroy();
      if (!(buf.length >= 3 && buf[buf.length - 2] === 0x1c && buf[buf.length - 1] === 0x0d)) return socket.destroy();
      const message = buf.subarray(1, buf.length - 2).toString('utf8');
      received.push(message);
      buf = Buffer.alloc(0);
      if (reply) reply(message, socket);
      else socket.write(frame(ack(code)));
    });
  });
  await new Promise((resolve) => server.listen(0, '127.0.0.1', resolve));
  return { port: server.address().port, received, close: () => new Promise((r) => server.close(r)) };
}

function tempFile(text) {
  const file = join(mkdtempSync(join(tmpdir(), 'mllp-')), 'm.hl7');
  writeFileSync(file, text);
  return file;
}

const quiet = { log() {}, error() {} };

test('framed round trip returns the server ACK', async () => {
  const srv = await fakeServer();
  try {
    const reply = await send('127.0.0.1', srv.port, 'MSH|^~\\&|A|B\rPID|1');
    assert.match(reply, /MSA\|AA\|MSG00001/);
    assert.deepEqual(srv.received, ['MSH|^~\\&|A|B\rPID|1']);
    assert.equal(unframe(frame('x')), 'x');
  } finally {
    await srv.close();
  }
});

test('LF and CRLF file text arrives CR-separated', async () => {
  const srv = await fakeServer();
  try {
    await send('127.0.0.1', srv.port, 'MSH|^~\\&|A\nPID|1\r\nOBX|1');
    assert.deepEqual(srv.received, ['MSH|^~\\&|A\rPID|1\rOBX|1']);
  } finally {
    await srv.close();
  }
});

test('CLI exits 1 on an AE reply and 0 on AA', async () => {
  const file = tempFile('MSH|^~\\&|A\rPID|1');
  const ae = await fakeServer({ code: 'AE' });
  const aa = await fakeServer({ code: 'AA' });
  try {
    assert.equal(await main(['--host', '127.0.0.1', '--port', String(ae.port), file], quiet), 1);
    assert.equal(await main(['--host', '127.0.0.1', '--port', String(aa.port), file], quiet), 0);
  } finally {
    await ae.close();
    await aa.close();
  }
});

test('a reply split over two TCP chunks is reassembled', async () => {
  const full = frame(ack('AA'));
  const cut = Math.floor(full.length / 2);
  const srv = await fakeServer({
    reply: (_message, socket) => {
      socket.write(full.subarray(0, cut));
      setTimeout(() => socket.write(full.subarray(cut)), 100);
    },
  });
  try {
    const reply = await send('127.0.0.1', srv.port, 'MSH|^~\\&|A\rPID|1');
    assert.equal(reply, ack('AA'));
  } finally {
    await srv.close();
  }
});

test('channel export keeps its port and URL and Accept header and four unit mappings', () => {
  const xml = readFileSync(join(here, '..', 'channels', 'lab-oru.xml'), 'utf8');
  assert.match(xml, /<port>6661<\/port>/);
  assert.match(xml, /<host>http:\/\/gateway:8080\/hl7\/oru<\/host>/);
  assert.match(xml, /<string>Accept<\/string>\s*<list>\s*<string>x-application\/hl7-v2\+er7<\/string>/);
  assert.match(xml, /'k\/ul':\s*'10\*3\/uL'/);
  assert.match(xml, /'x10\^3\/ul':\s*'10\*3\/uL'/);
  assert.match(xml, /'gm\/dl':\s*'g\/dL'/);
  assert.match(xml, /'mg\/dl':\s*'mg\/dL'/);
});
