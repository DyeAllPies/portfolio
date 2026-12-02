#!/usr/bin/env node
// Minimal MLLP client: node engine/mllp-client.mjs [--host H] [--port P] <file.hl7>...
// Frames each file as <VT> message <FS><CR>, sends it, reads one framed reply and
// prints the MSA-1 code and the reply. Exit 0 only if every reply is AA.
import net from 'node:net';
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';

const VT = 0x0b;
const FS = 0x1c;
const CR = 0x0d;

/** Segments end in CR in HL7 v2: turn CRLF and LF into CR. */
export function normalize(text) {
  return text.replace(/\r\n|\n/g, '\r');
}

export function frame(text) {
  return Buffer.concat([Buffer.from([VT]), Buffer.from(normalize(text), 'utf8'), Buffer.from([FS, CR])]);
}

/** Returns the message inside one complete frame, or null while the frame is incomplete. */
export function unframe(buf) {
  const start = buf.indexOf(VT);
  if (start < 0) return null;
  const end = buf.indexOf(Buffer.from([FS, CR]), start + 1);
  if (end < 0) return null;
  return buf.subarray(start + 1, end).toString('utf8');
}

/** Sends one message on a new connection and resolves with the unframed reply. */
export function send(host, port, text) {
  return new Promise((resolve, reject) => {
    let received = Buffer.alloc(0);
    const socket = net.createConnection({ host, port });
    socket.setTimeout(30000, () => socket.destroy(new Error('timed out waiting for a reply')));
    socket.on('connect', () => socket.write(frame(text)));
    socket.on('data', (chunk) => {
      received = Buffer.concat([received, chunk]);
      const reply = unframe(received);
      if (reply !== null) {
        resolve(reply);
        socket.end();
      }
    });
    socket.on('error', reject);
    socket.on('close', () => reject(new Error('connection closed before a complete reply')));
  });
}

export function msaCode(reply) {
  const msa = reply.split('\r').find((s) => s.startsWith('MSA|'));
  return msa ? msa.split('|')[1] : '??';
}

export async function main(argv = process.argv.slice(2), out = console) {
  let host = 'localhost';
  let port = 6661;
  const files = [];
  for (let i = 0; i < argv.length; i++) {
    if (argv[i] === '--host') host = argv[++i];
    else if (argv[i] === '--port') port = Number(argv[++i]);
    else files.push(argv[i]);
  }
  if (files.length === 0) {
    out.error('usage: node engine/mllp-client.mjs [--host H] [--port P] <file.hl7>...');
    return 2;
  }
  let ok = true;
  for (const file of files) {
    try {
      const reply = await send(host, port, readFileSync(file, 'utf8'));
      const code = msaCode(reply);
      out.log(`${file}: ${code}`);
      out.log(reply.replace(/\r/g, '\n'));
      if (code !== 'AA') ok = false;
    } catch (err) {
      out.error(`${file}: ${err.message}`);
      ok = false;
    }
  }
  return ok ? 0 : 1;
}

if (process.argv[1] && fileURLToPath(import.meta.url) === process.argv[1]) {
  process.exitCode = await main();
}
