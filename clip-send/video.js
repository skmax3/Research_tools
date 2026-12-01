'use strict';
/* 動画を、送る前に軽くする（iPhone の Safari の中だけで動く。外部には送らない）。
   - MP4/MOV を読んで、映像と音声に分ける（parseMp4）
   - 映像だけを、WebCodecs（端末の動画エンコーダー）で、解像度とフレームレートはそのまま、ビットレートだけ下げて作り直す
   - 音声は、作り直さずにそのままコピーする（音質は変わらない）
   - MP4 に組み直す（buildMp4）。縦撮りの向き・色の情報も引き継ぐ
   変換できない・HDR（色が変わるため）・効果が小さい、ときは null を返す（呼び出し側が、元のまま送る）。
   MP4 の読み書き（parseMp4・buildMp4）は、ブラウザなしでも動く（clip-send/test/video-mux.mjs で試す）。 */
(function (root) {
  const te = new TextEncoder();

  // ---------- バイト列の読み書き ----------
  const fourcc = (u, o) => String.fromCharCode(u[o], u[o + 1], u[o + 2], u[o + 3]);
  const u32 = (u, o) => u[o] * 16777216 + (u[o + 1] << 16) + (u[o + 2] << 8) + u[o + 3];
  const i32 = (u, o) => (u[o] << 24) | (u[o + 1] << 16) | (u[o + 2] << 8) | u[o + 3];
  const u16 = (u, o) => (u[o] << 8) | u[o + 1];
  const u64 = (u, o) => u32(u, o) * 4294967296 + u32(u, o + 4);

  function* boxes(u, s, e) {
    let p = s;
    while (p + 8 <= e) {
      let size = u32(u, p), hdr = 8;
      const type = fourcc(u, p + 4);
      if (size === 1) { size = u64(u, p + 8); hdr = 16; } else if (size === 0) size = e - p;
      if (size < hdr || p + size > e) break;
      yield { type, start: p, body: p + hdr, end: p + size };
      p += size;
    }
  }
  const find = (u, b, type) => { for (const x of boxes(u, b.body, b.end)) if (x.type === type) return x; return null; };
  const findAll = (u, b, type) => { const r = []; for (const x of boxes(u, b.body, b.end)) if (x.type === type) r.push(x); return r; };

  // ---------- 読み込み（ファイル・メモリのどちらも、同じ形で読む） ----------
  const fromBuffer = (u8) => ({ size: u8.length, read: async (a, b) => u8.subarray(a, Math.min(b, u8.length)) });
  const fromFile = (f) => ({ size: f.size, read: async (a, b) => new Uint8Array(await f.slice(a, Math.min(b, f.size)).arrayBuffer()) });

  /** MP4/MOV を読む。映像・音声の、サンプル（1 コマ・1 音ずつ）の表を作る。読めなければ例外 */
  async function parseMp4(src) {
    let pos = 0, moov = null;
    while (pos + 8 <= src.size) {
      const h = await src.read(pos, Math.min(pos + 16, src.size));
      let size = u32(h, 0), hdr = 8;
      const type = fourcc(h, 4);
      if (size === 1) { size = u64(h, 8); hdr = 16; } else if (size === 0) size = src.size - pos;
      if (size < hdr) throw new Error('壊れた MP4');
      if (type === 'moov') { moov = await src.read(pos, pos + size); break; }
      pos += size;
    }
    if (!moov) throw new Error('moov がない');
    const top = { body: 8, end: moov.length };
    const mvhd = find(moov, top, 'mvhd');
    const tracks = [];
    for (const trak of findAll(moov, top, 'trak')) {
      const t = parseTrack(moov, trak);
      if (t) tracks.push(t);
    }
    return {
      movieTimescale: mvhd ? (moov[mvhd.body] === 1 ? u32(moov, mvhd.body + 20) : u32(moov, mvhd.body + 12)) : 1000,
      video: tracks.find((t) => t.type === 'vide') || null,
      audio: tracks.find((t) => t.type === 'soun') || null,
      tracks,
    };
  }

  function parseTrack(u, trak) {
    const mdia = find(u, trak, 'mdia'); if (!mdia) return null;
    const hdlr = find(u, mdia, 'hdlr'), mdhd = find(u, mdia, 'mdhd'), minf = find(u, mdia, 'minf');
    if (!hdlr || !mdhd || !minf) return null;
    const type = fourcc(u, hdlr.body + 8);
    if (type !== 'vide' && type !== 'soun') return { type };
    const stbl = find(u, minf, 'stbl'); if (!stbl) return null;
    const t = { type, timescale: mdhd && u[mdhd.body] === 1 ? u32(u, mdhd.body + 20) : u32(u, mdhd.body + 12) };

    const tkhd = find(u, trak, 'tkhd');
    if (tkhd) {
      const v1 = u[tkhd.body] === 1, m = tkhd.body + (v1 ? 52 : 40);
      t.matrix = u.slice(m, m + 36);
      t.tkhdWidth = u32(u, m + 36); t.tkhdHeight = u32(u, m + 40);   // 16.16 の固定小数点
    }
    const edts = find(u, trak, 'edts'), elst = edts && find(u, edts, 'elst');
    if (elst) {
      const v1 = u[elst.body] === 1, n = u32(u, elst.body + 4);
      t.edits = [];
      for (let i = 0, p = elst.body + 8; i < n; i++) {
        if (v1) { t.edits.push({ dur: u64(u, p), time: Number(u64(u, p + 8)) }); p += 20; }
        else { t.edits.push({ dur: u32(u, p), time: i32(u, p + 4) }); p += 12; }
      }
    }

    // サンプルの説明（stsd）。最初の 1 つだけ見る
    const stsd = find(u, stbl, 'stsd');
    const entry = [...boxes(u, stsd.body + 8, stsd.end)][0];
    t.format = entry.type;
    t.stsdBox = u.slice(stsd.start, stsd.end);   // 音声は、そのままコピーして使う
    if (type === 'vide') {
      t.width = u16(u, entry.body + 24); t.height = u16(u, entry.body + 26);
      for (const c of boxes(u, entry.body + 78, entry.end)) {
        if (c.type === 'avcC' || c.type === 'hvcC') t.description = u.slice(c.body, c.end);
        else if (c.type === 'colr' && fourcc(u, c.body) === 'nclx') {
          t.colr = { primaries: u16(u, c.body + 4), transfer: u16(u, c.body + 6), matrix: u16(u, c.body + 8), full: (u[c.body + 10] & 0x80) !== 0 };
        } else if (c.type === 'dvcC' || c.type === 'dvvC') t.dolbyVision = true;
      }
    }

    // 表（stts・ctts・stss・stsc・stsz・stco）から、サンプルごとの場所・大きさ・時刻を作る
    const stsz = find(u, stbl, 'stsz'), stts = find(u, stbl, 'stts'), stsc = find(u, stbl, 'stsc');
    const stco = find(u, stbl, 'stco') || find(u, stbl, 'co64');
    if (!stsz || !stts || !stsc || !stco) return null;
    const fixed = u32(u, stsz.body + 4), count = u32(u, stsz.body + 8);
    const sizes = new Array(count);
    for (let i = 0; i < count; i++) sizes[i] = fixed || u32(u, stsz.body + 12 + i * 4);
    const dts = new Array(count);
    { let i = 0, d = 0; const n = u32(u, stts.body + 4);
      for (let e = 0, p = stts.body + 8; e < n; e++, p += 8) { const c = u32(u, p), dl = u32(u, p + 4); for (let k = 0; k < c && i < count; k++, i++) { dts[i] = d; d += dl; } }
      t.endTime = d; }
    const cts = dts.slice();
    const ctts = find(u, stbl, 'ctts');
    if (ctts) { const signed = u[ctts.body] === 1; let i = 0; const n = u32(u, ctts.body + 4);
      for (let e = 0, p = ctts.body + 8; e < n; e++, p += 8) { const c = u32(u, p), off = signed ? i32(u, p + 4) : u32(u, p + 4); for (let k = 0; k < c && i < count; k++, i++) cts[i] = dts[i] + off; } }
    const sync = new Array(count).fill(true);
    const stss = find(u, stbl, 'stss');
    if (stss) { sync.fill(false); const n = u32(u, stss.body + 4); for (let e = 0; e < n; e++) { const s = u32(u, stss.body + 8 + e * 4) - 1; if (s >= 0 && s < count) sync[s] = true; } }
    const co64 = stco.type === 'co64', nChunks = u32(u, stco.body + 4);
    const chunkOff = [];
    for (let i = 0; i < nChunks; i++) chunkOff.push(co64 ? u64(u, stco.body + 8 + i * 8) : u32(u, stco.body + 8 + i * 4));
    const runs = [], nRuns = u32(u, stsc.body + 4);
    for (let e = 0, p = stsc.body + 8; e < nRuns; e++, p += 12) runs.push({ first: u32(u, p) - 1, per: u32(u, p + 4) });
    const off = new Array(count), chunk = new Array(count);
    { let s = 0;
      for (let c = 0; c < nChunks && s < count; c++) {
        let r = runs[0]; for (const x of runs) if (x.first <= c) r = x;
        let o = chunkOff[c];
        for (let k = 0; k < r.per && s < count; k++, s++) { off[s] = o; chunk[s] = c; o += sizes[s]; }
      } }
    t.samples = [];
    for (let i = 0; i < count; i++) t.samples.push({ off: off[i], size: sizes[i], dts: dts[i], cts: cts[i], sync: sync[i], chunk: chunk[i] });
    return t;
  }

  /** サンプルの中身（バイト列）を読む。同じチャンクにあるものは、まとめて 1 回で読む */
  async function readSamples(src, samples, from, to) {
    const out = [];
    let i = from;
    while (i < to) {
      let j = i + 1;
      while (j < to && samples[j].chunk === samples[i].chunk && samples[j].off === samples[j - 1].off + samples[j - 1].size) j++;
      const a = samples[i].off, b = samples[j - 1].off + samples[j - 1].size;
      const buf = await src.read(a, b);
      for (let k = i; k < j; k++) out.push(buf.subarray(samples[k].off - a, samples[k].off - a + samples[k].size));
      i = j;
    }
    return out;
  }

  // ---------- コーデックの名前（WebCodecs に渡す） ----------
  const hex = (n) => n.toString(16).toUpperCase();
  function codecString(t) {
    const d = t.description;
    if (t.format === 'avc1' || t.format === 'avc3') return 'avc1.' + [d[1], d[2], d[3]].map((x) => x.toString(16).padStart(2, '0')).join('');
    if (t.format === 'hvc1' || t.format === 'hev1') {
      // hvcC: [1]=プロファイル空間・階層・プロファイル, [2..5]=互換フラグ, [6..11]=制約, [12]=レベル
      const space = ['', 'A', 'B', 'C'][d[1] >> 6], profile = d[1] & 31, tier = (d[1] & 32) ? 'H' : 'L';
      let flags = u32(d, 2), rev = 0;
      for (let i = 0; i < 32; i++) { rev = (rev * 2) + (flags & 1); flags = Math.floor(flags / 2); }   // ビットを逆順にする
      const cons = [...d.subarray(6, 12)]; while (cons.length > 1 && cons[cons.length - 1] === 0) cons.pop();
      return `${t.format}.${space}${profile}.${hex(rev >>> 0)}.${tier}${d[12]}` + cons.map((x) => '.' + hex(x)).join('.');
    }
    return null;
  }
  /** 8bit・SDR 以外（HDR・10bit）は、色が変わってしまうので、軽くしない */
  function isHdrOrDeep(t) {
    if (t.dolbyVision) return true;
    if (t.colr && (t.colr.transfer === 16 || t.colr.transfer === 18)) return true;   // PQ・HLG
    const d = t.description;
    if (t.format.startsWith('avc')) return d[1] > 100;                            // High 10 以上
    if (t.format.startsWith('hvc') || t.format.startsWith('hev')) return ((d[17] & 7) + 8) > 8 || ((d[18] & 7) + 8) > 8;
    return true;
  }

  // ---------- MP4 を作る ----------
  const cat = (parts) => { let n = 0; for (const p of parts) n += p.length; const o = new Uint8Array(n); let q = 0; for (const p of parts) { o.set(p, q); q += p.length; } return o; };
  const w32 = (n) => new Uint8Array([(n >>> 24) & 255, (n >>> 16) & 255, (n >>> 8) & 255, n & 255]);
  const w16 = (n) => new Uint8Array([(n >> 8) & 255, n & 255]);
  const zeros = (n) => new Uint8Array(n);
  const box = (type, ...parts) => { const body = cat(parts); return cat([w32(body.length + 8), te.encode(type), body]); };
  const full = (type, ver, flags, ...parts) => box(type, new Uint8Array([ver, (flags >> 16) & 255, (flags >> 8) & 255, flags & 255]), ...parts);
  const MAC_EPOCH = 2082844800;
  const IDENTITY = cat([w32(0x10000), w32(0), w32(0), w32(0), w32(0x10000), w32(0), w32(0), w32(0), w32(0x40000000)]);

  /** サンプルを、約 1 秒ごとのかたまり（チャンク）にする */
  function makeChunks(samples, timescale) {
    const chunks = []; let cur = null;
    samples.forEach((s, i) => {
      if (!cur || s.dts - samples[cur.first].dts >= timescale) { cur = { first: i, count: 0, start: s.dts / timescale }; chunks.push(cur); }
      cur.count++;
    });
    return chunks;
  }

  function stbl(track, offsets, dataBox) {
    const s = track.samples, parts = [dataBox];
    // stts（長さ）
    const stts = []; for (let i = 0; i < s.length; i++) { const d = s[i].dur; const l = stts[stts.length - 1]; if (l && l.d === d) l.c++; else stts.push({ c: 1, d }); }
    parts.push(full('stts', 0, 0, w32(stts.length), ...stts.map((e) => cat([w32(e.c), w32(e.d)]))));
    // ctts（表示時刻のずれ。B フレームがあるときだけ）
    if (s.some((x) => x.cts !== x.dts)) {
      const c = []; for (let i = 0; i < s.length; i++) { const o = s[i].cts - s[i].dts; const l = c[c.length - 1]; if (l && l.o === o) l.c++; else c.push({ c: 1, o }); }
      parts.push(full('ctts', 0, 0, w32(c.length), ...c.map((e) => cat([w32(e.c), w32(e.o)]))));
    }
    // stss（キーフレーム）
    if (track.kind === 'vide' && !s.every((x) => x.sync)) {
      const k = []; s.forEach((x, i) => { if (x.sync) k.push(i + 1); });
      parts.push(full('stss', 0, 0, w32(k.length), ...k.map(w32)));
    }
    // stsc（チャンクごとのサンプル数）
    const runs = []; track.chunks.forEach((c, i) => { const l = runs[runs.length - 1]; if (!l || l.per !== c.count) runs.push({ first: i + 1, per: c.count }); });
    parts.push(full('stsc', 0, 0, w32(runs.length), ...runs.map((r) => cat([w32(r.first), w32(r.per), w32(1)]))));
    parts.push(full('stsz', 0, 0, w32(0), w32(s.length), ...s.map((x) => w32(x.data.length))));
    parts.push(full('stco', 0, 0, w32(offsets.length), ...offsets.map(w32)));
    return box('stbl', ...parts);
  }

  function trakBox(track, offsets, movieTs, id) {
    const total = track.samples.reduce((n, x) => n + x.dur, 0);
    const movieDur = Math.round(total / track.timescale * movieTs);
    const isV = track.kind === 'vide';
    const tkhd = full('tkhd', 0, 3, w32(track.created), w32(track.created), w32(id), w32(0), w32(movieDur), zeros(8), w16(0), w16(0),
      w16(isV ? 0 : 0x100), w16(0), isV ? track.matrix : IDENTITY, w32(isV ? track.tkhdWidth : 0), w32(isV ? track.tkhdHeight : 0));
    // 編集リスト（elst）。映像は、B フレームのずれ（delay）の分を飛ばす。音声は、元のもの（AAC の先頭の無音を飛ばす指定）をそのまま使う
    const edits = track.edits || (isV && track.delay > 0 ? [{ dur: movieDur, time: track.delay }] : null);
    const edts = edits && edits.length
      ? box('edts', full('elst', 0, 0, w32(edits.length), ...edits.map((e) => cat([w32(e.dur), w32(e.time < 0 ? 0xffffffff : e.time), w32(0x10000)]))))
      : new Uint8Array(0);
    const mdhd = full('mdhd', 0, 0, w32(track.created), w32(track.created), w32(track.timescale), w32(total), w16(0x55c4), w16(0));
    const hdlr = full('hdlr', 0, 0, w32(0), te.encode(isV ? 'vide' : 'soun'), zeros(12), te.encode(isV ? 'VideoHandler\0' : 'SoundHandler\0'));
    const dinf = box('dinf', full('dref', 0, 0, w32(1), full('url ', 0, 1)));
    const header = isV ? full('vmhd', 0, 1, zeros(8)) : full('smhd', 0, 0, zeros(4));
    const minf = box('minf', header, dinf, stbl(track, offsets, track.stsd));
    return box('trak', tkhd, edts, box('mdia', mdhd, hdlr, minf));
  }

  /** 映像（作り直したもの）と音声（コピー）から MP4 を作る。Blob を返す。
      video: {timescale, width, height, description, samples:[{data, dts, cts, dur, sync}], matrix, tkhdWidth, tkhdHeight, colr, delay}
      audio: {timescale, stsdBox, samples:[{data, dts, cts, dur}]} か null */
  function buildMp4(video, audio) {
    const created = Math.floor(Date.now() / 1000) + MAC_EPOCH;
    const movieTs = 1000;
    // 映像の sample entry（avc1）
    const fmt = video.format === 'hvc1' ? 'hvc1' : 'avc1';
    const entry = box(fmt, zeros(6), w16(1), zeros(16), w16(video.width), w16(video.height), w32(0x480000), w32(0x480000), w32(0), w16(1), zeros(32), w16(0x18), w16(0xffff),
      box(fmt === 'hvc1' ? 'hvcC' : 'avcC', video.description),
      ...(video.colr ? [box('colr', te.encode('nclx'), w16(video.colr.primaries), w16(video.colr.transfer), w16(video.colr.matrix), new Uint8Array([video.colr.full ? 0x80 : 0]))] : []));
    const v = { kind: 'vide', created, timescale: video.timescale, samples: video.samples, matrix: video.matrix || IDENTITY, delay: video.delay || 0,
      tkhdWidth: video.tkhdWidth ?? video.width * 65536, tkhdHeight: video.tkhdHeight ?? video.height * 65536,
      stsd: full('stsd', 0, 0, w32(1), entry) };
    v.chunks = makeChunks(v.samples, v.timescale);
    const tracks = [v];
    if (audio) {
      const a = { kind: 'soun', created, timescale: audio.timescale, samples: audio.samples, stsd: audio.stsdBox, edits: audio.edits };
      a.chunks = makeChunks(a.samples, a.timescale); tracks.push(a);
    }
    // mdat の中の並び（時間順にインターリーブ）
    const order = [];
    tracks.forEach((t, ti) => t.chunks.forEach((c, ci) => order.push({ t, ti, ci, c })));
    order.sort((x, y) => x.c.start - y.c.start || x.ti - y.ti);
    const ftyp = box('ftyp', te.encode('isom'), w32(0x200), te.encode('isom'), te.encode('iso2'), te.encode(video.format === 'hvc1' ? 'hvc1' : 'avc1'), te.encode('mp41'));
    const build = (base) => {
      let pos = base;
      tracks.forEach((t) => { t.offsets = new Array(t.chunks.length); });
      for (const o of order) {
        o.t.offsets[o.ci] = pos;
        for (let i = o.c.first; i < o.c.first + o.c.count; i++) pos += o.t.samples[i].data.length;
      }
      const dur = Math.max(...tracks.map((t) => Math.round(t.samples.reduce((n, x) => n + x.dur, 0) / t.timescale * movieTs)));
      const mvhd = full('mvhd', 0, 0, w32(created), w32(created), w32(movieTs), w32(dur), w32(0x10000), w16(0x100), w16(0), zeros(8), IDENTITY, zeros(24), w32(tracks.length + 1));
      return { moov: box('moov', mvhd, ...tracks.map((t, i) => trakBox(t, t.offsets, movieTs, i + 1))), end: pos };
    };
    const first = build(0);
    const base = ftyp.length + first.moov.length + 8;
    const { moov, end } = build(base);
    const mdatSize = end - base + 8;
    const parts = [ftyp, moov, cat([w32(mdatSize), te.encode('mdat')])];
    for (const o of order) for (let i = o.c.first; i < o.c.first + o.c.count; i++) parts.push(o.t.samples[i].data);
    return new Blob(parts, { type: 'video/mp4' });
  }

  // ---------- 軽くする（ブラウザ。WebCodecs） ----------
  /** 画質を保つための、1 画素・1 コマあたりのビット数。大きいほど高画質で、ファイルが大きい。
      H.264 は 0.12（1080p30 で約 7.5Mbps）、HEVC は同じ画質が 7 割ほどで済むので 0.085（約 5.3Mbps） */
  const BPP_AVC = 0.12, BPP_HEVC = 0.085;
  const MAX_OUT = 60 * 1024 * 1024;   // 送れる上限（64MB）に余裕を持たせる

  /** HEVC のレベル（コーデック名の L の後ろ。レベル × 30）。1080p30=4.0（120）、1080p60=4.1（123）、4K30=5.0（150）、4K60=5.1（153） */
  function hevcLevel(w, h, fps) {
    const ps = w * h, rate = ps * fps;
    for (const [lv, maxPs, maxRate] of [[120, 2228224, 66846720], [123, 2228224, 133693440], [150, 8912896, 267386880], [153, 8912896, 534773760]]) {
      if (ps <= maxPs && rate <= maxRate) return lv;
    }
    return 156;
  }

  function avcLevel(w, h, fps) {
    const mbs = Math.ceil(w / 16) * Math.ceil(h / 16), rate = mbs * fps;
    const L = [[40, 8192, 245760], [42, 8704, 522240], [51, 36864, 983040], [52, 36864, 2073600]];
    for (const [lv, fs, mbps] of L) if (mbs <= fs && rate <= mbps) return lv;
    return 52;
  }

  /** 動画ファイルを軽くした MP4 を作る。軽くできない・しないほうがよいときは、null（理由は onSkip に渡す）。
      opts: {onProgress(0〜1), onSkip(理由), force: 元より大きくなっても作る（テスト用）} */
  async function compress(file, opts = {}) {
    const skip = (why) => { if (opts.onSkip) opts.onSkip(why); return null; };
    if (!root.VideoDecoder || !root.VideoEncoder || !root.EncodedVideoChunk) return skip('この端末のブラウザは、動画の変換に対応していません');
    let src, mp4;
    try { src = fromFile(file); mp4 = await parseMp4(src); } catch (e) { return skip('動画の形式を読めませんでした'); }
    const v = mp4.video, a = mp4.audio;
    if (!v || !v.samples.length || !v.description) return skip('映像を読めませんでした');
    const decCodec = codecString(v);
    if (!decCodec) return skip('この動画の形式（' + v.format + '）は、軽くできません');
    if (isHdrOrDeep(v)) return skip('HDR・10bit の動画は、色が変わるので、そのまま送ります');
    if (a && a.format !== 'mp4a') return skip('音声の形式（' + a.format + '）は、軽くできません');

    const durSec = v.endTime / v.timescale || 1;
    const fps = Math.max(1, v.samples.length / durSec);
    const w = v.width, h = v.height;
    const audioBytes = a ? a.samples.reduce((n, x) => n + x.size, 0) : 0;
    const srcVideoBitrate = (v.samples.reduce((n, x) => n + x.size, 0) * 8) / durSec;

    // 作り直す方式。元が HEVC で、この端末が HEVC を作れるなら HEVC（画質が落ちにくく、小さい）。作れなければ H.264（High → Main → Baseline）。
    // 目標のビットレートは、画質の目安・元の 85%・送れる大きさ のうち、いちばん小さいもの
    const levelHex = avcLevel(w, h, fps).toString(16).padStart(2, '0');
    const budget = ((MAX_OUT - audioBytes) * 8) / durSec;
    const target = (bpp) => Math.min(w * h * fps * bpp, srcVideoBitrate * 0.85, budget);
    const options = [];
    if (v.format.startsWith('hvc') || v.format.startsWith('hev')) options.push({ format: 'hvc1', bpp: BPP_HEVC, cfg: { codec: 'hvc1.1.6.L' + hevcLevel(w, h, fps) + '.B0', hevc: { format: 'hevc' } } });
    for (const p of ['6400', '4d00', '4200']) options.push({ format: 'avc1', bpp: BPP_AVC, cfg: { codec: 'avc1.' + p + levelHex, avc: { format: 'avc' } } });
    let chosen = null;
    for (const o of options) {
      const bitrate = target(o.bpp);
      // 画質優先の指定（可変ビットレート・品質優先）で作れなければ、指定を減らしてもう一度試す（端末の対応状況はまちまちなので）
      for (const extra of [{ bitrateMode: 'variable', latencyMode: 'quality' }, { latencyMode: 'quality' }, {}]) {
        const cfg = { ...o.cfg, width: w, height: h, bitrate: Math.round(bitrate), framerate: fps, ...extra };
        try { const sup = await root.VideoEncoder.isConfigSupported(cfg); if (sup.supported) { chosen = { format: o.format, bitrate, cfg }; break; } } catch (e) { /* 次の指定へ */ }
      }
      if (chosen) break;
    }
    if (!chosen) return skip('この端末では、動画を作り直せません');
    if (!opts.force && chosen.bitrate > srcVideoBitrate * 0.8 && file.size <= MAX_OUT) return skip('すでに十分軽い動画です');
    const decCfg = { codec: decCodec, description: v.description, codedWidth: w, codedHeight: h };
    try { const s = await root.VideoDecoder.isConfigSupported(decCfg); if (!s.supported) return skip('この端末では、この動画の形式（' + v.format + '）を読めません'); } catch (e) { return skip('この端末では、この動画の形式を読めません'); }

    // ---- 作り直す ----
    let failure = null, lastTick = Date.now();   // lastTick: 最後に、コマが進んだ時刻（止まったかどうかの判定用）
    const outChunks = []; let outDescription = null;
    const encoder = new root.VideoEncoder({
      output: (chunk, meta) => {
        lastTick = Date.now();
        const data = new Uint8Array(chunk.byteLength); chunk.copyTo(data);
        outChunks.push({ data, pts: chunk.timestamp, dur: chunk.duration || 0, sync: chunk.type === 'key' });
        const d = meta && meta.decoderConfig && meta.decoderConfig.description;
        if (d && !outDescription) outDescription = d instanceof ArrayBuffer ? new Uint8Array(d.slice(0)) : new Uint8Array(d.buffer.slice(d.byteOffset, d.byteOffset + d.byteLength));
      },
      error: (e) => { failure = failure || e; },
    });
    let frameNo = 0; const total = v.samples.length, keyEvery = Math.max(1, Math.round(fps * 2));
    const decoder = new root.VideoDecoder({
      output: (frame) => {
        lastTick = Date.now();
        try { encoder.encode(frame, { keyFrame: frameNo % keyEvery === 0 }); } catch (e) { failure = failure || e; }
        frame.close(); frameNo++;
        if (opts.onProgress) opts.onProgress(Math.min(0.98, frameNo / total));
      },
      error: (e) => { failure = failure || e; },
    });
    const wait = () => new Promise((r) => setTimeout(r, 4));
    // 20 秒たっても 1 コマも進まなければ、止まったとみなして、諦める（呼び出し側が、元のまま送る）
    let guard = null;
    const stalled = new Promise((_, reject) => {
      guard = setInterval(() => {
        if (Date.now() - lastTick > (opts.stallMs || 20000)) { failure = failure || new Error('変換が止まりました'); reject(failure); }
      }, 1000);
    });
    const work = async () => {
      encoder.configure(chosen.cfg); decoder.configure(decCfg);
      const ts = v.timescale;
      let i = 0;
      while (i < total && !failure) {
        // 同じチャンクのサンプルをまとめて読む（読み込みを減らす）
        let j = i + 1; while (j < total && v.samples[j].chunk === v.samples[i].chunk) j++;
        const bufs = await readSamples(src, v.samples, i, j);
        for (let k = i; k < j && !failure; k++) {
          while ((decoder.decodeQueueSize > 6 || encoder.encodeQueueSize > 6) && !failure) await wait();
          const sm = v.samples[k];
          decoder.decode(new root.EncodedVideoChunk({ type: sm.sync ? 'key' : 'delta', timestamp: Math.round(sm.cts * 1e6 / ts), duration: Math.round((v.samples[k + 1] ? v.samples[k + 1].dts - sm.dts : (v.endTime - sm.dts)) * 1e6 / ts), data: bufs[k - i] }));
        }
        i = j;
      }
      if (!failure) await decoder.flush();
      if (!failure) await encoder.flush();
    };
    try { await Promise.race([work(), stalled]); } catch (e) { failure = failure || e; }
    clearInterval(guard);
    try { decoder.close(); } catch (e) { /* 閉じ済み */ }
    try { encoder.close(); } catch (e) { /* 閉じ済み */ }
    if (failure) return skip('動画の変換に失敗しました（' + (failure.message || failure) + '）');
    if (!outChunks.length || !outDescription) return skip('動画の変換結果が空でした');

    // ---- 組み立てる ----
    // 表示時刻（pts）から、デコード時刻（dts）を決める。B フレームで並びが入れ替わるときは、ずれ（delay）を持たせる
    const OUT_TS = 90000, tick = (us) => Math.round(us * OUT_TS / 1e6);
    const ptsMin = Math.min(...outChunks.map((c) => c.pts));
    const pts = outChunks.map((c) => tick(c.pts - ptsMin));
    const sorted = pts.slice().sort((x, y) => x - y);
    let delay = 0; pts.forEach((p, idx) => { delay = Math.max(delay, sorted[idx] - p); });
    const vs = outChunks.map((c, idx) => ({ data: c.data, dts: sorted[idx], cts: pts[idx] + delay, dur: 0, sync: c.sync }));
    vs.forEach((s, idx) => { s.dur = idx + 1 < vs.length ? vs[idx + 1].dts - s.dts : Math.max(1, Math.round(OUT_TS / fps)); });
    let audio = null;
    if (a) {
      const bufs = await readSamples(src, a.samples, 0, a.samples.length);
      audio = { timescale: a.timescale, stsdBox: a.stsdBox, edits: a.edits ? a.edits.map((e) => ({ dur: Math.round(e.dur / mp4.movieTimescale * 1000), time: e.time })) : undefined,
        samples: a.samples.map((s, idx) => ({ data: bufs[idx], dts: s.dts, cts: s.dts, dur: a.samples[idx + 1] ? a.samples[idx + 1].dts - s.dts : Math.max(1, a.endTime - s.dts), sync: true })) };
    }
    const ratio = w ? chosen.cfg.width / w : 1;
    const blob = buildMp4({
      timescale: OUT_TS, format: chosen.format, width: chosen.cfg.width, height: chosen.cfg.height, description: outDescription, samples: vs, delay,
      matrix: v.matrix, tkhdWidth: Math.round((v.tkhdWidth || w * 65536) * ratio), tkhdHeight: Math.round((v.tkhdHeight || h * 65536) * ratio),
      colr: v.colr || { primaries: 1, transfer: 1, matrix: 1, full: false },
    }, audio);
    if (opts.onProgress) opts.onProgress(1);
    if (!opts.force && blob.size >= file.size * 0.85) return skip('軽くなる量が小さいので、そのまま送ります');
    return { blob, bitrate: chosen.bitrate, codec: chosen.format === 'hvc1' ? 'hevc' : 'avc', fps, width: w, height: h };
  }

  const api = { parseMp4, readSamples, buildMp4, compress, codecString, isHdrOrDeep, fromBuffer, fromFile, avcLevel, hevcLevel };
  root.VideoLite = api;
  if (typeof module !== 'undefined' && module.exports) module.exports = api;
})(typeof globalThis !== 'undefined' ? globalThis : this);
