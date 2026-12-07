// Superluminal's original effect pool using the upstream MIT-licensed
// Alchemy scheduler. The reference pool and slots are replaced before render.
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
const { Engine } = await import(pathToFileURL(path.join(src, 'alchemy.ts')).href);
const { Effect } = await import(pathToFileURL(path.join(src, 'effect.ts')).href);
const { A } = await import(pathToFileURL(path.join(src, 'ns.ts')).href);
const width = 480, height = 300;
const tau = 2 * Math.PI;
const clamp = (v, lo, hi) => Math.max(lo, Math.min(hi, v));
const random = () => A.rand() / 32767;
const mix = (a,b,f) => {
  const i = 256-f;
  return (((((a>>>16)&255)*i+((b>>>16)&255)*f)>>8)<<16) |
    (((((a>>>8)&255)*i+((b>>>8)&255)*f)>>8)<<8) |
    (((a&255)*i+(b&255)*f)>>8);
};
function sample(p,w,h,x,y) {
  if(x<0||y<0||x>=w-1||y>=h-1) return 0;
  const ix=x|0,iy=y|0,fx=((x-ix)*256)|0,fy=((y-iy)*256)|0,k=iy*w+ix;
  return mix(mix(p[k],p[k+1],fx),mix(p[k+w],p[k+w+1],fx),fy);
}
function tint(h) {
  const r=Math.round(255*(.5+.5*Math.cos(tau*h)));
  const g=Math.round(255*(.5+.5*Math.cos(tau*(h+.333))));
  const b=Math.round(255*(.5+.5*Math.cos(tau*(h+.667))));
  return (r<<16)|(g<<8)|b;
}
function add(p,w,h,x,y,color,strength) {
  if(x<0||y<0||x>=w||y>=h) return;
  const k=y*w+x,v=p[k];
  const r=Math.min(255,((v>>>16)&255)+((((color>>>16)&255)*strength)>>8));
  const g=Math.min(255,((v>>>8)&255)+((((color>>>8)&255)*strength)>>8));
  const b=Math.min(255,(v&255)+(((color&255)*strength)>>8));
  p[k]=(r<<16)|(g<<8)|b;
}
function line(p,w,h,x0,y0,x1,y1,color,strength) {
  x0=Math.round(x0);y0=Math.round(y0);x1=Math.round(x1);y1=Math.round(y1);
  let dx=Math.abs(x1-x0),dy=-Math.abs(y1-y0),sx=x0<x1?1:-1,sy=y0<y1?1:-1,err=dx+dy;
  while(true) {
    add(p,w,h,x0,y0,color,strength);
    add(p,w,h,x0+1,y0,color,strength>>3);
    add(p,w,h,x0,y0+1,color,strength>>3);
    if(x0===x1&&y0===y1) break;
    const e=err*2;
    if(e>=dy){err+=dy;x0+=sx;}
    if(e<=dx){err+=dx;y0+=sy;}
  }
}
function energy(ctx) {
  let sum=0;
  for(let i=0;i<1024;i+=16) {
    sum+=Math.abs(ctx.level.wave[0][i]-128)+Math.abs(ctx.level.wave[1][i]-128);
  }
  return Math.min(1,sum/(128*128)*1.8);
}
class Drift extends Effect {
  constructor(){super();this.name='Studio flow';this.category=3;this.weight=1;this.angle=.0;this.target=.0;this.shear=0;}
  randomize(){this.target=(random()-.5)*.065;this.shear=1+random()*5;}
  render(ctx){
    const {w,h}=ctx,src=ctx.A.px,dst=ctx.B.px,t=ctx.frame*.022;
    this.angle+=(this.target-this.angle)*.035;
    const bass=clamp(ctx.bass,0,1),z=1-.012-bass*.017,a=this.angle+.008*Math.sin(t*.6);
    const c=Math.cos(a)*z,s=Math.sin(a)*z;
    const cx=w*(.5+.15*Math.sin(t*.23)),cy=h*(.5+.12*Math.cos(t*.17));
    const fade=ctx.bigBeat?247:241;
    for(let y=0;y<h;y++){
      const dy=y-cy, bend=this.shear*Math.sin(y*.027+t*.9);
      let u=cx-c*cx-s*dy+bend,v=cy-s*cx+c*dy;
      for(let x=0;x<w;x++,u+=c,v+=s){
        const q=sample(src,w,h,u,v);
        dst[y*w+x]=((((q>>>16)&255)*fade>>8)<<16)|((((q>>>8)&255)*fade>>8)<<8)|((q&255)*fade>>8);
      }
    }
    src.set(dst);
  }
}
class StudioLines extends Effect {
  constructor(style) { super();this.category=4;this.weight=1;this.name=['Angular fans','Folded panes','Interlaced rays','Crossed currents'][style];this.style=style;this.hue=0;this.phase=0; }
  randomize(){this.hue=random();this.phase=random()*tau;this.turn=(random()-.5)*.75;}
  render(ctx){
    const {w,h}=ctx,p=ctx.A.px,t=ctx.frame*.021,volume=energy(ctx);
    const bass=clamp(ctx.bass,0,1);
    const fade=this.state===1?Math.min(1,(this.stateFrames+1)/Math.max(1,this.transitionLen)):this.state===2?Math.max(0,1-this.stateFrames/Math.max(1,this.transitionLen)):1;
    const strength=Math.round((14+115*volume+34*bass)*(.22+.78*fade));
    const hue=this.hue+t*.032;
    if(this.style===0||this.style===2){
      const count=this.style===0?9:6;
      for(let j=0;j<count;j++){
        const a=this.phase+t*this.turn+j*.13,co=Math.cos(a),si=Math.sin(a);
        const cx=w*(.5+.27*Math.cos(t*.39+this.phase+j*.19)),cy=h*(.5+.28*Math.sin(t*.33+this.phase+j*.26));
        const wave=ctx.level.wave[j&1],color=tint(hue+j*.047);
        let ox=0,oy=0;
        for(let k=0;k<=36;k++){
          const u=k/36,along=(u-.5)*w*(.85+.22*bass);
          const bend=(wave[Math.min(1023,k*28)]-128)*.24 + (j-(count-1)/2)*(u-.2)*6;
          const fold=this.style===2?Math.abs(u-.53)*110:Math.abs(u-.72)*24;
          const side=bend+fold*Math.sin(t*.7+this.phase);
          const x=cx+along*co-side*si,y=cy+along*si+side*co;
          if(k)line(p,w,h,ox,oy,x,y,color,strength);
          ox=x;oy=y;
        }
      }
    }else if(this.style===1){
      const cx=w*(.5+.16*Math.sin(t*.35+this.phase)),cy=h*(.5+.12*Math.cos(t*.46));
      for(let k=0;k<7;k++){
        const r=(32+k*29)*(1+.22*bass),a=this.phase+t*.23+k*.12;
        const x=[],y=[];
        for(let j=0;j<5;j++){
          const theta=a+j*tau/5;
          const wobble=(ctx.level.wave[j&1][(j*117+k*53)&1023]-128)*.11;
          x.push(cx+(r+wobble)*Math.cos(theta));y.push(cy+(r+wobble)*Math.sin(theta)*.7);
        }
        for(let j=0;j<5;j++){
          line(p,w,h,x[j],y[j],x[(j+1)%5],y[(j+1)%5],tint(hue+k*.07+j*.035),strength);
          if(k%2===0)line(p,w,h,x[j],y[j],x[(j+2)%5],y[(j+2)%5],tint(hue+.2),strength>>1);
        }
      }
    }else{
      for(let j=0;j<8;j++){
        const color=tint(hue+j*.085),wave=ctx.level.wave[j&1];
        let ox=0,oy=0;
        for(let k=0;k<=40;k++){
          const u=k/40,x=u*w;
          const y=h*(.13+j*.105)+Math.sin(u*5+t*.47+this.phase+j*.4)*48+(wave[Math.min(1023,k*25)]-128)*.27;
          if(k)line(p,w,h,ox,oy,x,y,color,strength);
          ox=x;oy=y;
        }
      }
    }
  }
}
const engine = new Engine({width,height,options:{fps:30,backgroundColor:0,intended:false}});
// Custom-only pool and cycle. Never call setPreset() or create() afterwards:
// those methods would restore the reference engine's original effect pool.
const effects=[new Drift(),...Array.from({length:4},(_,i)=>new StudioLines(i))];
engine.pool=effects;
const slot=(index,category,minDur,maxDur)=>({index,category,minCount:1,maxCount:1,minDur,maxDur,flags:0,bias:1,active:[],framesLeft:0});
engine.cycle={minFrames:300,maxFrames:1500,weight:1,slots:[slot(1,3,140,360),slot(2,4,120,310),slot(3,4,180,420)]};
engine.seed(Date.now()>>>0);
let tick=1000;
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
    // Continue transporting and fading the field during digital silence.
    level.state = 2;
    wave[0].set(packet.subarray(1, 1025)); wave[1].set(packet.subarray(1025));
    spectrum(wave[0], freq[0]); spectrum(wave[1], freq[1]);
    tick += 34; level.timeStamp += 340000;
    if (engine.pool !== effects) throw new Error('Unexpected effect pool');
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
