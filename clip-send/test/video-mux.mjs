// 動画の MP4 の読み書き（clip-send/video.js の parseMp4・buildMp4）の確認。ブラウザなしで動く。ffmpeg が要る。
// 本物の動画ファイル（ffmpeg が作ったもの）を読んで、映像・音声をそのまま組み直し、元と同じコマ・音になることを確かめる。
// 使い方: node clip-send/test/video-mux.mjs
import { execFileSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { createRequire } from 'node:module';
import { fileURLToPath } from 'node:url';

const require = createRequire(import.meta.url);
const V = require(path.join(path.dirname(fileURLToPath(import.meta.url)), '../video.js'));

let fail = 0;
const ok = (c, m) => { console.log((c ? 'PASS ' : 'FAIL ') + m); if (!c) fail++; };
const sh = (cmd, args) => execFileSync(cmd, args, { encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] });
try { sh('ffmpeg', ['-version']); } catch { console.log('ffmpeg がないので、この確認はできません'); process.exit(0); }

const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'video-mux-'));
const f = (n) => path.join(dir, n);
const gen = (out, vopts, extra = []) => sh('ffmpeg', ['-y', '-v', 'error', '-f', 'lavfi', '-i', 'testsrc2=size=320x240:rate=30:duration=3',
  '-f', 'lavfi', '-i', 'sine=frequency=440:duration=3', ...vopts, '-c:a', 'aac', '-b:a', '96k', ...extra, out]);

// 元の動画（B フレームあり・moov が最後 / 先頭、MOV、縦向き、HEVC）
gen(f('a.mp4'), ['-c:v', 'libx264', '-bf', '2', '-g', '30']);
gen(f('b.mp4'), ['-c:v', 'libx264', '-bf', '0'], ['-movflags', '+faststart']);
gen(f('c0.mov'), ['-c:v', 'libx264', '-bf', '2']);
sh('ffmpeg', ['-y', '-v', 'error', '-display_rotation', '90', '-i', f('c0.mov'), '-c', 'copy', f('c.mov')]);   // 縦向きの印を付ける
gen(f('h.mp4'), ['-c:v', 'libx265', '-tag:v', 'hvc1', '-x265-params', 'log-level=error']);

const framemd5 = (file) => sh('ffmpeg', ['-v', 'error', '-i', file, '-map', '0:v:0', '-f', 'framemd5', '-']).split('\n').filter((l) => l && !l.startsWith('#')).map((l) => l.split(',').pop().trim());
const audiomd5 = (file) => sh('ffmpeg', ['-v', 'error', '-i', file, '-map', '0:a:0', '-f', 'md5', '-']).trim();
const probe = (file) => JSON.parse(sh('ffprobe', ['-v', 'error', '-print_format', 'json', '-show_streams', '-show_format', file]));

for (const name of ['a.mp4', 'b.mp4', 'c.mov']) {
  const bytes = new Uint8Array(fs.readFileSync(f(name)));
  const src = V.fromBuffer(bytes);
  const mp4 = await V.parseMp4(src);
  ok(mp4.video && mp4.audio, `${name}: 映像と音声を見つける`);
  ok(mp4.video.format === 'avc1' && mp4.audio.format === 'mp4a', `${name}: 形式（${mp4.video.format}・${mp4.audio.format}）`);
  ok(mp4.video.samples.length === 90, `${name}: 映像は 90 コマ（${mp4.video.samples.length}）`);
  ok(V.codecString(mp4.video).startsWith('avc1.'), `${name}: コーデック名（${V.codecString(mp4.video)}）`);

  // そのまま組み直す
  const vs = await V.readSamples(src, mp4.video.samples, 0, mp4.video.samples.length);
  const as = await V.readSamples(src, mp4.audio.samples, 0, mp4.audio.samples.length);
  const v = mp4.video, a = mp4.audio;
  const edit = v.edits && v.edits[0] && v.edits[0].time > 0 ? v.edits[0].time : 0;
  const durOf = (t, i) => (t.samples[i + 1] ? t.samples[i + 1].dts - t.samples[i].dts : t.endTime - t.samples[i].dts);
  const blob = V.buildMp4({
    timescale: v.timescale, width: v.width, height: v.height, description: v.description, delay: edit,
    matrix: v.matrix, tkhdWidth: v.tkhdWidth, tkhdHeight: v.tkhdHeight, colr: v.colr,
    samples: v.samples.map((s, i) => ({ data: vs[i], dts: s.dts, cts: s.cts, dur: durOf(v, i), sync: s.sync })),
  }, {
    timescale: a.timescale, stsdBox: a.stsdBox, edits: a.edits ? a.edits.map((e) => ({ dur: Math.round(e.dur / mp4.movieTimescale * 1000), time: e.time })) : undefined,
    samples: a.samples.map((s, i) => ({ data: as[i], dts: s.dts, cts: s.dts, dur: durOf(a, i), sync: true })),
  });
  const out = f('out-' + name.replace(/\..*/, '') + '.mp4');
  fs.writeFileSync(out, Buffer.from(await blob.arrayBuffer()));

  const err = (() => { try { return sh('ffmpeg', ['-v', 'error', '-i', out, '-f', 'null', '-']); } catch (e) { return e.stderr || String(e); } })();
  ok(err.trim() === '', `${name}: 組み直したものを、ffmpeg がエラーなく読める ${err.trim().slice(0, 80)}`);
  const pa = probe(f(name)), pb = probe(out);
  const sv = pa.streams.find((s) => s.codec_type === 'video'), ov = pb.streams.find((s) => s.codec_type === 'video');
  const oa = pb.streams.find((s) => s.codec_type === 'audio');
  ok(ov && ov.codec_name === 'h264' && ov.width === sv.width && ov.height === sv.height, `${name}: 映像の形式・大きさが同じ`);
  ok(oa && oa.codec_name === 'aac' && oa.sample_rate === pa.streams.find((s) => s.codec_type === 'audio').sample_rate, `${name}: 音声が AAC のまま`);
  ok(Math.abs(parseFloat(pb.format.duration) - parseFloat(pa.format.duration)) < 0.1, `${name}: 長さが同じ（${pa.format.duration} → ${pb.format.duration}）`);
  ok(JSON.stringify(framemd5(f(name))) === JSON.stringify(framemd5(out)), `${name}: すべてのコマが、元と完全に同じ`);
  ok(audiomd5(f(name)) === audiomd5(out), `${name}: 音が、元と完全に同じ`);
  const rot = (p) => JSON.stringify((p.streams.find((s) => s.codec_type === 'video').side_data_list || []).map((d) => d.rotation));
  ok(rot(pa) === rot(pb), `${name}: 向き（回転）が同じ ${rot(pb)}`);
}

// HEVC（iPhone の標準）: 読めて、コーデック名が正しい
{
  const mp4 = await V.parseMp4(V.fromBuffer(new Uint8Array(fs.readFileSync(f('h.mp4')))));
  ok(mp4.video.format === 'hvc1', 'HEVC: 形式 hvc1');
  const cs = V.codecString(mp4.video);
  const info = probe(f('h.mp4')).streams.find((s) => s.codec_type === 'video');
  ok(cs === `hvc1.1.6.L${info.level}.90`, `HEVC: コーデック名（${cs}）は、ffprobe の見立て（Main・レベル ${info.level}）と一致`);
  ok(info.profile === 'Main', 'HEVC: Main プロファイル');
  ok(V.isHdrOrDeep(mp4.video) === false, 'HEVC: 8bit の SDR は、軽くしてよい');
}
// HEVC（iPhone の標準）を、そのまま組み直して、元と同じコマ・音になる（hvc1 で書けることの確認）
{
  const bytes = new Uint8Array(fs.readFileSync(f('h.mp4')));
  const src = V.fromBuffer(bytes), mp4 = await V.parseMp4(src), v = mp4.video, a = mp4.audio;
  const vs = await V.readSamples(src, v.samples, 0, v.samples.length), as = await V.readSamples(src, a.samples, 0, a.samples.length);
  const edit = v.edits && v.edits[0] && v.edits[0].time > 0 ? v.edits[0].time : 0;
  const durOf = (t, i) => (t.samples[i + 1] ? t.samples[i + 1].dts - t.samples[i].dts : t.endTime - t.samples[i].dts);
  const blob = V.buildMp4({ format: 'hvc1', timescale: v.timescale, width: v.width, height: v.height, description: v.description, delay: edit, matrix: v.matrix,
    tkhdWidth: v.tkhdWidth, tkhdHeight: v.tkhdHeight, colr: v.colr, samples: v.samples.map((s, i) => ({ data: vs[i], dts: s.dts, cts: s.cts, dur: durOf(v, i), sync: s.sync })) },
  { timescale: a.timescale, stsdBox: a.stsdBox, edits: a.edits ? a.edits.map((e) => ({ dur: Math.round(e.dur / mp4.movieTimescale * 1000), time: e.time })) : undefined,
    samples: a.samples.map((s, i) => ({ data: as[i], dts: s.dts, cts: s.dts, dur: durOf(a, i), sync: true })) });
  const out = f('out-h.mp4');
  fs.writeFileSync(out, Buffer.from(await blob.arrayBuffer()));
  const ov = probe(out).streams.find((s) => s.codec_type === 'video');
  ok(ov.codec_name === 'hevc' && ov.codec_tag_string === 'hvc1', `HEVC: 組み直したものが hvc1（${ov.codec_name}・${ov.codec_tag_string}）`);
  ok(JSON.stringify(framemd5(f('h.mp4'))) === JSON.stringify(framemd5(out)), 'HEVC: すべてのコマが、元と完全に同じ');
  ok(audiomd5(f('h.mp4')) === audiomd5(out), 'HEVC: 音が、元と完全に同じ');
}
// 10bit は、軽くしない
{
  gen(f('d.mp4'), ['-c:v', 'libx265', '-pix_fmt', 'yuv420p10le', '-tag:v', 'hvc1', '-x265-params', 'log-level=error']);
  const mp4 = await V.parseMp4(V.fromBuffer(new Uint8Array(fs.readFileSync(f('d.mp4')))));
  ok(V.isHdrOrDeep(mp4.video) === true, '10bit の HEVC は、軽くしない');
  gen(f('hlg.mp4'), ['-c:v', 'libx265', '-pix_fmt', 'yuv420p10le', '-tag:v', 'hvc1', '-color_trc', 'arib-std-b67', '-colorspace', 'bt2020nc', '-color_primaries', 'bt2020', '-x265-params', 'log-level=error']);
  const hlg = await V.parseMp4(V.fromBuffer(new Uint8Array(fs.readFileSync(f('hlg.mp4')))));
  ok(V.isHdrOrDeep(hlg.video) === true, 'HLG（HDR）は、軽くしない');
}
// 壊れたファイルは、例外になる（呼び出し側が、元のまま送る）
{
  const bad = await V.parseMp4(V.fromBuffer(new Uint8Array(Buffer.from('これは動画ではありません')))).then(() => false, () => true);
  ok(bad, '動画でないファイルは、読めずに例外になる');
}
// レベルの選び方
ok([[1920, 1080, 30], [1920, 1080, 60], [3840, 2160, 30], [3840, 2160, 60]].map((a) => V.hevcLevel(...a)).join() === '120,123,150,153', 'HEVC のレベル（1080p30=120、1080p60=123、4K30=150、4K60=153）');
ok([[1920, 1080, 30], [1920, 1080, 60], [3840, 2160, 30], [3840, 2160, 60]].map((a) => V.avcLevel(...a)).join() === '40,42,51,52', 'H.264 のレベル（1080p30=4.0、1080p60=4.2、4K30=5.1、4K60=5.2）');

fs.rmSync(dir, { recursive: true, force: true });
console.log(fail ? fail + ' 件失敗' : 'すべて成功');
process.exit(fail ? 1 : 0);
