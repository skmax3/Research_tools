// 動画を軽くする部分（clip-send/video.js の compress）の確認。ブラウザ（Playwright の Chromium）と ffmpeg が要る。
// 元の動画を ffmpeg で作り、ページの中で compress を動かして、できた動画を ffprobe・ffmpeg で調べる。
// 使い方: NODE_PATH=$(npm root -g) node clip-send/test/video-compress.mjs
import { execFileSync, spawnSync } from 'node:child_process';
import fs from 'node:fs';
import http from 'node:http';
import os from 'node:os';
import path from 'node:path';
import { createRequire } from 'node:module';
import { fileURLToPath } from 'node:url';

const require = createRequire(import.meta.url);
const here = path.dirname(fileURLToPath(import.meta.url));
const root = path.resolve(here, '../..');
let fail = 0;
const ok = (c, m) => { console.log((c ? 'PASS ' : 'FAIL ') + m); if (!c) fail++; };
const sh = (c, a) => execFileSync(c, a, { encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] });
let chromium;
try { ({ chromium } = require('playwright')); sh('ffmpeg', ['-version']); } catch { console.log('Playwright か ffmpeg がないので、この確認はできません'); process.exit(0); }

const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'video-compress-'));
const f = (n) => path.join(dir, n);
const gen = (out, src, extra) => sh('ffmpeg', ['-y', '-v', 'error', '-f', 'lavfi', '-i', src, ...extra, out]);
// 細かい模様の動画（画質を見る）、音声つき（音声がそのままか見る）、縦向き（向きが残るか見る）、すでに軽い動画
gen(f('detail.mp4'), 'mandelbrot=size=1920x1080:rate=30:end_scale=0.02', ['-t', '6', '-c:v', 'libx264', '-preset', 'veryfast', '-b:v', '20M', '-bf', '2', '-pix_fmt', 'yuv420p', '-an']);
sh('ffmpeg', ['-y', '-v', 'error', '-f', 'lavfi', '-i', 'testsrc2=size=1920x1080:rate=30:duration=6', '-f', 'lavfi', '-i', 'sine=frequency=440:duration=6',
  '-c:v', 'libx264', '-preset', 'veryfast', '-b:v', '18M', '-bf', '2', '-g', '60', '-pix_fmt', 'yuv420p', '-c:a', 'aac', '-b:a', '128k', f('audio0.mp4')]);
sh('ffmpeg', ['-y', '-v', 'error', '-display_rotation', '90', '-i', f('audio0.mp4'), '-c', 'copy', f('audio.mov')]);
sh('ffmpeg', ['-y', '-v', 'error', '-f', 'lavfi', '-i', 'testsrc2=size=640x360:rate=30:duration=3', '-f', 'lavfi', '-i', 'sine=duration=3', '-c:v', 'libx264', '-b:v', '300k', '-c:a', 'aac', f('light.mp4')]);
fs.writeFileSync(f('notvideo.mp4'), 'これは動画ではありません');

// ページを配る（localhost は、WebCodecs が使える安全な場所として扱われる）
const server = http.createServer((req, res) => {
  const p = path.join(root, decodeURIComponent(req.url.split('?')[0]));
  if (req.url.startsWith('/clip-send/test/blank.html')) { res.writeHead(200, { 'content-type': 'text/html; charset=utf-8' }); res.end('<!doctype html><meta charset="utf-8"><input type="file" id="vf">'); return; }
  if (!p.startsWith(root) || !fs.existsSync(p) || fs.statSync(p).isDirectory()) { res.writeHead(404); res.end(); return; }
  res.writeHead(200, { 'content-type': (p.endsWith('.js') ? 'text/javascript' : 'text/html') + '; charset=utf-8' }); res.end(fs.readFileSync(p));
});
await new Promise((r) => server.listen(0, '127.0.0.1', r));
const base = `http://localhost:${server.address().port}`;

const browser = await chromium.launch();
const page = await browser.newPage();
const errors = []; page.on('pageerror', (e) => errors.push(e.message));
await page.goto(base + '/clip-send/test/blank.html');
await page.addScriptTag({ url: base + '/clip-send/video.js' });
const run = async (name) => {
  await page.setInputFiles('#vf', f(name));
  return page.evaluate(async () => {
    const file = document.querySelector('#vf').files[0]; let skip = null; const prog = [];
    const r = await VideoLite.compress(file, { onSkip: (w) => { skip = w; }, onProgress: (x) => prog.push(x) });
    if (!r) return { skip };
    const buf = new Uint8Array(await r.blob.arrayBuffer()); let s = '';
    for (let i = 0; i < buf.length; i += 0x8000) s += String.fromCharCode.apply(null, buf.subarray(i, i + 0x8000));
    return { b64: btoa(s), size: r.blob.size, src: file.size, bitrate: r.bitrate, progMax: Math.max(...prog), progMono: prog.every((x, i) => i === 0 || x >= prog[i - 1]) };
  });
};
const probe = (file) => JSON.parse(sh('ffprobe', ['-v', 'error', '-print_format', 'json', '-show_streams', '-show_format', file]));
const audioMd5 = (file) => sh('ffmpeg', ['-v', 'error', '-i', file, '-map', '0:a:0', '-f', 'md5', '-']).trim();

for (const name of ['detail.mp4', 'audio0.mp4', 'audio.mov']) {
  const r = await run(name);
  ok(!r.skip, `${name}: 軽くできる ${r.skip || ''}`);
  if (r.skip) continue;
  const out = f('out-' + name);
  fs.writeFileSync(out, Buffer.from(r.b64, 'base64'));
  console.log(`   ${(r.src / 1048576).toFixed(1)}MB → ${(r.size / 1048576).toFixed(1)}MB（${Math.round(r.size / r.src * 100)}%）`);
  ok(r.size < r.src * 0.85, `${name}: 15% 以上軽くなる`);
  ok(r.progMax >= 1 && r.progMono, `${name}: 進み具合が 0→1 で増える`);
  const e = spawnSync('ffmpeg', ['-v', 'error', '-i', out, '-f', 'null', '-'], { encoding: 'utf8' }).stderr.trim();
  ok(e === '', `${name}: ffmpeg がエラーなく最後まで読める ${e.slice(0, 80)}`);
  const pa = probe(f(name)), pb = probe(out);
  const sv = pa.streams.find((s) => s.codec_type === 'video'), ov = pb.streams.find((s) => s.codec_type === 'video');
  ok(ov.codec_name === 'h264' && ov.width === sv.width && ov.height === sv.height, `${name}: H.264・同じ大きさ（${ov.width}x${ov.height}）`);
  ok(ov.nb_frames === sv.nb_frames, `${name}: コマ数が同じ（${sv.nb_frames} → ${ov.nb_frames}）`);
  ok(Math.abs(parseFloat(pb.format.duration) - parseFloat(pa.format.duration)) < 0.1, `${name}: 長さが同じ`);
  const rot = (p) => JSON.stringify((p.streams.find((s) => s.codec_type === 'video').side_data_list || []).map((d) => d.rotation));
  ok(rot(pa) === rot(pb), `${name}: 向きが同じ ${rot(pb)}`);
  if (pa.streams.some((s) => s.codec_type === 'audio')) {
    ok(pb.streams.find((s) => s.codec_type === 'audio')?.codec_name === 'aac', `${name}: 音声は AAC のまま`);
    ok(audioMd5(f(name)) === audioMd5(out), `${name}: 音は、元と完全に同じ（作り直していない）`);
  }
  if (name === 'detail.mp4') {
    // ランダムなノイズは、どんな方式でも再現できないので、細かい模様のある動画で画質を見る（1.0 が元と同じ）
    const ss = /All:([0-9.]+)/.exec(spawnSync('ffmpeg', ['-i', out, '-i', f(name), '-lavfi', '[0:v][1:v]ssim', '-f', 'null', '-'], { encoding: 'utf8' }).stderr);
    console.log('   SSIM: ' + (ss && ss[1]));
    ok(ss && parseFloat(ss[1]) > 0.97, `${name}: 画質（SSIM）が 0.97 以上`);
  }
}
let r = await run('light.mp4');
ok(r.skip && /軽い/.test(r.skip), `すでに軽い動画は、そのまま送る（${r.skip}）`);
r = await run('notvideo.mp4');
ok(r.skip && /形式/.test(r.skip), `動画でないものは、そのまま送る（${r.skip}）`);
// 変換が途中で止まったとき（デコーダーが、何も返さなくなる）は、諦めて、元のまま送る
await page.setInputFiles('#vf', f('audio0.mp4'));
const stall = await page.evaluate(async () => {
  const Real = window.VideoDecoder;
  window.VideoDecoder = class { constructor() { this.decodeQueueSize = 0; } configure() {} decode() {} flush() { return new Promise(() => {}); } close() {} static async isConfigSupported() { return { supported: true }; } };
  let skip = null; const t0 = performance.now();
  const r = await VideoLite.compress(document.querySelector('#vf').files[0], { stallMs: 1500, onSkip: (w) => { skip = w; } });
  window.VideoDecoder = Real;
  return { r: !!r, skip, sec: (performance.now() - t0) / 1000 };
});
ok(!stall.r && /止まりました/.test(stall.skip) && stall.sec < 10, `止まった変換は、諦めて元のまま送る（${stall.skip}・${stall.sec.toFixed(1)}秒）`);
ok(errors.length === 0, 'ページのエラーなし ' + JSON.stringify(errors));

await browser.close(); server.close(); fs.rmSync(dir, { recursive: true, force: true });
console.log(fail ? fail + ' 件失敗' : 'すべて成功');
process.exit(fail ? 1 : 0);
