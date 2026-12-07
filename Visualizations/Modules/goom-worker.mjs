// Optional bridge to the upstream LGPL-2.1 Goom engine. No Microsoft DLLs,
// proprietary visualization presets, font or credits assets are loaded.
import { registerHooks, stripTypeScriptTypes } from 'node:module';
import { existsSync, realpathSync, readFileSync } from 'node:fs';
import { pathToFileURL, fileURLToPath } from 'node:url';
import { once } from 'node:events';
import { endianness } from 'node:os';
import path from 'node:path';

const root = path.resolve(process.argv[2] ?? '');
const preset = Number(process.argv[3] ?? '0');
if (!Number.isInteger(preset) || preset < 0 || preset > 3) throw new Error('Invalid Goom preset');
if (endianness() !== 'LE') throw new Error('Little-endian pixel transport required');
const src = realpathSync(path.join(root, 'references', 'wmp-legacy-visualizers', 'visualizers', 'src'));
const entry = path.join(src, 'goom', 'index.ts');
if (!existsSync(entry)) throw new Error('Initialize the WMP legacy visualizers Git submodule first');

// Node 26 removed its transform-types option. Use the stable strip-only API
// and lower the five parameter-property constructors in the pinned Goom port
// in memory. No submodule files are changed; all effect logic stays upstream.
const sourceUrl = pathToFileURL(src + path.sep).href;
const parameterProperties = new Map([
  ['ifs.ts', ['rnd', 'crt']],
  ['lines.ts', ['rnd']],
  ['stars.ts', ['rnd']],
  ['tentacles.ts', ['rnd']],
  ['zoom.ts', ['rnd', 'crt']]
]);

function lowerParameterProperties(source, filename) {
  const names = parameterProperties.get(filename);
  if (!names) return source;
  let matched = false;
  source = source.replace(/constructor\(([^)]*)\)\s*\{/g, (original, parameters) => {
    const found = [...parameters.matchAll(/\bprivate\s+(\w+)\s*:/g)].map(m => m[1]);
    if (!found.length) return original;
    if (matched || found.join(',') !== names.join(','))
      throw new Error('Unexpected Goom constructor in ' + filename);
    matched = true;
    const fields = names.map(name => name + ';').join(' ');
    const args = parameters.replace(/\bprivate\s+(\w+)\s*:/g, '$1:');
    const assignments = names.map(name => 'this.' + name + ' = ' + name + ';').join(' ');
    return fields + '\n  constructor(' + args + ') { ' + assignments;
  });
  if (!matched) throw new Error('Expected Goom constructor not found in ' + filename);
  return source;
}

// Upstream uses extensionless relative imports.
registerHooks({
  resolve(specifier, context, nextResolve) {
    if (specifier.startsWith('.') && context.parentURL?.startsWith(pathToFileURL(src + path.sep).href)
        && !path.extname(specifier)) {
      const candidate = new URL(specifier + '.ts', context.parentURL);
      if (existsSync(fileURLToPath(candidate))) return nextResolve(candidate.href, context);
    }
    return nextResolve(specifier, context);
  },
  load(url, context, nextLoad) {
    if (!url.startsWith(sourceUrl) || !url.endsWith('.ts')) return nextLoad(url, context);
    const filename = fileURLToPath(url);
    let source = readFileSync(filename, 'utf8');
    if (path.dirname(filename) === path.join(src, 'goom'))
      source = lowerParameterProperties(source, path.basename(filename));
    return { format: 'module', source: stripTypeScriptTypes(source), shortCircuit: true };
  }
});

const { Goom } = await import(pathToFileURL(entry).href);
const engine = new Goom({ preset, seed: (Date.now() >>> 0), options: { showTitle: false } });
const wave = [new Uint8Array(1024).fill(128), new Uint8Array(1024).fill(128)];
const level = { wave, freq: [new Uint8Array(1024), new Uint8Array(1024)], state: 2, timeStamp: 0 };
const packetSize = 1025;
let pending = Buffer.alloc(0);

// Input is state + 512 bytes left + 512 right. Output is a fixed-size packed RGB
// surface. Stdout is reserved for binary frames; diagnostics use stderr.
for await (const chunk of process.stdin) {
  pending = Buffer.concat([pending, chunk]);
  while (pending.length >= packetSize) {
    const packet = pending.subarray(0, packetSize);
    pending = pending.subarray(packetSize);
    level.state = packet[0] === 2 ? 2 : 0;
    wave[0].set(packet.subarray(1, 513), 0);
    wave[1].set(packet.subarray(513, 1025), 0);
    level.timeStamp += 333333;
    const frame = engine.render(level);
    if (!frame) throw new Error('Goom did not return a frame');
    const bytes = Buffer.from(frame.px.buffer, frame.px.byteOffset, frame.px.byteLength);
    if (!process.stdout.write(bytes)) await once(process.stdout, 'drain');
  }
}
if (pending.length) throw new Error('Incomplete audio packet');

