// Original MIT-licensed preset scripts only; no original Windows Media Player
// or Visolu preset files are loaded. TypeScript is a pinned runtime dependency.
import { registerHooks } from 'node:module';
import { existsSync, realpathSync, readFileSync } from 'node:fs';
import { pathToFileURL, fileURLToPath } from 'node:url';
import { once } from 'node:events';
import path from 'node:path';
import ts from 'typescript';

const root = path.resolve(process.argv[2] ?? '');
const preset = Number(process.argv[3] ?? '0');
const src = realpathSync(path.join(root, 'references', 'wmp-legacy-visualizers', 'visualizers', 'src'));
const sourceUrl = pathToFileURL(src + path.sep).href;
registerHooks({
  resolve(specifier, context, nextResolve) {
    if (specifier.startsWith('.') && context.parentURL?.startsWith(sourceUrl)) {
      const candidate = new URL(specifier, context.parentURL);
      if (candidate.search === '?raw') return { url: candidate.href, shortCircuit: true };
      if (!path.extname(candidate.pathname)) {
        for (const suffix of ['.ts', '/index.ts']) {
          const target = new URL(candidate.href + suffix);
          if (existsSync(fileURLToPath(target))) return nextResolve(target.href, context);
        }
      }
    }
    return nextResolve(specifier, context);
  },
  load(url, context, nextLoad) {
    if (!url.startsWith(sourceUrl)) return nextLoad(url, context);
    const u = new URL(url);
    if (u.search === '?raw') {
      return { format: 'module', source: 'export default ' + JSON.stringify(readFileSync(fileURLToPath(u), 'utf8')), shortCircuit: true };
    }
    if (!u.pathname.endsWith('.ts')) return nextLoad(url, context);
    const source = ts.transpileModule(readFileSync(fileURLToPath(u), 'utf8'), {
      compilerOptions: { target: ts.ScriptTarget.ES2022, module: ts.ModuleKind.ESNext, isolatedModules: true },
      fileName: fileURLToPath(u)
    }).outputText;
    return { format: 'module', source, shortCircuit: true };
  }
});
const { TwistedPixel } = await import(pathToFileURL(path.join(src, 'twistedpixel', 'index.ts')).href);
const { OWN } = await import(pathToFileURL(path.join(src, 'twistedpixel', 'own', 'index.ts')).href);
const names = ['Aurora Fold.js','Copper Loom.vbs','Ember Drift.vbs','Glass Orchid.vbs','Moth Lantern.vbs','Night Ferry.vbs','Pollen Storm.vbs','Prism Tunnel.vbs','Quartz Bloom.vbs','Signal Garden.js','Tidal Lattice.vbs','Velvet Pulse.vbs'];
if (!Number.isInteger(preset) || preset < 0 || preset >= names.length || !(names[preset] in OWN))
  throw new Error('Invalid original script preset');
const name = names[preset];
let tick = 1000;
const width = 320, height = 240;
const engine = new TwistedPixel({
  width, height, options: { clock: () => tick, desiredFps: 30, disablePresetFps: true },
  presets: { names: [name], source: n => n === name ? OWN[name] : null }
});
const wave = [new Uint8Array(1024).fill(128), new Uint8Array(1024).fill(128)];
const freq = [new Uint8Array(1024), new Uint8Array(1024)];
const level = { wave, freq, state: 2, timeStamp: 0 };
const real = new Float64Array(1024), imag = new Float64Array(1024);
function spectrum(input, output) {
  for (let i = 0, j = 0; i < 1024; i++) {
    real[j] = (input[i] - 128) / 128 * (.5 - .5 * Math.cos(2 * Math.PI * i / 1023));
    imag[j] = 0;
    let bit = 512;
    while (bit && (j & bit)) { j ^= bit; bit >>= 1; }
    j ^= bit;
  }
  for (let size = 2; size <= 1024; size *= 2) {
    for (let k = 0; k < size / 2; k++) {
      const a = -2 * Math.PI * k / size, c = Math.cos(a), s = Math.sin(a);
      for (let j = k; j < 1024; j += size) {
        const q = j + size / 2;
        const r = real[q] * c - imag[q] * s, im = real[q] * s + imag[q] * c;
        real[q] = real[j] - r; imag[q] = imag[j] - im;
        real[j] += r; imag[j] += im;
      }
    }
  }
  output.fill(0);
  for (let k = 0; k < 512; k++) {
    const value = Math.hypot(real[k], imag[k]) / 256;
    output[k] = Math.min(255, Math.round(255 * Math.sqrt(value)));
  }
}
let pending = Buffer.alloc(0), last = new Uint32Array(width * height);
for await (const chunk of process.stdin) {
  pending = Buffer.concat([pending, chunk]);
  while (pending.length >= 2049) {
    const packet = pending.subarray(0, 2049);
    pending = pending.subarray(2049);
    level.state = packet[0] === 2 ? 2 : 0;
    wave[0].set(packet.subarray(1, 1025)); wave[1].set(packet.subarray(1025));
    spectrum(wave[0], freq[0]); spectrum(wave[1], freq[1]);
    tick += 34; level.timeStamp += 340000;
    const frame = engine.render(level);
    if (frame) {
      if (frame.w !== width || frame.h !== height) throw new Error('Unexpected frame size');
      last = frame.px;
    }
    const bytes = Buffer.from(last.buffer, last.byteOffset, last.byteLength);
    if (!process.stdout.write(bytes)) await once(process.stdout, 'drain');
  }
}
if (pending.length) throw new Error('Incomplete audio packet');
