// Adapter only: imports the pinned upstream engines unchanged. No WMP DLLs are loaded.
// Keep stdout exclusively for packed pixel frames (or explicit catalog/test output).
import { registerHooks } from 'node:module';
import { existsSync, realpathSync, readFileSync } from 'node:fs';
import { pathToFileURL, fileURLToPath } from 'node:url';
import { once } from 'node:events';
import path from 'node:path';
import ts from 'typescript';

const root = path.resolve(process.argv[2] ?? '');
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

const { PRESETS, createEngine, makeLevel, samplingOf } =
  await import(pathToFileURL(path.join(src, 'index.ts')).href);
const { versionsOf } = await import(pathToFileURL(path.join(src, 'catalog.ts')).href);
const { WmpAnalyzer } = await import(pathToFileURL(path.join(src, 'audio', 'wmp.ts')).href);

// The upstream engine only needs a canvas for presentation. Avalonia presents the raw surface.
class HeadlessCanvas {
  constructor(width, height) { this.width = width; this.height = height; }
  getContext() { return null; }
}
globalThis.OffscreenCanvas ??= HeadlessCanvas;
const width = 640, height = 480;
const level = makeLevel();
const pcm = new Int16Array(4096);
const output = new Uint32Array(width * height);
let analyzer, rate = 0, engine, entry, build, smooth, fixed;

// Picture Viz expects a photo folder or cover art. System loopback has neither.
// Supply original local abstract artwork rather than shipping any album art.
function makePictures() {
  const w=352,h=320;
  return Array.from({length:4},(_,n)=>{
    const rgb=new Uint8Array(w*h*3);
    for(let y=0;y<h;y++) for(let x=0;x<w;x++){
      const u=(x+.5)/w,v=(y+.5)/h;
      const r=Math.hypot(u-.5,v-.5);
      const a=Math.atan2(v-.5,u-.5);
      const stripes=.5+.5*Math.sin(14*r-4*a+n*2);
      const edge=Math.max(0,1-r*1.6);
      const k=(y*w+x)*3;
      for(let c=0;c<3;c++) rgb[k+c]=Math.round(255*edge*(.22+.78*stripes)*
        (.5+.5*Math.cos(6.28*(u*.7+v*.35+n*.24+c/3))));
    }
    return {w,h,rgb};
  });
}
const pictures=makePictures();

function select(index) {
  entry = PRESETS[index];
  if (!entry) throw new Error('Unknown catalog preset: ' + index);
  const v = versionsOf(entry.vis, entry.preset)[1];
  build = v <= 8 ? 'wmp7' : v <= 10 ? 'wmp9' : v === 11 ? 'wmp11' : 'wmp12';
  fixed = entry.vis === 'musical';
  smooth = samplingOf(entry.vis, entry.preset) === 'smooth';
  analyzer = undefined;
  engine = createEngine(entry.vis, new HeadlessCanvas(width, height),
    { preset: entry.preset, scale: 'original', options: { fps: 30 } });
  if (entry.vis.startsWith("pictureviz")) engine.setPictures(pictures);
  output.fill(0);
}

function render(packet, timestamp) {
  const sampleRate = packet.readUInt32LE(1);
  if (sampleRate < 8000 || sampleRate > 384000) throw new Error('Invalid sample rate');
  if (!analyzer || rate !== sampleRate) {
    rate = sampleRate;
    analyzer = new WmpAnalyzer(rate, 2, build);
  }
  // The host supplies the newest 2048-frame PCM window, not a continuous stream;
  // analyze it independently, rather than pretending overlapped snapshots are contiguous.
  for (let i = 0; i < pcm.length; i++) pcm[i] = packet.readInt16LE(5 + i * 2);
  analyzer.reset();
  analyzer.process(pcm, 2048, timestamp);
  level.state = packet[0];
  level.timeStamp = timestamp;
  for (let c = 0; c < 2; c++) {
    level.wave[c].set(analyzer.wave[c]);
    level.freq[c].set((fixed ? analyzer.fixed : analyzer.freq)[c]);
  }
  const frame = engine.render(level);
  if (!frame) return;
  const { w, h, px } = frame;
  if (w === width && h === height) { output.set(px); return; }
  if (smooth) {
    // Bilinear display-only resampling; the raw engine keeps its native size.
    for (let y=0; y<height; y++) {
      const sy = Math.max(0, Math.min(h-1, (y+.5)*h/height-.5));
      const y0 = Math.floor(sy), y1 = Math.min(h-1,y0+1), fy=sy-y0;
      for (let x=0; x<width; x++) {
        const sx=Math.max(0,Math.min(w-1,(x+.5)*w/width-.5));
        const x0=Math.floor(sx), x1=Math.min(w-1,x0+1), fx=sx-x0;
        const a=px[y0*w+x0], b=px[y0*w+x1], c=px[y1*w+x0], d=px[y1*w+x1];
        let p=0;
        for (const shift of [0,8,16]) {
          const top=((a>>>shift)&255)*(1-fx)+((b>>>shift)&255)*fx;
          const bottom=((c>>>shift)&255)*(1-fx)+((d>>>shift)&255)*fx;
          p|=Math.round(top*(1-fy)+bottom*fy)<<shift;
        }
        output[y*width+x]=p;
      }
    }
  } else {
    for (let y=0; y<height; y++) {
      const row=Math.min(h-1,Math.floor((y+.5)*h/height))*w;
      for(let x=0; x<width; x++)
        output[y*width+x]=px[row+Math.min(w-1,Math.floor((x+.5)*w/width))];
    }
  }
}
const packetSize = 5 + pcm.length * 2;
if (process.argv[3] === '--catalog') {
  process.stdout.write(JSON.stringify(PRESETS));
} else if (process.argv[3] === '--smoke') {
  const packet = Buffer.alloc(packetSize);
  packet[0]=2; packet.writeUInt32LE(48000,1);
  for (let i=0;i<2048;i++) {
    packet.writeInt16LE(Math.round(14000*Math.sin(i*.08)+5000*Math.sin(i*.31)),5+4*i);
    packet.writeInt16LE(Math.round(13000*Math.sin(i*.083)+5000*Math.sin(i*.37)),7+4*i);
  }
  let errors=0;
  const first=Number(process.argv[4]??0), end=Number(process.argv[5]??PRESETS.length);
  const frames=Number(process.argv[6]??3);
  for(let i=first;i<end;i++){
    try { select(i); for(let f=0;f<frames;f++) render(packet,f*333333);
      console.log(i,entry.group,entry.name,'ok', output.some(p=>p!==0)?'nonblack':'black');
    } catch(e) { errors++; console.error(i, PRESETS[i], e.stack); }
  }
  process.exitCode=errors?1:0;
} else {
  // Suppress any upstream debug logging on the binary transport.
  console.log = (...args) => console.error(...args);
  select(Number(process.argv[3]));
  let pending=Buffer.alloc(0);
  const started=performance.now();
  for await (const chunk of process.stdin) {
    pending=Buffer.concat([pending,chunk]);
    while(pending.length>=packetSize){
      render(pending.subarray(0,packetSize),Math.round((performance.now()-started)*10000));
      pending=pending.subarray(packetSize);
      if (!process.stdout.write(Buffer.from(output.buffer))) await once(process.stdout,'drain');
    }
  }
  if(pending.length) throw new Error('Incomplete audio packet');
}
