/* pdfja.js — 論文の PDF を、レイアウトをそのままに日本語にする（文献管理 bunken 用）
 *
 * 外部ライブラリなし。ブラウザでも Node でも動く。
 * 1. PDF を読む（xref・オブジェクトストリーム・圧縮・暗号）
 * 2. ページの中身を解釈して、文字 1 つ 1 つの位置・フォント・大きさと、画像の位置を取る
 * 3. 文字 → 行 → 段落 にまとめ、本文・見出し・図の説明・数式・参考文献・図の中の文字を見分ける
 * 4. 訳（DeepL・Claude）を受け取り、元の英文を消して同じ枠に日本語を収めた PDF を書き出す
 *    日本語フォントは埋め込まず、Adobe-Japan1 の名前で指定する（ビューアが OS の日本語フォントで表示する）
 */
(function (root) {
'use strict';

/* ===================== 小物 ===================== */
const latin1 = (u8, a = 0, b = u8.length) => {
  let s = '';
  for (let i = a; i < b; i += 8192) s += String.fromCharCode.apply(null, u8.subarray(i, Math.min(b, i + 8192)));
  return s;
};
const bytesOf = s => { const u = new Uint8Array(s.length); for (let i = 0; i < s.length; i++) u[i] = s.charCodeAt(i) & 255; return u; };
function concat(list){
  let n = 0; for (const a of list) n += a.length;
  const out = new Uint8Array(n); let o = 0;
  for (const a of list){ out.set(a, o); o += a.length; }
  return out;
}

/* ===================== inflate（zlib / deflate の展開） ===================== */
const inflate = (() => {
  const LBASE = [3,4,5,6,7,8,9,10,11,13,15,17,19,23,27,31,35,43,51,59,67,83,99,115,131,163,195,227,258];
  const LEXT = [0,0,0,0,0,0,0,0,1,1,1,1,2,2,2,2,3,3,3,3,4,4,4,4,5,5,5,5,0];
  const DBASE = [1,2,3,4,5,7,9,13,17,25,33,49,65,97,129,193,257,385,513,769,1025,1537,2049,3073,4097,6145,8193,12289,16385,24577];
  const DEXT = [0,0,0,0,1,1,2,2,3,3,4,4,5,5,6,6,7,7,8,8,9,9,10,10,11,11,12,12,13,13];
  const CLORD = [16,17,18,0,8,7,9,6,10,5,11,4,12,3,13,2,14,1,15];
  function table(lens, n){
    const count = new Uint16Array(16), offs = new Uint16Array(16), sym = new Uint16Array(n);
    for (let i = 0; i < n; i++) count[lens[i]]++;
    count[0] = 0;
    for (let i = 1; i < 16; i++) offs[i] = offs[i - 1] + count[i - 1];
    for (let i = 0; i < n; i++) if (lens[i]) sym[offs[lens[i]]++] = i;
    return {count, sym};
  }
  let FIXL, FIXD;
  function fixed(){
    if (FIXL) return;
    const l = new Uint8Array(288);
    for (let i = 0; i < 144; i++) l[i] = 8; for (let i = 144; i < 256; i++) l[i] = 9;
    for (let i = 256; i < 280; i++) l[i] = 7; for (let i = 280; i < 288; i++) l[i] = 8;
    FIXL = table(l, 288);
    const d = new Uint8Array(30).fill(5); FIXD = table(d, 30);
  }
  return function inflate(src, zlib = true){
    let pos = 0, bit = 0, nbits = 0;
    let out = new Uint8Array(Math.max(1024, src.length * 4)), op = 0;
    const need = n => { if (op + n > out.length){ let m = out.length * 2; while (m < op + n) m *= 2; const o = new Uint8Array(m); o.set(out.subarray(0, op)); out = o; } };
    const bits = n => {
      while (nbits < n){ if (pos >= src.length) throw new Error('eof'); bit |= src[pos++] << nbits; nbits += 8; }
      const v = bit & ((1 << n) - 1); bit >>>= n; nbits -= n; return v;
    };
    const decode = t => {
      let code = 0, first = 0, index = 0;
      for (let len = 1; len < 16; len++){
        code |= bits(1);
        const c = t.count[len];
        if (code - c < first) return t.sym[index + (code - first)];
        index += c; first += c; first <<= 1; code <<= 1;
      }
      throw new Error('bad code');
    };
    if (zlib && src.length > 2 && (src[0] & 15) === 8 && ((src[0] << 8) | src[1]) % 31 === 0) pos = 2;
    try {
      let last = 0;
      while (!last){
        last = bits(1);
        const type = bits(2);
        if (type === 0){
          bit = 0; nbits = 0;
          if (pos + 4 > src.length) break;
          const len = src[pos] | (src[pos + 1] << 8); pos += 4;
          need(len); out.set(src.subarray(pos, pos + len), op); op += Math.min(len, src.length - pos); pos += len;
          continue;
        }
        let lt, dt;
        if (type === 1){ fixed(); lt = FIXL; dt = FIXD; }
        else if (type === 2){
          const hl = bits(5) + 257, hd = bits(5) + 1, hc = bits(4) + 4;
          const cl = new Uint8Array(19);
          for (let i = 0; i < hc; i++) cl[CLORD[i]] = bits(3);
          const ct = table(cl, 19);
          const lens = new Uint8Array(hl + hd);
          for (let i = 0; i < hl + hd;){
            const sym = decode(ct);
            if (sym < 16) lens[i++] = sym;
            else {
              let rep = 0, val = 0;
              if (sym === 16){ val = lens[i - 1]; rep = 3 + bits(2); }
              else if (sym === 17) rep = 3 + bits(3);
              else rep = 11 + bits(7);
              while (rep--) lens[i++] = val;
            }
          }
          lt = table(lens.subarray(0, hl), hl); dt = table(lens.subarray(hl), hd);
        } else throw new Error('bad block');
        for (;;){
          const sym = decode(lt);
          if (sym < 256){ need(1); out[op++] = sym; }
          else if (sym === 256) break;
          else {
            const s = sym - 257;
            const len = LBASE[s] + bits(LEXT[s]);
            const ds = decode(dt);
            const dist = DBASE[ds] + bits(DEXT[ds]);
            need(len);
            for (let k = 0; k < len; k++){ out[op] = out[op - dist]; op++; }
          }
        }
      }
    } catch (e) { /* 壊れたストリーム: 読めたところまで使う */ }
    return out.subarray(0, op);
  };
})();

/* ===================== 暗号（MD5・RC4・AES・SHA-256） ===================== */
function md5(data){
  const K = new Int32Array(64), S = [7,12,17,22,5,9,14,20,4,11,16,23,6,10,15,21];
  for (let i = 0; i < 64; i++) K[i] = Math.floor(Math.abs(Math.sin(i + 1)) * 4294967296) | 0;
  const n = data.length, padLen = ((n + 72) >> 6) << 6;
  const p = new Uint8Array(padLen); p.set(data); p[n] = 0x80;
  const bl = n * 8; p[padLen - 8] = bl & 255; p[padLen - 7] = (bl >>> 8) & 255; p[padLen - 6] = (bl >>> 16) & 255; p[padLen - 5] = (bl >>> 24) & 255;
  let a0 = 0x67452301, b0 = 0xefcdab89 | 0, c0 = 0x98badcfe | 0, d0 = 0x10325476;
  const M = new Int32Array(16);
  for (let off = 0; off < padLen; off += 64){
    for (let i = 0; i < 16; i++) M[i] = p[off + i * 4] | (p[off + i * 4 + 1] << 8) | (p[off + i * 4 + 2] << 16) | (p[off + i * 4 + 3] << 24);
    let A = a0, B = b0, C = c0, D = d0;
    for (let i = 0; i < 64; i++){
      let F, g;
      if (i < 16){ F = (B & C) | (~B & D); g = i; }
      else if (i < 32){ F = (D & B) | (~D & C); g = (5 * i + 1) & 15; }
      else if (i < 48){ F = B ^ C ^ D; g = (3 * i + 5) & 15; }
      else { F = C ^ (B | ~D); g = (7 * i) & 15; }
      const s = S[(i >> 4) * 4 + (i & 3)];
      const t = D; D = C; C = B;
      const x = (A + F + K[i] + M[g]) | 0;
      B = (B + ((x << s) | (x >>> (32 - s)))) | 0; A = t;
    }
    a0 = (a0 + A) | 0; b0 = (b0 + B) | 0; c0 = (c0 + C) | 0; d0 = (d0 + D) | 0;
  }
  const out = new Uint8Array(16);
  [a0, b0, c0, d0].forEach((v, i) => { out[i * 4] = v & 255; out[i * 4 + 1] = (v >>> 8) & 255; out[i * 4 + 2] = (v >>> 16) & 255; out[i * 4 + 3] = (v >>> 24) & 255; });
  return out;
}
function rc4(key, data){
  const s = new Uint8Array(256); for (let i = 0; i < 256; i++) s[i] = i;
  for (let i = 0, j = 0; i < 256; i++){ j = (j + s[i] + key[i % key.length]) & 255; const t = s[i]; s[i] = s[j]; s[j] = t; }
  const out = new Uint8Array(data.length);
  for (let k = 0, i = 0, j = 0; k < data.length; k++){
    i = (i + 1) & 255; j = (j + s[i]) & 255; const t = s[i]; s[i] = s[j]; s[j] = t;
    out[k] = data[k] ^ s[(s[i] + s[j]) & 255];
  }
  return out;
}
const AES = (() => {
  const sbox = new Uint8Array(256), inv = new Uint8Array(256);
  let p = 1, q = 1;
  do {
    p = p ^ ((p << 1) & 255) ^ (p & 0x80 ? 0x1b : 0);
    q ^= q << 1; q ^= q << 2; q ^= q << 4; q &= 255; if (q & 0x80) q ^= 0x09;
    const x = q ^ ((q << 1) | (q >> 7)) ^ ((q << 2) | (q >> 6)) ^ ((q << 3) | (q >> 5)) ^ ((q << 4) | (q >> 4));
    sbox[p] = (x ^ 0x63) & 255;
  } while (p !== 1);
  sbox[0] = 0x63;
  for (let i = 0; i < 256; i++) inv[sbox[i]] = i;
  const mul = (a, b) => { let r = 0; while (b){ if (b & 1) r ^= a; a = (a << 1) ^ (a & 0x80 ? 0x11b : 0); b >>= 1; } return r & 255; };
  function expand(key){
    const nk = key.length / 4, nr = nk + 6, w = new Uint8Array(16 * (nr + 1));
    w.set(key); let rcon = 1;
    for (let i = nk; i < 4 * (nr + 1); i++){
      let t = w.slice((i - 1) * 4, i * 4);
      if (i % nk === 0){ t = new Uint8Array([sbox[t[1]] ^ rcon, sbox[t[2]], sbox[t[3]], sbox[t[0]]]); rcon = mul(rcon, 2); }
      else if (nk > 6 && i % nk === 4) t = t.map(b => sbox[b]);
      for (let j = 0; j < 4; j++) w[i * 4 + j] = w[(i - nk) * 4 + j] ^ t[j];
    }
    return {w, nr};
  }
  function decBlock(ks, inp){
    const {w, nr} = ks, s = new Uint8Array(16);
    for (let i = 0; i < 16; i++) s[i] = inp[i] ^ w[nr * 16 + i];
    for (let r = nr - 1; r >= 0; r--){
      // inverse shift rows + inverse sub bytes
      const t = s.slice();
      for (let c = 0; c < 4; c++) for (let row = 0; row < 4; row++) s[((c + row) % 4) * 4 + row] = inv[t[c * 4 + row]];
      for (let i = 0; i < 16; i++) s[i] ^= w[r * 16 + i];
      if (r > 0) for (let c = 0; c < 4; c++){
        const a = s.slice(c * 4, c * 4 + 4);
        s[c * 4] = mul(a[0], 14) ^ mul(a[1], 11) ^ mul(a[2], 13) ^ mul(a[3], 9);
        s[c * 4 + 1] = mul(a[0], 9) ^ mul(a[1], 14) ^ mul(a[2], 11) ^ mul(a[3], 13);
        s[c * 4 + 2] = mul(a[0], 13) ^ mul(a[1], 9) ^ mul(a[2], 14) ^ mul(a[3], 11);
        s[c * 4 + 3] = mul(a[0], 11) ^ mul(a[1], 13) ^ mul(a[2], 9) ^ mul(a[3], 14);
      }
    }
    return s;
  }
  function encBlock(ks, inp){
    const {w, nr} = ks, s = new Uint8Array(16);
    for (let i = 0; i < 16; i++) s[i] = inp[i] ^ w[i];
    for (let r = 1; r <= nr; r++){
      const t = s.map(b => sbox[b]);
      for (let c = 0; c < 4; c++) for (let row = 0; row < 4; row++) s[c * 4 + row] = t[((c + row) % 4) * 4 + row];
      if (r < nr) for (let c = 0; c < 4; c++){
        const a = s.slice(c * 4, c * 4 + 4);
        s[c * 4] = mul(a[0], 2) ^ mul(a[1], 3) ^ a[2] ^ a[3];
        s[c * 4 + 1] = a[0] ^ mul(a[1], 2) ^ mul(a[2], 3) ^ a[3];
        s[c * 4 + 2] = a[0] ^ a[1] ^ mul(a[2], 2) ^ mul(a[3], 3);
        s[c * 4 + 3] = mul(a[0], 3) ^ a[1] ^ a[2] ^ mul(a[3], 2);
      }
      for (let i = 0; i < 16; i++) s[i] ^= w[r * 16 + i];
    }
    return s;
  }
  return {
    /** CBC で復号。data の先頭 16 バイトが IV。パディングを外す */
    decrypt(key, data){
      if (data.length < 32 || data.length % 16) return new Uint8Array(0);
      const ks = expand(key), out = new Uint8Array(data.length - 16);
      let prev = data.subarray(0, 16);
      for (let o = 16; o < data.length; o += 16){
        const blk = data.subarray(o, o + 16), d = decBlock(ks, blk);
        for (let i = 0; i < 16; i++) out[o - 16 + i] = d[i] ^ prev[i];
        prev = blk;
      }
      const pad = out[out.length - 1];
      return pad >= 1 && pad <= 16 ? out.subarray(0, out.length - pad) : out;
    },
    /** CBC で暗号化（パディングなし。長さは 16 の倍数） */
    encryptNoPad(key, iv, data){
      const ks = expand(key), out = new Uint8Array(data.length);
      let prev = iv;
      for (let o = 0; o < data.length; o += 16){
        const x = new Uint8Array(16);
        for (let i = 0; i < 16; i++) x[i] = data[o + i] ^ prev[i];
        prev = encBlock(ks, x); out.set(prev, o);
      }
      return out;
    },
    /** ECB で 1 ブロック復号（R6 の Perms 用） */
    decryptEcb(key, data){ return decBlock(expand(key), data); },
  };
})();
function sha256(data){
  const K = new Uint32Array([0x428a2f98,0x71374491,0xb5c0fbcf,0xe9b5dba5,0x3956c25b,0x59f111f1,0x923f82a4,0xab1c5ed5,0xd807aa98,0x12835b01,0x243185be,0x550c7dc3,0x72be5d74,0x80deb1fe,0x9bdc06a7,0xc19bf174,0xe49b69c1,0xefbe4786,0x0fc19dc6,0x240ca1cc,0x2de92c6f,0x4a7484aa,0x5cb0a9dc,0x76f988da,0x983e5152,0xa831c66d,0xb00327c8,0xbf597fc7,0xc6e00bf3,0xd5a79147,0x06ca6351,0x14292967,0x27b70a85,0x2e1b2138,0x4d2c6dfc,0x53380d13,0x650a7354,0x766a0abb,0x81c2c92e,0x92722c85,0xa2bfe8a1,0xa81a664b,0xc24b8b70,0xc76c51a3,0xd192e819,0xd6990624,0xf40e3585,0x106aa070,0x19a4c116,0x1e376c08,0x2748774c,0x34b0bcb5,0x391c0cb3,0x4ed8aa4a,0x5b9cca4f,0x682e6ff3,0x748f82ee,0x78a5636f,0x84c87814,0x8cc70208,0x90befffa,0xa4506ceb,0xbef9a3f7,0xc67178f2]);
  const H = new Uint32Array([0x6a09e667,0xbb67ae85,0x3c6ef372,0xa54ff53a,0x510e527f,0x9b05688c,0x1f83d9ab,0x5be0cd19]);
  const n = data.length, padLen = ((n + 72) >> 6) << 6, p = new Uint8Array(padLen);
  p.set(data); p[n] = 0x80;
  const bl = n * 8; for (let i = 0; i < 4; i++) p[padLen - 1 - i] = (bl >>> (8 * i)) & 255;
  const W = new Uint32Array(64), r = (x, k) => (x >>> k) | (x << (32 - k));
  for (let off = 0; off < padLen; off += 64){
    for (let i = 0; i < 16; i++) W[i] = (p[off + 4 * i] << 24) | (p[off + 4 * i + 1] << 16) | (p[off + 4 * i + 2] << 8) | p[off + 4 * i + 3];
    for (let i = 16; i < 64; i++){
      const s0 = r(W[i - 15], 7) ^ r(W[i - 15], 18) ^ (W[i - 15] >>> 3), s1 = r(W[i - 2], 17) ^ r(W[i - 2], 19) ^ (W[i - 2] >>> 10);
      W[i] = W[i - 16] + s0 + W[i - 7] + s1;
    }
    let [a, b, c, d, e, f, g, h] = H;
    for (let i = 0; i < 64; i++){
      const t1 = (h + (r(e, 6) ^ r(e, 11) ^ r(e, 25)) + ((e & f) ^ (~e & g)) + K[i] + W[i]) >>> 0;
      const t2 = ((r(a, 2) ^ r(a, 13) ^ r(a, 22)) + ((a & b) ^ (a & c) ^ (b & c))) >>> 0;
      h = g; g = f; f = e; e = (d + t1) >>> 0; d = c; c = b; b = a; a = (t1 + t2) >>> 0;
    }
    H[0] += a; H[1] += b; H[2] += c; H[3] += d; H[4] += e; H[5] += f; H[6] += g; H[7] += h;
  }
  const out = new Uint8Array(32);
  for (let i = 0; i < 8; i++){ out[4 * i] = H[i] >>> 24; out[4 * i + 1] = (H[i] >>> 16) & 255; out[4 * i + 2] = (H[i] >>> 8) & 255; out[4 * i + 3] = H[i] & 255; }
  return out;
}
/** SHA-384 / SHA-512（R6 の暗号でだけ使う。BigInt で素直に） */
function sha512(data, is384){
  const K = ['428a2f98d728ae22','7137449123ef65cd','b5c0fbcfec4d3b2f','e9b5dba58189dbbc','3956c25bf348b538','59f111f1b605d019','923f82a4af194f9b','ab1c5ed5da6d8118','d807aa98a3030242','12835b0145706fbe','243185be4ee4b28c','550c7dc3d5ffb4e2','72be5d74f27b896f','80deb1fe3b1696b1','9bdc06a725c71235','c19bf174cf692694','e49b69c19ef14ad2','efbe4786384f25e3','0fc19dc68b8cd5b5','240ca1cc77ac9c65','2de92c6f592b0275','4a7484aa6ea6e483','5cb0a9dcbd41fbd4','76f988da831153b5','983e5152ee66dfab','a831c66d2db43210','b00327c898fb213f','bf597fc7beef0ee4','c6e00bf33da88fc2','d5a79147930aa725','06ca6351e003826f','142929670a0e6e70','27b70a8546d22ffc','2e1b21385c26c926','4d2c6dfc5ac42aed','53380d139d95b3df','650a73548baf63de','766a0abb3c77b2a8','81c2c92e47edaee6','92722c851482353b','a2bfe8a14cf10364','a81a664bbc423001','c24b8b70d0f89791','c76c51a30654be30','d192e819d6ef5218','d69906245565a910','f40e35855771202a','106aa07032bbd1b8','19a4c116b8d2d0c8','1e376c085141ab53','2748774cdf8eeb99','34b0bcb5e19b48a8','391c0cb3c5c95a63','4ed8aa4ae3418acb','5b9cca4f7763e373','682e6ff3d6b2b8a3','748f82ee5defb2fc','78a5636f43172f60','84c87814a1f0ab72','8cc702081a6439ec','90befffa23631e28','a4506cebde82bde9','bef9a3f7b2c67915','c67178f2e372532b','ca273eceea26619c','d186b8c721c0c207','eada7dd6cde0eb1e','f57d4f7fee6ed178','06f067aa72176fba','0a637dc5a2c898a6','113f9804bef90dae','1b710b35131c471b','28db77f523047d84','32caab7b40c72493','3c9ebe0a15c9bebc','431d67c49c100d4c','4cc5d4becb3e42b6','597f299cfc657e2a','5fcb6fab3ad6faec','6c44198c4a475817'].map(h => BigInt('0x' + h));
  const M = (1n << 64n) - 1n;
  let H = (is384
    ? ['cbbb9d5dc1059ed8','629a292a367cd507','9159015a3070dd17','152fecd8f70e5939','67332667ffc00b31','8eb44a8768581511','db0c2e0d64f98fa7','47b5481dbefa4fa4']
    : ['6a09e667f3bcc908','bb67ae8584caa73b','3c6ef372fe94f82b','a54ff53a5f1d36f1','510e527fade682d1','9b05688c2b3e6c1f','1f83d9abfb41bd6b','5be0cd19137e2179']).map(h => BigInt('0x' + h));
  const n = data.length, padLen = ((n + 144) >> 7) << 7, p = new Uint8Array(padLen);
  p.set(data); p[n] = 0x80;
  const bl = n * 8; for (let i = 0; i < 6; i++) p[padLen - 1 - i] = Math.floor(bl / 2 ** (8 * i)) & 255;
  const r = (x, k) => ((x >> BigInt(k)) | (x << BigInt(64 - k))) & M;
  const W = new Array(80);
  for (let off = 0; off < padLen; off += 128){
    for (let i = 0; i < 16; i++){ let v = 0n; for (let j = 0; j < 8; j++) v = (v << 8n) | BigInt(p[off + 8 * i + j]); W[i] = v; }
    for (let i = 16; i < 80; i++){
      const s0 = r(W[i - 15], 1) ^ r(W[i - 15], 8) ^ (W[i - 15] >> 7n), s1 = r(W[i - 2], 19) ^ r(W[i - 2], 61) ^ (W[i - 2] >> 6n);
      W[i] = (W[i - 16] + s0 + W[i - 7] + s1) & M;
    }
    let [a, b, c, d, e, f, g, h] = H;
    for (let i = 0; i < 80; i++){
      const t1 = (h + (r(e, 14) ^ r(e, 18) ^ r(e, 41)) + ((e & f) ^ (~e & M & g)) + K[i] + W[i]) & M;
      const t2 = ((r(a, 28) ^ r(a, 34) ^ r(a, 39)) + ((a & b) ^ (a & c) ^ (b & c))) & M;
      h = g; g = f; f = e; e = (d + t1) & M; d = c; c = b; b = a; a = (t1 + t2) & M;
    }
    H = H.map((x, i) => (x + [a, b, c, d, e, f, g, h][i]) & M);
  }
  const out = new Uint8Array(is384 ? 48 : 64);
  for (let i = 0; i < out.length / 8; i++) for (let j = 0; j < 8; j++) out[8 * i + j] = Number((H[i] >> BigInt(56 - 8 * j)) & 255n);
  return out;
}

/* ===================== PDF のオブジェクト ===================== */
class Name { constructor(n){ this.n = n; } toString(){ return '/' + this.n; } }
const NAMES = new Map();
const N = n => { let x = NAMES.get(n); if (!x){ x = new Name(n); NAMES.set(n, x); } return x; };
class Ref { constructor(num, gen){ this.num = num; this.gen = gen; } }
class Str { constructor(b, hex){ this.b = b; this.hex = !!hex; } get s(){ return latin1(this.b); } }
class Dict {
  constructor(){ this.m = new Map(); }
  get(k){ return this.m.get(k); }
  set(k, v){ this.m.set(k, v); return this; }
  has(k){ return this.m.has(k); }
  delete(k){ this.m.delete(k); }
  keys(){ return [...this.m.keys()]; }
}
class Stream { constructor(dict, raw){ this.dict = dict; this.raw = raw; this.data = null; } }
class Op { constructor(c){ this.c = c; } }
const isName = (x, n) => x instanceof Name && (n === undefined || x.n === n);

/* ===================== 字句・構文 ===================== */
const WS = new Uint8Array(256); for (const c of [0, 9, 10, 12, 13, 32]) WS[c] = 1;
const DELIM = new Uint8Array(256); for (const c of '()<>[]{}/%') DELIM[c.charCodeAt(0)] = 1;
class Lexer {
  constructor(u8, pos = 0){ this.u = u8; this.p = pos; }
  skip(){
    const u = this.u;
    for (;;){
      while (this.p < u.length && WS[u[this.p]]) this.p++;
      if (u[this.p] === 37){ while (this.p < u.length && u[this.p] !== 10 && u[this.p] !== 13) this.p++; continue; }
      return;
    }
  }
  /** 次のトークン（数・名前・文字列・区切り・キーワード） */
  next(){
    this.skip();
    const u = this.u;
    if (this.p >= u.length) return undefined;
    const c = u[this.p];
    if (c === 47){ // 名前
      let s = ''; this.p++;
      while (this.p < u.length && !WS[u[this.p]] && !DELIM[u[this.p]]){
        if (u[this.p] === 35 && this.p + 2 < u.length){ const h = parseInt(String.fromCharCode(u[this.p + 1], u[this.p + 2]), 16); if (!isNaN(h)){ s += String.fromCharCode(h); this.p += 3; continue; } }
        s += String.fromCharCode(u[this.p++]);
      }
      return N(s);
    }
    if (c === 40) return this.litStr();
    if (c === 60){
      if (u[this.p + 1] === 60){ this.p += 2; return '<<'; }
      return this.hexStr();
    }
    if (c === 62 && u[this.p + 1] === 62){ this.p += 2; return '>>'; }
    if (c === 91 || c === 93 || c === 123 || c === 125){ this.p++; return String.fromCharCode(c); }
    if (c === 41 || c === 62){ this.p++; return this.next(); } // ゴミ
    // 数かキーワード
    const st = this.p;
    while (this.p < u.length && !WS[u[this.p]] && !DELIM[u[this.p]]) this.p++;
    const t = latin1(u, st, this.p);
    if (/^[+-]?(\d+\.?\d*|\.\d+)$/.test(t)) return parseFloat(t);
    if (/^[+-]?\d*\.?\d*[+-]\d/.test(t)) return parseFloat(t) || 0; // 「0.-5」のような壊れた数
    return new Op(t);
  }
  litStr(){
    const u = this.u, out = []; let depth = 1; this.p++;
    while (this.p < u.length){
      let c = u[this.p++];
      if (c === 40) depth++;
      else if (c === 41){ if (--depth === 0) break; }
      else if (c === 92){
        c = u[this.p++];
        const m = {110: 10, 114: 13, 116: 9, 98: 8, 102: 12};
        if (m[c] !== undefined){ out.push(m[c]); continue; }
        if (c === 13){ if (u[this.p] === 10) this.p++; continue; }
        if (c === 10) continue;
        if (c >= 48 && c <= 55){
          let v = c - 48;
          for (let k = 0; k < 2 && u[this.p] >= 48 && u[this.p] <= 55; k++) v = v * 8 + u[this.p++] - 48;
          out.push(v & 255); continue;
        }
      }
      out.push(c);
    }
    return new Str(Uint8Array.from(out));
  }
  hexStr(){
    const u = this.u; this.p++;
    const out = []; let hi = -1;
    while (this.p < u.length && u[this.p] !== 62){
      const c = u[this.p++];
      const v = c >= 48 && c <= 57 ? c - 48 : c >= 65 && c <= 70 ? c - 55 : c >= 97 && c <= 102 ? c - 87 : -1;
      if (v < 0) continue;
      if (hi < 0) hi = v; else { out.push(hi * 16 + v); hi = -1; }
    }
    if (hi >= 0) out.push(hi * 16);
    this.p++;
    return new Str(Uint8Array.from(out), true);
  }
}
/** トークンからオブジェクトを組み立てる（R は参照） */
function parseObj(lx, tok = lx.next()){
  if (tok === '<<'){
    const d = new Dict();
    for (;;){
      const k = lx.next();
      if (k === '>>' || k === undefined) break;
      if (!(k instanceof Name)) continue;
      d.set(k.n, parseObj(lx));
    }
    return d;
  }
  if (tok === '['){
    const a = [];
    for (;;){
      const save = lx.p;
      const t = lx.next();
      if (t === ']' || t === undefined) break;
      if (t instanceof Op && (t.c === 'endobj' || t.c === 'stream')){ lx.p = save; break; }
      a.push(parseObj(lx, t));
    }
    return refs(a);
  }
  if (typeof tok === 'number' && Number.isInteger(tok) && tok >= 0){
    const save = lx.p;
    const t2 = lx.next();
    if (typeof t2 === 'number' && Number.isInteger(t2)){
      const t3 = lx.next();
      if (t3 instanceof Op && t3.c === 'R') return new Ref(tok, t2);
    }
    lx.p = save;
    return tok;
  }
  if (tok instanceof Op){
    if (tok.c === 'true') return true;
    if (tok.c === 'false') return false;
    if (tok.c === 'null') return null;
  }
  return tok;
}
function refs(a){ return a; }

/* ===================== 圧縮・符号化を戻す ===================== */
function predictor(data, parms){
  const pred = num(parms?.get('Predictor'), 1);
  if (pred < 2) return data;
  const colors = num(parms.get('Colors'), 1), bpc = num(parms.get('BitsPerComponent'), 8), cols = num(parms.get('Columns'), 1);
  const bpp = Math.max(1, Math.ceil(colors * bpc / 8)), row = Math.ceil(colors * bpc * cols / 8);
  if (pred === 2){ // TIFF
    if (bpc !== 8) return data;
    const out = data.slice();
    for (let r = 0; r + row <= out.length; r += row) for (let i = bpp; i < row; i++) out[r + i] = (out[r + i] + out[r + i - bpp]) & 255;
    return out;
  }
  const rows = Math.floor(data.length / (row + 1)), out = new Uint8Array(rows * row);
  let prev = new Uint8Array(row);
  for (let r = 0; r < rows; r++){
    const type = data[r * (row + 1)], cur = data.subarray(r * (row + 1) + 1, (r + 1) * (row + 1)), o = out.subarray(r * row, (r + 1) * row);
    for (let i = 0; i < row; i++){
      const a = i >= bpp ? o[i - bpp] : 0, b = prev[i], c = i >= bpp ? prev[i - bpp] : 0;
      let v = cur[i];
      if (type === 1) v += a; else if (type === 2) v += b; else if (type === 3) v += (a + b) >> 1;
      else if (type === 4){ const pp = a + b - c, pa = Math.abs(pp - a), pb = Math.abs(pp - b), pc = Math.abs(pp - c); v += pa <= pb && pa <= pc ? a : pb <= pc ? b : c; }
      o[i] = v & 255;
    }
    prev = o;
  }
  return out;
}
function asciiHex(d){
  const out = []; let hi = -1;
  for (const c of d){
    if (c === 62) break;
    const v = c >= 48 && c <= 57 ? c - 48 : c >= 65 && c <= 70 ? c - 55 : c >= 97 && c <= 102 ? c - 87 : -1;
    if (v < 0) continue;
    if (hi < 0) hi = v; else { out.push(hi * 16 + v); hi = -1; }
  }
  if (hi >= 0) out.push(hi * 16);
  return Uint8Array.from(out);
}
function ascii85(d){
  const out = []; let tup = [], i = 0;
  if (d[0] === 60 && d[1] === 126) i = 2;
  for (; i < d.length; i++){
    const c = d[i];
    if (c === 126) break;
    if (WS[c]) continue;
    if (c === 122 && !tup.length){ out.push(0, 0, 0, 0); continue; }
    tup.push(c - 33);
    if (tup.length === 5){ let v = 0; for (const t of tup) v = v * 85 + t; out.push((v >>> 24) & 255, (v >>> 16) & 255, (v >>> 8) & 255, v & 255); tup = []; }
  }
  if (tup.length > 1){
    const n = tup.length; while (tup.length < 5) tup.push(84);
    let v = 0; for (const t of tup) v = v * 85 + t;
    const b = [(v >>> 24) & 255, (v >>> 16) & 255, (v >>> 8) & 255, v & 255];
    for (let k = 0; k < n - 1; k++) out.push(b[k]);
  }
  return Uint8Array.from(out);
}
function lzw(d, early = 1){
  const out = []; let dict = [], bits = 9, bit = 0, nb = 0, p = 0, prev = null;
  const reset = () => { dict = []; for (let i = 0; i < 256; i++) dict.push([i]); dict.push(null, null); bits = 9; };
  reset();
  for (;;){
    while (nb < bits){ if (p >= d.length) return Uint8Array.from(out); bit = (bit << 8) | d[p++]; nb += 8; }
    const code = (bit >> (nb - bits)) & ((1 << bits) - 1); nb -= bits;
    if (code === 256){ reset(); prev = null; continue; }
    if (code === 257) break;
    let entry;
    if (code < dict.length && dict[code]) entry = dict[code];
    else if (prev) entry = prev.concat([prev[0]]);
    else break;
    for (const b of entry) out.push(b);
    if (prev) dict.push(prev.concat([entry[0]]));
    prev = entry;
    if (dict.length + early >= (1 << bits) && bits < 12) bits++;
  }
  return Uint8Array.from(out);
}
function runLength(d){
  const out = [];
  for (let i = 0; i < d.length;){
    const n = d[i++];
    if (n === 128) break;
    if (n < 128){ for (let k = 0; k <= n && i < d.length; k++) out.push(d[i++]); }
    else { const b = d[i++]; for (let k = 0; k < 257 - n; k++) out.push(b); }
  }
  return Uint8Array.from(out);
}
const num = (x, def = 0) => typeof x === 'number' ? x : def;

/* ===================== 文書 ===================== */
class PdfDoc {
  constructor(u8){
    this.u = u8 instanceof Uint8Array ? u8 : new Uint8Array(u8);
    this.xref = new Map(); this.cache = new Map(); this.trailer = new Dict();
    this.crypt = null;
    try { this.readXrefChain(); } catch (e) { this.xref.clear(); }
    // 暗号は、ほかのオブジェクト（オブジェクトストリームの中の Root など）を読む前に用意する
    const enc = this.trailer.get('Encrypt');
    if (enc){ this.setupCrypt(this.resolve(enc)); this.cache.clear(); }
    if (!this.trailer.get('Root') || !this.getObj(this.trailer.get('Root'))) this.rebuild();
  }
  /* ---- xref ---- */
  readXrefChain(){
    const tail = latin1(this.u, Math.max(0, this.u.length - 2048));
    const m = /startxref\s+(\d+)/g; let last = null, x;
    while ((x = m.exec(tail))) last = +x[1];
    if (last === null) throw new Error('startxref がありません');
    const seen = new Set(); let off = last, first = true;
    while (off !== undefined && off !== null && !seen.has(off)){
      seen.add(off);
      const tr = this.readXref(off);
      if (first){ this.trailer = tr; first = false; }
      else for (const k of tr.keys()) if (!this.trailer.has(k) && k !== 'Prev' && k !== 'XRefStm') this.trailer.set(k, tr.get(k));
      const stm = tr.get('XRefStm');
      if (typeof stm === 'number' && !seen.has(stm)){ seen.add(stm); try { this.readXref(stm); } catch {} }
      off = tr.get('Prev');
      if (typeof off !== 'number') break;
    }
  }
  readXref(off){
    const lx = new Lexer(this.u, off);
    const t = lx.next();
    if (t instanceof Op && t.c === 'xref'){
      for (;;){
        const s = lx.next();
        if (s instanceof Op && s.c === 'trailer') break;
        if (typeof s !== 'number') throw new Error('xref が読めません');
        const n = lx.next();
        for (let i = 0; i < n; i++){
          const o = lx.next(), g = lx.next(), k = lx.next();
          const id = s + i;
          if (!this.xref.has(id) && k instanceof Op && k.c === 'n' && o > 0) this.xref.set(id, {t: 1, off: o, gen: g});
          else if (!this.xref.has(id) && k instanceof Op && k.c === 'f') this.xref.set(id, {t: 0});
        }
      }
      return parseObj(lx);
    }
    // xref ストリーム
    lx.p = off;
    const o = this.parseIndirect(off);
    if (!(o && o.obj instanceof Stream)) throw new Error('xref ストリームが読めません');
    const d = o.obj.dict, data = this.decode(o.obj, true);
    const W = d.get('W').map(v => num(v)), idx = d.get('Index') || [0, num(d.get('Size'))];
    const rowLen = W[0] + W[1] + W[2]; let p = 0;
    const field = (w, def) => { if (!w) return def; let v = 0; for (let k = 0; k < w; k++) v = v * 256 + data[p++]; return v; };
    for (let k = 0; k < idx.length; k += 2){
      for (let i = 0; i < idx[k + 1]; i++){
        if (p + rowLen > data.length) break;
        const type = field(W[0], 1), f2 = field(W[1], 0), f3 = field(W[2], 0), id = idx[k] + i;
        if (this.xref.has(id)) continue;
        if (type === 1) this.xref.set(id, {t: 1, off: f2, gen: f3});
        else if (type === 2) this.xref.set(id, {t: 2, stm: f2, idx: f3});
        else if (type === 0) this.xref.set(id, {t: 0});
      }
    }
    return d;
  }
  /** xref が壊れているときに、ファイル全体から「N G obj」を探して作り直す */
  rebuild(){
    this.xref.clear(); this.cache.clear();
    const s = latin1(this.u), re = /(\d+)\s+(\d+)\s+obj\b/g; let m;
    while ((m = re.exec(s))){
      const id = +m[1];
      if (m.index > 0 && !/\s/.test(s[m.index - 1])) continue;
      this.xref.set(id, {t: 1, off: m.index, gen: +m[2]});
    }
    const tr = new Dict();
    const re2 = /trailer\s*<</g;
    while ((m = re2.exec(s))){
      try { const d = parseObj(new Lexer(this.u, m.index + 7)); for (const k of d.keys()) tr.set(k, d.get(k)); } catch {}
    }
    // 先に XRef ストリームから Encrypt などを拾い、暗号を用意してから、オブジェクトストリームを読む
    for (const [id, e] of [...this.xref]){
      const o = this.getObj(new Ref(id, e.gen));
      if (o instanceof Stream && isName(o.dict.get('Type'), 'XRef')) for (const k of ['Root', 'Info', 'Encrypt', 'ID']) if (o.dict.get(k) && !tr.get(k)) tr.set(k, o.dict.get(k));
    }
    if (!this.crypt && tr.get('Encrypt')){ const t0 = this.trailer; this.trailer = tr; try { this.setupCrypt(this.resolve(tr.get('Encrypt'))); } finally { this.trailer = t0; } }
    this.cache.clear();
    // オブジェクトストリームの中身も登録し、Root を探す
    for (const [id, e] of [...this.xref]){
      const o = this.getObj(new Ref(id, e.gen));
      if (o instanceof Stream && isName(o.dict.get('Type'), 'ObjStm')){
        try {
          const data = this.decode(o, true), n = num(o.dict.get('N')), lx = new Lexer(data);
          for (let i = 0; i < n; i++){ const on = lx.next(); lx.next(); if (!this.xref.has(on) || this.xref.get(on).t !== 1) this.xref.set(on, {t: 2, stm: id, idx: i}); }
        } catch {}
      }
      if (o instanceof Stream && isName(o.dict.get('Type'), 'XRef')) for (const k of ['Root', 'Info', 'Encrypt', 'ID']) if (o.dict.get(k) && !tr.get(k)) tr.set(k, o.dict.get(k));
    }
    if (!tr.get('Root')){
      for (const [id, e] of this.xref){ const o = this.getObj(new Ref(id, e.gen || 0)); if (o instanceof Dict && isName(o.get('Type'), 'Catalog')){ tr.set('Root', new Ref(id, e.gen || 0)); break; } }
    }
    this.trailer = tr;
    this.cache.clear();
  }
  /** off にある「N G obj ... endobj」を読む */
  parseIndirect(off){
    const lx = new Lexer(this.u, off);
    const n = lx.next(), g = lx.next(), k = lx.next();
    if (typeof n !== 'number' || !(k instanceof Op) || k.c !== 'obj') return null;
    let obj = parseObj(lx);
    const save = lx.p, t = lx.next();
    if (t instanceof Op && t.c === 'stream' && obj instanceof Dict){
      let p = lx.p;
      if (this.u[p] === 13) p++;
      if (this.u[p] === 10) p++;
      let len = obj.get('Length');
      if (len instanceof Ref) len = this.resolve(len);
      len = num(len, -1);
      let end = p + len;
      const ok = len >= 0 && end <= this.u.length && /^\s*endstream/.test(latin1(this.u, end, Math.min(this.u.length, end + 20)));
      if (!ok){ // 長さが違う → endstream を探す
        const s = latin1(this.u, p, Math.min(this.u.length, p + Math.max(len, 0) + 1e7));
        const i = s.indexOf('endstream');
        end = p + (i < 0 ? s.length : i);
        while (end > p && (this.u[end - 1] === 10 || this.u[end - 1] === 13)) end--;
      }
      obj = new Stream(obj, this.u.subarray(p, end));
    } else lx.p = save;
    return {num: n, gen: g, obj};
  }
  getObj(ref){
    const id = ref instanceof Ref ? ref.num : ref;
    if (this.cache.has(id)) return this.cache.get(id);
    const e = this.xref.get(id);
    let obj = null;
    this.cache.set(id, null); // 循環よけ
    try {
      if (e?.t === 1){
        const r = this.parseIndirect(e.off);
        if (r && r.num === id){ obj = r.obj; if (this.crypt && !(obj instanceof Stream && isName(obj.dict.get('Type'), 'XRef'))) this.decryptObj(obj, id, r.gen); }
        else if (r){ obj = r.obj; }
      } else if (e?.t === 2){
        const stm = this.getObj(e.stm);
        if (stm instanceof Stream){
          if (!stm.objs){
            const data = this.decode(stm), n = num(stm.dict.get('N')), first = num(stm.dict.get('First')), lx = new Lexer(data);
            stm.objs = new Map(); const offs = [];
            for (let i = 0; i < n; i++){ const on = lx.next(), oo = lx.next(); offs.push([on, oo]); }
            for (const [on, oo] of offs){ try { stm.objs.set(on, parseObj(new Lexer(data, first + oo))); } catch {} }
          }
          obj = stm.objs.get(id) ?? null;
        }
      }
    } catch { obj = null; }
    if (obj instanceof Stream){ obj.num = id; }
    this.cache.set(id, obj);
    return obj;
  }
  resolve(x){ let k = 0; while (x instanceof Ref && k++ < 10) x = this.getObj(x); return x; }
  get(d, key){ return d instanceof Dict ? this.resolve(d.get(key)) : d instanceof Stream ? this.resolve(d.dict.get(key)) : undefined; }

  /* ---- ストリームの中身 ---- */
  decode(stream, noCache){
    if (stream.data && !noCache) return stream.data;
    let data = stream.raw;
    let filters = this.resolve(stream.dict.get('Filter')), parms = this.resolve(stream.dict.get('DecodeParms') ?? stream.dict.get('DP'));
    if (filters instanceof Name) filters = [filters];
    if (!Array.isArray(filters)) filters = [];
    if (!Array.isArray(parms)) parms = [parms];
    stream.image = null;
    for (let i = 0; i < filters.length; i++){
      const f = this.resolve(filters[i])?.n, pm = this.resolve(parms[i]);
      if (f === 'FlateDecode' || f === 'Fl') data = predictor(inflate(data), pm);
      else if (f === 'LZWDecode' || f === 'LZW') data = predictor(lzw(data, num(pm?.get?.('EarlyChange'), 1)), pm);
      else if (f === 'ASCIIHexDecode' || f === 'AHx') data = asciiHex(data);
      else if (f === 'ASCII85Decode' || f === 'A85') data = ascii85(data);
      else if (f === 'RunLengthDecode' || f === 'RL') data = runLength(data);
      else { stream.image = f; break; } // DCT・JPX・JBIG2・CCITT はそのまま
    }
    if (!noCache) stream.data = data;
    return data;
  }

  /* ---- 暗号 ---- */
  setupCrypt(enc){
    if (!(enc instanceof Dict)) return;
    const filter = this.get(enc, 'Filter');
    if (!isName(filter, 'Standard')) throw new Error('この PDF の暗号（' + (filter?.n || '?') + '）は読めません');
    const V = num(this.get(enc, 'V')), R = num(this.get(enc, 'R')), O = this.get(enc, 'O').b, U = this.get(enc, 'U').b;
    const P = num(this.get(enc, 'P')) | 0;
    const id0 = (this.resolve(this.trailer.get('ID')) || [])[0];
    const idb = id0 instanceof Str ? id0.b : new Uint8Array(0);
    let len = num(this.get(enc, 'Length'), 40) / 8;
    let method = 'rc4';
    if (V === 4){
      const cf = this.get(enc, 'CF'), stmf = this.get(enc, 'StmF')?.n || 'Identity';
      const c = cf && this.get(cf, stmf);
      const cfm = c && this.get(c, 'CFM')?.n;
      if (cfm === 'AESV2') method = 'aes';
      else if (cfm === 'None' || stmf === 'Identity') method = 'none';
      len = 16;
    }
    this.encMeta = this.get(enc, 'EncryptMetadata') !== false;
    if (V === 5){
      const UE = this.get(enc, 'UE').b, pw = new Uint8Array(0);
      const hash = R >= 6 ? hashR6 : (p, salt, u) => sha256(concat([p, salt, u]));
      const chk = hash(pw, U.subarray(32, 40), new Uint8Array(0));
      if (chk.some((v, i) => v !== U[i])) throw new Error('パスワードのかかった PDF は読めません（パスワードを外した PDF で試してください）');
      const key = hash(pw, U.subarray(40, 48), new Uint8Array(0));
      const fileKey = AES.decrypt(key, concat([new Uint8Array(16), UE, new Uint8Array(16).fill(16)])).subarray(0, 32);
      this.crypt = {method: 'aes256', key: fileKey};
      return;
    }
    // R2〜R4: 空のユーザーパスワードで鍵を作る
    const PAD = Uint8Array.from([0x28,0xBF,0x4E,0x5E,0x4E,0x75,0x8A,0x41,0x64,0x00,0x4E,0x56,0xFF,0xFA,0x01,0x08,0x2E,0x2E,0x00,0xB6,0xD0,0x68,0x3E,0x80,0x2F,0x0C,0xA9,0xFE,0x64,0x53,0x69,0x7A]);
    const pb = new Uint8Array([P & 255, (P >>> 8) & 255, (P >>> 16) & 255, (P >>> 24) & 255]);
    const parts = [PAD, O.subarray(0, 32), pb, idb];
    if (R >= 4 && !this.encMeta) parts.push(new Uint8Array([255, 255, 255, 255]));
    let key = md5(concat(parts));
    if (R >= 3) for (let i = 0; i < 50; i++) key = md5(key.subarray(0, len));
    // 空のパスワードで開けるか確かめる
    const fk = key.subarray(0, len);
    let ok;
    if (R === 2) ok = rc4(fk, PAD).every((v, i) => v === U[i]);
    else {
      let x = rc4(fk, md5(concat([PAD, idb])));
      for (let i = 1; i <= 19; i++) x = rc4(fk.map(b => b ^ i), x);
      ok = x.every((v, i) => v === U[i]);
    }
    if (!ok) throw new Error('パスワードのかかった PDF は読めません（パスワードを外した PDF で試してください）');
    this.crypt = {method, key: fk};
    void hashR6;
  }
  objKey(id, gen){
    const k = this.crypt.key;
    const parts = [k, new Uint8Array([id & 255, (id >> 8) & 255, (id >> 16) & 255, gen & 255, (gen >> 8) & 255])];
    if (this.crypt.method === 'aes') parts.push(new Uint8Array([0x73, 0x41, 0x6C, 0x54]));
    return md5(concat(parts)).subarray(0, Math.min(k.length + 5, 16));
  }
  decryptBytes(b, id, gen){
    const c = this.crypt;
    if (!c || c.method === 'none') return b;
    if (c.method === 'aes256') return AES.decrypt(c.key, b);
    const k = this.objKey(id, gen);
    return c.method === 'aes' ? AES.decrypt(k, b) : rc4(k, b);
  }
  decryptObj(o, id, gen){
    const walk = x => {
      if (x instanceof Str) x.b = this.decryptBytes(x.b, id, gen);
      else if (Array.isArray(x)) x.forEach(walk);
      else if (x instanceof Dict) for (const k of x.keys()) walk(x.get(k));
      else if (x instanceof Stream){
        walk(x.dict);
        const t = x.dict.get('Type');
        if (!(isName(t, 'Metadata') && !this.encMeta)) x.raw = this.decryptBytes(x.raw, id, gen);
      }
    };
    walk(o);
  }

  /* ---- ページ ---- */
  pages(){
    if (this._pages) return this._pages;
    const out = [], seen = new Set();
    const inh = ['Resources', 'MediaBox', 'CropBox', 'Rotate'];
    const walk = (ref, inherit) => {
      const node = this.resolve(ref);
      if (!(node instanceof Dict) || seen.has(node)) return;
      seen.add(node);
      const kids = this.get(node, 'Kids');
      const here = {...inherit};
      for (const k of inh) if (node.has(k)) here[k] = node.get(k);
      if (Array.isArray(kids) && !isName(node.get('Type'), 'Page')) kids.forEach(k => walk(k, here));
      else out.push({ref: ref instanceof Ref ? ref : null, dict: node, inherit: here});
    };
    const root = this.resolve(this.trailer.get('Root'));
    walk(this.get(root, 'Pages'), {});
    this._pages = out;
    return out;
  }
}
/** R6（AES-256）のハッシュ。空のパスワード用 */
function hashR6(pw, salt, u){
  let K = sha256(concat([pw, salt, u]));
  for (let i = 0; ; i++){
    const one = concat([pw, K, u]);
    const K1 = new Uint8Array(one.length * 64); for (let j = 0; j < 64; j++) K1.set(one, j * one.length);
    const E = AES.encryptNoPad(K.subarray(0, 16), K.subarray(16, 32), K1);
    let mod = 0; for (let j = 0; j < 16; j++) mod += E[j]; mod %= 3;
    K = mod === 0 ? sha256(E) : sha512(E, mod === 1);
    if (i >= 63 && E[E.length - 1] <= i - 32) break;
  }
  return K.subarray(0, 32);
}

/* ===================== 文字コード → Unicode ===================== */
const GLYPHS = (() => {
  const g = {space: ' ', exclam: '!', quotedbl: '"', numbersign: '#', dollar: '$', percent: '%', ampersand: '&', quotesingle: "'", quoteright: '’', quoteleft: '‘',
    parenleft: '(', parenright: ')', asterisk: '*', plus: '+', comma: ',', hyphen: '-', period: '.', slash: '/', colon: ':', semicolon: ';', less: '<', equal: '=',
    greater: '>', question: '?', at: '@', bracketleft: '[', backslash: '\\', bracketright: ']', asciicircum: '^', underscore: '_', grave: '`', braceleft: '{',
    bar: '|', braceright: '}', asciitilde: '~', quotedblleft: '“', quotedblright: '”', quotesinglbase: '‚', quotedblbase: '„', endash: '–', emdash: '—',
    bullet: '•', dagger: '†', daggerdbl: '‡', ellipsis: '…', perthousand: '‰', fi: 'fi', fl: 'fl', ff: 'ff', ffi: 'ffi', ffl: 'ffl', minus: '−', multiply: '×',
    divide: '÷', degree: '°', plusminus: '±', mu: 'μ', micro: 'µ', periodcentered: '·', section: '§', paragraph: '¶', copyright: '©', registered: '®', trademark: '™',
    dotlessi: 'ı', germandbls: 'ß', ae: 'æ', AE: 'Æ', oe: 'œ', OE: 'Œ', oslash: 'ø', Oslash: 'Ø', lslash: 'ł', Lslash: 'Ł', exclamdown: '¡', questiondown: '¿',
    cent: '¢', sterling: '£', yen: '¥', florin: 'ƒ', fraction: '⁄', currency: '¤', guillemotleft: '«', guillemotright: '»', guilsinglleft: '‹', guilsinglright: '›',
    ordfeminine: 'ª', ordmasculine: 'º', logicalnot: '¬', brokenbar: '¦', onehalf: '½', onequarter: '¼', threequarters: '¾', onesuperior: '¹', twosuperior: '²',
    threesuperior: '³', lessequal: '≤', greaterequal: '≥', notequal: '≠', approxequal: '≈', infinity: '∞', partialdiff: '∂', summation: '∑', product: '∏',
    integral: '∫', radical: '√', equivalence: '≡', proportional: '∝', nabla: '∇', gradient: '∇', element: '∈', angle: '∠', similar: '∼', congruent: '≅',
    arrowright: '→', arrowleft: '←', arrowup: '↑', arrowdown: '↓', arrowboth: '↔', arrowdblright: '⇒', arrowdblleft: '⇐', arrowdblboth: '⇔', prime: '′', second: '″',
    dotmath: '⋅', circlemultiply: '⊗', circleplus: '⊕', perpendicular: '⊥', therefore: '∴', universal: '∀', existential: '∃', emptyset: '∅', intersection: '∩',
    union: '∪', propersubset: '⊂', propersuperset: '⊃', reflexsubset: '⊆', reflexsuperset: '⊇', logicaland: '∧', logicalor: '∨', lozenge: '◊', Omega: 'Ω', Delta: 'Δ',
    ring: '˚', cedilla: '¸', acute: '´', dieresis: '¨', macron: '¯', breve: '˘', dotaccent: '˙', caron: 'ˇ', ogonek: '˛', tilde: '˜', circumflex: 'ˆ', hungarumlaut: '˝',
    nbspace: ' ', sfthyphen: '-', uni00A0: ' ', visiblespace: ' ', angbracketleft: '⟨', angbracketright: '⟩', aleph: 'ℵ', weierstrass: '℘', Ifraktur: 'ℑ', Rfraktur: 'ℜ'};
  const greek = 'Alpha Α Beta Β Gamma Γ Epsilon Ε Zeta Ζ Eta Η Theta Θ Iota Ι Kappa Κ Lambda Λ Mu Μ Nu Ν Xi Ξ Omicron Ο Pi Π Rho Ρ Sigma Σ Tau Τ Upsilon Υ Phi Φ Chi Χ Psi Ψ alpha α beta β gamma γ delta δ epsilon ε zeta ζ eta η theta θ iota ι kappa κ lambda λ nu ν xi ξ omicron ο pi π rho ρ sigma σ sigma1 ς tau τ upsilon υ phi φ chi χ psi ψ omega ω theta1 ϑ phi1 ϕ omega1 ϖ Upsilon1 ϒ epsilon1 ϵ';
  const a = greek.split(' '); for (let i = 0; i < a.length; i += 2) g[a[i]] = a[i + 1];
  for (const [n, d] of Object.entries({zero: 0, one: 1, two: 2, three: 3, four: 4, five: 5, six: 6, seven: 7, eight: 8, nine: 9})) g[n] = String(d);
  const acc = {acute: '́', grave: '̀', circumflex: '̂', dieresis: '̈', tilde: '̃', ring: '̊', cedilla: '̧', caron: '̌', macron: '̄', breve: '̆', dotaccent: '̇', ogonek: '̨', hungarumlaut: '̋'};
  return {g, acc};
})();
function glyphUni(name){
  if (!name) return '';
  if (GLYPHS.g[name] !== undefined) return GLYPHS.g[name];
  if (/^[A-Za-z]$/.test(name)) return name;
  let m = /^uni([0-9A-Fa-f]{4,})$/.exec(name);
  if (m && m[1].length % 4 === 0){ let s = ''; for (let i = 0; i < m[1].length; i += 4) s += String.fromCharCode(parseInt(m[1].slice(i, i + 4), 16)); return s; }
  m = /^u([0-9A-Fa-f]{4,6})$/.exec(name); if (m) return String.fromCodePoint(parseInt(m[1], 16));
  const base = name.replace(/\.(sc|alt|smallcaps|ts1|oldstyle|lf|osf|tf|swash|\w+)$/, '').replace(/_/g, '');
  if (base !== name) return glyphUni(base);
  for (const [k, v] of Object.entries(GLYPHS.acc)) if (name.length > k.length && name.endsWith(k) && /^[A-Za-z]$/.test(name.slice(0, -k.length))) return (name.slice(0, -k.length) + v).normalize('NFC');
  return null;
}
const STD_HI = {0x60: 'quoteleft', 0x27: 'quoteright', 0xA1: 'exclamdown', 0xA2: 'cent', 0xA3: 'sterling', 0xA4: 'fraction', 0xA5: 'yen', 0xA6: 'florin', 0xA7: 'section', 0xA8: 'currency', 0xA9: 'quotesingle', 0xAA: 'quotedblleft', 0xAB: 'guillemotleft', 0xAC: 'guilsinglleft', 0xAD: 'guilsinglright', 0xAE: 'fi', 0xAF: 'fl', 0xB1: 'endash', 0xB2: 'dagger', 0xB3: 'daggerdbl', 0xB4: 'periodcentered', 0xB6: 'paragraph', 0xB7: 'bullet', 0xB8: 'quotesinglbase', 0xB9: 'quotedblbase', 0xBA: 'quotedblright', 0xBB: 'guillemotright', 0xBC: 'ellipsis', 0xBD: 'perthousand', 0xBF: 'questiondown', 0xC1: 'grave', 0xC2: 'acute', 0xC3: 'circumflex', 0xC4: 'tilde', 0xC5: 'macron', 0xC6: 'breve', 0xC7: 'dotaccent', 0xC8: 'dieresis', 0xCA: 'ring', 0xCB: 'cedilla', 0xCD: 'hungarumlaut', 0xCE: 'ogonek', 0xCF: 'caron', 0xD0: 'emdash', 0xE1: 'AE', 0xE3: 'ordfeminine', 0xE8: 'Lslash', 0xE9: 'Oslash', 0xEA: 'OE', 0xEB: 'ordmasculine', 0xF1: 'ae', 0xF5: 'dotlessi', 0xF8: 'lslash', 0xF9: 'oslash', 0xFA: 'oe', 0xFB: 'germandbls'};
let decW, decM;
function baseEncoding(name, code){
  if (name === 'WinAnsiEncoding' || name === 'PDFDocEncoding'){
    if (code < 128) return code === 39 ? "'" : code === 96 ? '`' : String.fromCharCode(code);
    try { decW ||= new TextDecoder('windows-1252'); return decW.decode(new Uint8Array([code])); } catch { return String.fromCharCode(code); }
  }
  if (name === 'MacRomanEncoding'){
    if (code < 128) return String.fromCharCode(code);
    try { decM ||= new TextDecoder('macintosh'); return decM.decode(new Uint8Array([code])); } catch { return String.fromCharCode(code); }
  }
  if (name === 'Symbol') return SYMBOL[code] ?? (code >= 32 && code < 127 ? String.fromCharCode(code) : '');
  // StandardEncoding
  if (STD_HI[code]) return glyphUni(STD_HI[code]);
  return code >= 32 && code < 127 ? String.fromCharCode(code) : '';
}
const SYMBOL = (() => {
  const s = {}, lo = 'αβχδεφγηιϕκλμνοπθρστυϖωξψζ', up = 'ΑΒΧΔΕΦΓΗΙϑΚΛΜΝΟΠΘΡΣΤΥςΩΞΨΖ';
  for (let i = 0; i < 26; i++){ s[0x61 + i] = lo[i]; s[0x41 + i] = up[i]; }
  Object.assign(s, {0x2D: '−', 0x2A: '∗', 0x27: '∋', 0x22: '∀', 0x24: '∃', 0x40: '≅', 0x5E: '⊥', 0x7E: '∼', 0xA1: 'ϒ', 0xA2: '′', 0xA3: '≤', 0xA4: '⁄', 0xA5: '∞', 0xA6: 'ƒ',
    0xAB: '↔', 0xAC: '←', 0xAD: '↑', 0xAE: '→', 0xAF: '↓', 0xB0: '°', 0xB1: '±', 0xB2: '″', 0xB3: '≥', 0xB4: '×', 0xB5: '∝', 0xB6: '∂', 0xB7: '•', 0xB8: '÷',
    0xB9: '≠', 0xBA: '≡', 0xBB: '≈', 0xBC: '…', 0xC0: 'ℵ', 0xC4: '⊗', 0xC5: '⊕', 0xC6: '∅', 0xC7: '∩', 0xC8: '∪', 0xCC: '⊂', 0xCD: '⊆', 0xCE: '∈', 0xD0: '∠',
    0xD1: '∇', 0xD5: '∏', 0xD6: '√', 0xD7: '⋅', 0xDB: '⇔', 0xDE: '⇒', 0xE5: '∑', 0xF2: '∫'});
  return s;
})();
/** ToUnicode などの CMap を読む */
function parseCMap(u8){
  const s = latin1(u8), map = new Map(), spaces = [];
  const hexb = h => { const b = []; for (let i = 0; i + 1 < h.length; i += 2) b.push(parseInt(h.substr(i, 2), 16)); return b; };
  const utf16 = h => { const b = hexb(h); let out = ''; for (let i = 0; i + 1 < b.length; i += 2) out += String.fromCharCode((b[i] << 8) | b[i + 1]); if (b.length % 2) out += String.fromCharCode(b[b.length - 1]); return out; };
  const codeOf = h => ({c: parseInt(h || '0', 16), n: Math.max(1, Math.ceil(h.length / 2))});
  let m;
  const csr = /begincodespacerange([\s\S]*?)endcodespacerange/g;
  while ((m = csr.exec(s))){ const r = /<([0-9a-fA-F]*)>\s*<([0-9a-fA-F]*)>/g; let x; while ((x = r.exec(m[1]))) spaces.push({lo: parseInt(x[1], 16), hi: parseInt(x[2], 16), n: x[1].length / 2}); }
  const bfc = /beginbfchar([\s\S]*?)endbfchar/g;
  while ((m = bfc.exec(s))){ const r = /<([0-9a-fA-F]*)>\s*<([0-9a-fA-F]*)>/g; let x; while ((x = r.exec(m[1]))){ const c = codeOf(x[1]); map.set(c.n * 0x1000000 + c.c, utf16(x[2])); } }
  const bfr = /beginbfrange([\s\S]*?)endbfrange/g;
  while ((m = bfr.exec(s))){
    const r = /<([0-9a-fA-F]*)>\s*<([0-9a-fA-F]*)>\s*(<[0-9a-fA-F]*>|\[[^\]]*\])/g; let x;
    while ((x = r.exec(m[1]))){
      const a = codeOf(x[1]), b = parseInt(x[2], 16), n = a.n;
      if (b - a.c > 65536) continue;
      if (x[3][0] === '['){ const items = x[3].match(/<([0-9a-fA-F]*)>/g) || []; items.forEach((it, i) => map.set(n * 0x1000000 + a.c + i, utf16(it.slice(1, -1)))); }
      else {
        const h = x[3].slice(1, -1), base = utf16(h);
        for (let c = a.c; c <= b; c++){
          const d = c - a.c;
          map.set(n * 0x1000000 + c, base.slice(0, -1) + String.fromCharCode(base.charCodeAt(base.length - 1) + d));
        }
      }
    }
  }
  // CID の CMap（エンコーディング用）
  const cids = new Map();
  const cr = /begincidrange([\s\S]*?)endcidrange/g;
  while ((m = cr.exec(s))){ const r = /<([0-9a-fA-F]*)>\s*<([0-9a-fA-F]*)>\s*(\d+)/g; let x; while ((x = r.exec(m[1]))) cids.set(x[1].length / 2 + ':' + parseInt(x[1], 16), {hi: parseInt(x[2], 16), cid: +x[3]}); }
  const cc = /begincidchar([\s\S]*?)endcidchar/g;
  while ((m = cc.exec(s))){ const r = /<([0-9a-fA-F]*)>\s*(\d+)/g; let x; while ((x = r.exec(m[1]))) cids.set(x[1].length / 2 + ':' + parseInt(x[1], 16), {hi: parseInt(x[1], 16), cid: +x[2]}); }
  return {map, spaces, cids};
}
// 標準 14 フォントの幅（ASCII 32〜126）
const W_HELV = [278,278,355,556,556,889,667,191,333,333,389,584,278,333,278,278,556,556,556,556,556,556,556,556,556,556,278,278,584,584,584,556,1015,667,667,722,722,667,611,778,722,278,500,667,556,833,722,778,667,778,722,667,611,722,667,944,667,667,611,278,278,278,469,556,333,556,556,500,556,556,278,556,556,222,222,500,222,833,556,556,556,556,333,500,278,556,500,722,500,500,500,334,260,334,584];
const W_TIMES = [250,333,408,500,500,833,778,180,333,333,500,564,250,333,250,278,500,500,500,500,500,500,500,500,500,500,278,278,564,564,564,444,921,722,667,667,722,611,556,722,722,333,389,722,611,889,722,722,556,722,667,556,611,722,722,944,722,722,611,333,278,333,469,500,333,444,500,444,500,444,333,500,500,278,278,500,278,778,500,500,500,500,333,389,278,500,500,722,500,500,444,480,200,480,541];
class Font {
  constructor(doc, dict, key){
    this.doc = doc; this.dict = dict; this.key = key;
    const sub = doc.get(dict, 'Subtype')?.n || 'Type1';
    this.type0 = sub === 'Type0'; this.type3 = sub === 'Type3';
    this.base = (doc.get(dict, 'BaseFont')?.n || '').replace(/^[A-Z]{6}\+/, '');
    const lname = this.base.toLowerCase();
    this.bold = /bold|black|heavy|semibold|demi|-bd|medi/.test(lname);
    this.italic = /italic|oblique|-it\b|ital/.test(lname);
    this.math = /^(pazomath|eur[mb]|cmmi|cmsy|cmex|cmbsy|cmmib|lmmi|lmsy|lmex|msam|msbm|eufm|eusm|rsfs|esint|wasy|txmi|txsy|txex|pxmi|pxsy|pxex|ntxmi|ntxsy|ntxexx?|zxmi|rtxmi|mtmi|mtsy|mtex|mt-extra|euler|mathematicalpi|universalmath|symbol)/i.test(this.base) || /(cambria|stix|stixtwo|latinmodern|asana|xits|lm|tex[a-z]*)-?math/i.test(this.base) || /^(cmmi|cmsy|cmex)/.test(lname);
    this.symbolic = lname.startsWith('symbol');
    this.fm = this.type3 ? (doc.get(dict, 'FontMatrix') || [0.001, 0, 0, 0.001, 0, 0]).map(v => num(doc.resolve(v))) : null;
    this.uni = new Map();
    const tu = doc.get(dict, 'ToUnicode');
    if (tu instanceof Stream){ try { const cm = parseCMap(doc.decode(tu)); this.tu = cm.map; this.tuSpaces = cm.spaces; } catch {} }
    if (this.type0){
      const enc = doc.get(dict, 'Encoding');
      this.codeLen = 2; this.encName = enc instanceof Name ? enc.n : '';
      if (enc instanceof Stream){ try { const cm = parseCMap(doc.decode(enc)); if (cm.spaces.length) this.spaces = cm.spaces; this.cidMap = cm.cids; } catch {} }
      if (this.encName && /UCS2|UTF16/.test(this.encName)) this.uniEnc = true;
      const df = doc.resolve((doc.get(dict, 'DescendantFonts') || [])[0]);
      this.dw = num(doc.get(df, 'DW'), 1000);
      this.w = new Map();
      const W = doc.get(df, 'W');
      if (Array.isArray(W)){
        for (let i = 0; i < W.length;){
          const a = num(doc.resolve(W[i])), b = doc.resolve(W[i + 1]);
          if (Array.isArray(b)){ b.forEach((v, k) => this.w.set(a + k, num(doc.resolve(v)))); i += 2; }
          else { const wv = num(doc.resolve(W[i + 2])); for (let c = a; c <= num(b) && c - a < 70000; c++) this.w.set(c, wv); i += 3; }
        }
      }
      const fdesc = doc.get(df, 'FontDescriptor');
      this.flags = num(doc.get(fdesc, 'Flags'));
      const ascent = num(doc.get(fdesc, 'Ascent'), 800); this.ascent = ascent;
    } else {
      this.codeLen = 1;
      const fc = num(doc.get(dict, 'FirstChar')), ws = doc.get(dict, 'Widths');
      const fdesc = doc.get(dict, 'FontDescriptor');
      this.flags = num(doc.get(fdesc, 'Flags'));
      this.ascent = num(doc.get(fdesc, 'Ascent'), 750);
      this.missing = num(doc.get(fdesc, 'MissingWidth'), 0);
      this.widths = new Map();
      if (Array.isArray(ws)) ws.forEach((v, i) => this.widths.set(fc + i, num(doc.resolve(v))));
      else {
        const t = /courier/i.test(this.base) ? null : /helvetica|arial/i.test(this.base) ? W_HELV : W_TIMES;
        for (let c = 32; c < 127; c++) this.widths.set(c, t ? t[c - 32] : 600);
      }
      // 文字の対応
      let enc = doc.get(dict, 'Encoding'), baseName = '', diffs = null;
      if (enc instanceof Name) baseName = enc.n;
      else if (enc instanceof Dict){ baseName = doc.get(enc, 'BaseEncoding')?.n || ''; diffs = doc.get(enc, 'Differences'); }
      const symbolicFlag = (this.flags & 4) && !(this.flags & 32);
      if (!baseName){
        if (this.symbolic) baseName = 'Symbol';
        else if (!this.type3 && !symbolicFlag && /TrueType/.test(sub)) baseName = 'WinAnsiEncoding';
        else baseName = 'StandardEncoding';
      }
      this.names = new Map();
      if (!enc && fdesc){ // 埋め込み Type1 の中の符号化
        const ff = doc.get(fdesc, 'FontFile');
        if (ff instanceof Stream){
          try {
            const d = doc.decode(ff), l1 = num(doc.get(ff, 'Length1'), d.length);
            const t = latin1(d, 0, Math.min(d.length, l1 || d.length));
            const r = /dup\s+(\d+)\s*\/([^\s/]+)\s+put/g; let x;
            while ((x = r.exec(t))) this.names.set(+x[1], x[2]);
          } catch {}
        }
      }
      if (Array.isArray(diffs)){
        let c = 0;
        for (const it of diffs){ const v = doc.resolve(it); if (typeof v === 'number') c = v; else if (v instanceof Name) this.names.set(c++, v.n); }
      }
      this.baseName = baseName;
    }
  }
  /** バイト列を文字コードに分ける */
  codes(b){
    const out = [];
    if (!this.type0){ for (let i = 0; i < b.length; i++) out.push({c: b[i], n: 1, single: b[i] === 32}); return out; }
    const sp = this.spaces || this.tuSpaces;
    for (let i = 0; i < b.length;){
      let n = this.codeLen;
      if (sp && sp.length){
        n = 0;
        for (let k = 1; k <= 4 && i + k <= b.length && !n; k++){
          let v = 0; for (let j = 0; j < k; j++) v = v * 256 + b[i + j];
          if (sp.some(r => r.n === k && v >= r.lo && v <= r.hi)) n = k;
        }
        if (!n) n = Math.min(2, b.length - i);
      }
      let v = 0; for (let j = 0; j < n && i + j < b.length; j++) v = v * 256 + b[i + j];
      out.push({c: v, n, single: n === 1 && v === 32});
      i += n;
    }
    return out;
  }
  cid(c, n){
    if (!this.cidMap) return c;
    for (let k = 0; k < 1; k++){
      const e = this.cidMap.get(n + ':' + c); if (e) return e.cid;
    }
    for (const [key, e] of this.cidMap){ const [ln, lo] = key.split(':').map(Number); if (ln === n && c >= lo && c <= e.hi) return e.cid + (c - lo); }
    return c;
  }
  unicode(c, n){
    const k = n * 0x1000000 + c;
    if (this.uni.has(k)) return this.uni.get(k);
    let u = this.tu?.get(k);
    if (u === undefined && this.tu && n === 1) u = this.tu.get(0x2000000 + c);
    if (u === undefined){
      if (this.type0) u = this.uniEnc ? String.fromCharCode(c) : '';
      else {
        const name = this.names.get(c);
        u = name ? glyphUni(name) : null;
        if (u === null || u === undefined) u = baseEncoding(this.baseName, c);
        if (!u && name && /^(g|G|cid|c|a|index|glyph)\d+$/.test(name) && c >= 32 && c < 127) u = String.fromCharCode(c);
      }
    }
    u = (u || '').replace(/\u0000/g, '');
    this.uni.set(k, u);
    return u;
  }
  /** 字送り（文字空間の単位。1000 で 1 em） */
  width(c, n){
    if (this.type0){ const cid = this.cid(c, n); return this.w.has(cid) ? this.w.get(cid) : this.dw; }
    if (this.widths.has(c)) return this.widths.get(c);
    return this.missing || (this.type3 ? 0 : 500);
  }
}

/* ===================== ページの中身を解釈する ===================== */
const mul = (a, b) => [a[0] * b[0] + a[1] * b[2], a[0] * b[1] + a[1] * b[3], a[2] * b[0] + a[3] * b[2], a[2] * b[1] + a[3] * b[3], a[4] * b[0] + a[5] * b[2] + b[4], a[4] * b[1] + a[5] * b[3] + b[5]];
const apply = (m, x, y) => [m[0] * x + m[2] * y + m[4], m[1] * x + m[3] * y + m[5]];
/** 内容ストリームを「演算子と、その前の引数」の並びにする（バイト位置つき） */
function tokenizeContent(u8){
  const lx = new Lexer(u8), ops = [];
  let args = [], start = -1;
  for (;;){
    lx.skip();
    const p0 = lx.p;
    if (start < 0) start = p0;
    const t = lx.next();
    if (t === undefined) break;
    if (t instanceof Op){
      if (t.c === 'BI'){ // インライン画像
        const dict = new Dict();
        for (;;){ const k = lx.next(); if (k === undefined || (k instanceof Op && k.c === 'ID')) break; if (k instanceof Name) dict.set(k.n, parseObj(lx)); }
        let p = lx.p + 1;
        const u = u8;
        while (p < u.length - 2 && !(WS[u[p - 1]] && u[p] === 69 && u[p + 1] === 73 && (p + 2 >= u.length || WS[u[p + 2]] || DELIM[u[p + 2]]))) p++;
        lx.p = Math.min(u.length, p + 2);
        ops.push({op: 'BI', args: [dict], s: start, e: lx.p}); args = []; start = -1; continue;
      }
      ops.push({op: t.c, args, s: start, e: lx.p}); args = []; start = -1;
    } else if (t === '[' || t === '<<'){ args.push(parseObj(lx, t)); }
    else if (t === ']' || t === '>>' || t === '{' || t === '}'){ /* ゴミ */ }
    else args.push(t);
  }
  return ops;
}
/**
 * ページ（またはフォーム）の中身を解釈する
 * 戻り値: {glyphs, images, paths, streams}
 *   glyph: {u, x, y, w, h, ang, font, sid, oi, ci, inv}  x,y は字の左下（ページ座標）、w は字送り、h は文字の大きさ
 */
function interpretPage(doc, page, opts = {}){
  const res0 = doc.resolve(page.inherit.Resources);
  const box = (doc.resolve(page.inherit.CropBox) || doc.resolve(page.inherit.MediaBox) || [0, 0, 612, 792]).map(v => num(doc.resolve(v)));
  const out = {glyphs: [], images: [], paths: [], streams: [], box, rotate: num(doc.resolve(page.inherit.Rotate)) % 360};
  // ページの内容（複数のストリームはつなげる）
  let contents = doc.get(page.dict, 'Contents');
  if (!Array.isArray(contents)) contents = contents ? [page.dict.get('Contents')] : [];
  const parts = [];
  for (const c of contents){ const s = doc.resolve(c); if (s instanceof Stream){ parts.push(doc.decode(s)); parts.push(new Uint8Array([10])); } }
  const pageData = concat(parts);
  const fontCache = opts.fontCache || new Map();
  const getFont = (res, name) => {
    const fonts = doc.get(res, 'Font');
    const ref = fonts instanceof Dict ? fonts.get(name) : undefined;
    const fd = doc.resolve(ref);
    if (!(fd instanceof Dict)) return null;
    const key = ref instanceof Ref ? 'r' + ref.num : 'd' + name + Math.random();
    if (!fontCache.has(key)){ try { const f = new Font(doc, fd, key); f.ref = ref; fontCache.set(key, f); } catch { fontCache.set(key, null); } }
    return fontCache.get(key);
  };
  const inter = (a, b) => !a ? b : !b ? a : [Math.max(a[0], b[0]), Math.max(a[1], b[1]), Math.min(a[2], b[2]), Math.min(a[3], b[3])];
  const run = (data, res, ctm0, sid, depth, clip0) => {
    const ops = tokenizeContent(data);
    out.streams.push({sid, data, ops, res});
    const si = out.streams.length - 1;
    let gs = {ctm: ctm0, font: null, size: 0, tc: 0, tw: 0, th: 1, tl: 0, rise: 0, tr: 0, fill: [0, 0, 0], clip: clip0};
    let pendClip = null;
    const hidden = (x, y) => { const c = gs.clip; return c && (x < c[0] - 1 || x > c[2] + 1 || y < c[1] - 1 || y > c[3] + 1); };
    const stack = [];
    let tm = [1, 0, 0, 1, 0, 0], tlm = tm;
    let path = [], pathPts = 0;
    const addPt = (x, y) => { const p = apply(gs.ctm, x, y); path.push(p); pathPts++; };
    const paint = (kind) => {
      if (pendClip !== null && path.length){ let a = Infinity, b = Infinity, c = -Infinity, d = -Infinity; for (const [x, y] of path){ a = Math.min(a, x); b = Math.min(b, y); c = Math.max(c, x); d = Math.max(d, y); } gs.clip = inter(gs.clip, [a, b, c, d]); }
      pendClip = null;
      if (path.length && kind !== 'n'){
        let x0 = Infinity, y0 = Infinity, x1 = -Infinity, y1 = -Infinity;
        for (const [x, y] of path){ x0 = Math.min(x0, x); y0 = Math.min(y0, y); x1 = Math.max(x1, x); y1 = Math.max(y1, y); }
        out.paths.push({x0, y0, x1, y1, n: pathPts, kind, sid: si});
      }
      path = []; pathPts = 0;
    };
    const show = (str, opIndex, ciBase) => {
      const f = gs.font;
      if (!f) return 0;
      let ci = ciBase;
      for (const {c, n, single} of f.codes(str.b)){
        const w0 = f.width(c, n);
        const u = f.unicode(c, n);
        let trm = mul([gs.size * gs.th, 0, 0, gs.size, 0, gs.rise], mul(tm, gs.ctm));
        let adv;
        if (f.type3){
          const fm = f.fm;
          const g = mul(fm, trm);
          const [x, y] = apply(trm, 0, 0);
          const hgt = Math.hypot(g[2], g[3]) * 1000 * 0.001 / Math.abs(fm[3] || 0.001) * Math.abs(fm[3] || 0.001);
          adv = (w0 * fm[0] * gs.size + gs.tc + (single ? gs.tw : 0)) * gs.th;
          const wu = Math.hypot(trm[0], trm[1]) * w0 * fm[0];
          out.glyphs.push({u, x, y, w: wu, h: Math.hypot(trm[2], trm[3]) || hgt, ang: Math.atan2(trm[1], trm[0]), font: f, sid: si, oi: opIndex, ci: ci++, inv: gs.tr === 3 || gs.tr === 7 || hidden(x, y), code: c, cn: n});
        } else {
          const [x, y] = apply(trm, 0, 0);
          const wu = Math.hypot(trm[0], trm[1]) * w0 / 1000;
          out.glyphs.push({u, x, y, w: wu, h: Math.hypot(trm[2], trm[3]), ang: Math.atan2(trm[1], trm[0]), font: f, sid: si, oi: opIndex, ci: ci++, inv: gs.tr === 3 || gs.tr === 7 || hidden(x, y), code: c, cn: n});
          adv = (w0 / 1000 * gs.size + gs.tc + (single ? gs.tw : 0)) * gs.th;
        }
        const gl = out.glyphs[out.glyphs.length - 1];
        gl.tj = gs.size * gs.th ? adv * 1000 / (gs.size * gs.th) : 0;
        gl.bytes = n === 1 ? [c] : n === 2 ? [c >> 8, c & 255] : Array.from({length: n}, (_, k) => (c >>> (8 * (n - 1 - k))) & 255);
        gl.fill = gs.fill;
        tm = mul([1, 0, 0, 1, adv, 0], tm);
      }
      return ci - ciBase;
    };
    for (let i = 0; i < ops.length; i++){
      const {op, args: a} = ops[i];
      const n = k => num(a[k]);
      switch (op){
        case 'q': stack.push({...gs}); break;
        case 'Q': if (stack.length) gs = stack.pop(); break;
        case 'cm': gs.ctm = mul([n(0), n(1), n(2), n(3), n(4), n(5)], gs.ctm); break;
        case 'BT': tm = tlm = [1, 0, 0, 1, 0, 0]; break;
        case 'ET': break;
        case 'Tf': gs.font = a[0] instanceof Name ? getFont(res, a[0].n) : null; gs.size = n(1); break;
        case 'Tc': gs.tc = n(0); break;
        case 'Tw': gs.tw = n(0); break;
        case 'Tz': gs.th = n(0) / 100; break;
        case 'TL': gs.tl = n(0); break;
        case 'Ts': gs.rise = n(0); break;
        case 'Tr': gs.tr = n(0); break;
        case 'Td': tlm = mul([1, 0, 0, 1, n(0), n(1)], tlm); tm = tlm; break;
        case 'TD': gs.tl = -n(1); tlm = mul([1, 0, 0, 1, n(0), n(1)], tlm); tm = tlm; break;
        case 'Tm': tlm = tm = [n(0), n(1), n(2), n(3), n(4), n(5)]; break;
        case 'T*': tlm = mul([1, 0, 0, 1, 0, -gs.tl], tlm); tm = tlm; break;
        case 'Tj': if (a[0] instanceof Str) show(a[0], i, 0); break;
        case "'": tlm = mul([1, 0, 0, 1, 0, -gs.tl], tlm); tm = tlm; if (a[0] instanceof Str) show(a[0], i, 0); break;
        case '"': gs.tw = n(0); gs.tc = n(1); tlm = mul([1, 0, 0, 1, 0, -gs.tl], tlm); tm = tlm; if (a[2] instanceof Str) show(a[2], i, 0); break;
        case 'TJ': {
          let ci = 0;
          for (const it of (Array.isArray(a[0]) ? a[0] : [])){
            if (it instanceof Str) ci += show(it, i, ci);
            else if (typeof it === 'number') tm = mul([1, 0, 0, 1, -it / 1000 * gs.size * gs.th, 0], tm);
          }
          break;
        }
        case 'gs': {
          const eg = doc.get(doc.get(res, 'ExtGState'), a[0]?.n);
          const fnt = doc.get(eg, 'Font');
          if (Array.isArray(fnt)){ const fr = fnt[0]; const fd = doc.resolve(fr); if (fd instanceof Dict){ const key = fr instanceof Ref ? 'r' + fr.num : 'g' + i; if (!fontCache.has(key)){ const f = new Font(doc, fd, key); f.ref = fr; fontCache.set(key, f); } gs.font = fontCache.get(key); gs.size = num(fnt[1]); } }
          break;
        }
        case 'm': case 'l': addPt(n(0), n(1)); break;
        case 'c': addPt(n(0), n(1)); addPt(n(2), n(3)); addPt(n(4), n(5)); break;
        case 'v': case 'y': addPt(n(0), n(1)); addPt(n(2), n(3)); break;
        case 're': addPt(n(0), n(1)); addPt(n(0) + n(2), n(1) + n(3)); addPt(n(0), n(1) + n(3)); addPt(n(0) + n(2), n(1)); break;
        case 'h': break;
        case 'S': case 's': paint('S'); break;
        case 'f': case 'F': case 'f*': paint('f'); break;
        case 'B': case 'B*': case 'b': case 'b*': paint('B'); break;
        case 'n': paint('n'); break;
        case 'W': case 'W*': pendClip = true; break;
        case 'rg': gs.fill = [n(0), n(1), n(2)]; break;
        case 'g': gs.fill = [n(0), n(0), n(0)]; break;
        case 'BI': {
          const d = a[0];
          const [x0, y0] = apply(gs.ctm, 0, 0), [x1, y1] = apply(gs.ctm, 1, 1), [x2, y2] = apply(gs.ctm, 1, 0), [x3, y3] = apply(gs.ctm, 0, 1);
          out.images.push({inline: true, x0: Math.min(x0, x1, x2, x3), y0: Math.min(y0, y1, y2, y3), x1: Math.max(x0, x1, x2, x3), y1: Math.max(y0, y1, y2, y3), pw: num(d.get('W') ?? d.get('Width')), ph: num(d.get('H') ?? d.get('Height')), sid: si, oi: i});
          break;
        }
        case 'Do': {
          const xo = doc.get(res, 'XObject');
          const ref = xo instanceof Dict ? xo.get(a[0]?.n) : undefined;
          const x = doc.resolve(ref);
          if (!(x instanceof Stream)) break;
          const st = doc.get(x, 'Subtype')?.n;
          if (st === 'Image'){
            const pts = [[0, 0], [1, 1], [1, 0], [0, 1]].map(([u, v]) => apply(gs.ctm, u, v));
            out.images.push({ref: ref instanceof Ref ? ref.num : null, x0: Math.min(...pts.map(p => p[0])), y0: Math.min(...pts.map(p => p[1])), x1: Math.max(...pts.map(p => p[0])), y1: Math.max(...pts.map(p => p[1])),
              pw: num(doc.get(x, 'Width')), ph: num(doc.get(x, 'Height')), sid: si, oi: i, name: a[0].n,
              // まっすぐ（回転・裏返しなし）に置かれているか。図の中の字の位置合わせはこのときだけ
              up: Math.abs(gs.ctm[1]) < 1e-6 * Math.abs(gs.ctm[0]) + 1e-9 && Math.abs(gs.ctm[2]) < 1e-6 * Math.abs(gs.ctm[3]) + 1e-9 && gs.ctm[0] > 0 && gs.ctm[3] > 0});
          } else if (st === 'Form' && depth < 8){
            const fm = (doc.get(x, 'Matrix') || [1, 0, 0, 1, 0, 0]).map(v => num(doc.resolve(v)));
            const fres = doc.get(x, 'Resources') || res;
            const before = out.glyphs.length;
            const bb = (doc.get(x, 'BBox') || []).map(v => num(doc.resolve(v)));
            let fclip = gs.clip;
            if (bb.length === 4){ const m2 = mul(fm, gs.ctm); const pts = [[bb[0], bb[1]], [bb[2], bb[3]], [bb[0], bb[3]], [bb[2], bb[1]]].map(([u, v]) => apply(m2, u, v)); fclip = inter(fclip, [Math.min(...pts.map(p => p[0])), Math.min(...pts.map(p => p[1])), Math.max(...pts.map(p => p[0])), Math.max(...pts.map(p => p[1]))]); }
            run(doc.decode(x), fres, mul(fm, gs.ctm), ref instanceof Ref ? ref.num : null, depth + 1, fclip);
            out.forms = (out.forms || 0) + 1;
            void before;
          }
          break;
        }
      }
    }
  };
  run(pageData, res0, [1, 0, 0, 1, 0, 0], 'page', 0, box);
  return out;
}
/* ===================== 行・段落にまとめる ===================== */
const ALNUM = /[A-Za-z]/;
/** 1 ページの字を行に、行を段落（ブロック）にまとめる */
function layoutPage(r){
  const G = r.glyphs.filter(g => !g.inv && g.h > 0.5 && g.u !== '' && Math.abs(g.ang) < 0.05);
  const rotated = r.glyphs.filter(g => !g.inv && Math.abs(g.ang) >= 0.05);
  // 1) 並び順のまま、続いている字を「かけら」にする
  const frags = [];
  let cur = null;
  for (const g of G){
    const size = g.h;
    if (cur){
      const dy = g.y - cur.y, gap = g.x - cur.x1;
      const same = Math.abs(dy) < Math.max(size, cur.size) * 0.35 || (Math.abs(dy) < Math.max(size, cur.size) * 0.7 && Math.abs(size - cur.size) > 0.15 * cur.size);
      if (same && gap > -cur.size * 0.5 && gap < Math.max(cur.size, size) * 1.6){
        if (gap > Math.min(cur.size, size) * 0.11 && !/\s$/.test(cur.lastU) && g.u !== ' ') cur.gl.push({u: ' ', sp: true, x: cur.x1, y: g.y, w: gap, h: size, font: g.font});
        cur.gl.push(g); cur.x1 = Math.max(cur.x1, g.x + g.w); cur.lastU = g.u;
        if (Math.abs(size - cur.size) < 0.15 * cur.size || size > cur.size){ /* 本体の大きさ */ }
        continue;
      }
    }
    cur = {gl: [g], x0: g.x, x1: g.x + g.w, y: g.y, size, lastU: g.u};
    frags.push(cur);
  }
  // 段の切れ目（多くの行で同じ位置にある広いすき間）でかけらを切る
  const gaps = [];
  for (const f of frags) for (let i = 1; i < f.gl.length; i++){
    const a = f.gl[i - 1], b = f.gl[i];
    if (a.sp || b.sp) continue;
    if (b.x - (a.x + a.w) > f.size * 0.45) gaps.push({x0: a.x + a.w, x1: b.x, y: b.y, f, i});
  }
  const cut = new Map();
  for (const g of gaps){
    const mid = (g.x0 + g.x1) / 2;
    let n = 0; for (const h of gaps) if (h !== g && h.f !== g.f && h.x0 <= mid && h.x1 >= mid) n++;
    if (n >= 3 || g.x1 - g.x0 > g.f.size * 1.6){ if (!cut.has(g.f)) cut.set(g.f, []); cut.get(g.f).push(g.i); }
  }
  for (const [f, idx] of cut){
    const at = frags.indexOf(f), pieces = [];
    let st = 0;
    for (const i of [...idx, f.gl.length]){
      const gl = f.gl.slice(st, i);
      while (gl.length && gl[gl.length - 1].sp) gl.pop();
      while (gl.length && gl[0].sp) gl.shift();
      if (gl.length) pieces.push({gl, x0: gl[0].x, x1: Math.max(...gl.map(g => g.x + g.w)), y: gl[0].y, size: f.size, gutter: true});
      st = i;
    }
    frags.splice(at, 1, ...pieces);
  }
  frags.gutters = gaps.filter(g => cut.get(g.f)?.includes(g.i));
  // 行の基準: 最も多い大きさの字の y
  for (const f of frags){
    const cnt = new Map();
    for (const g of f.gl) if (!g.sp && g.u.trim()){ const k = Math.round(g.h * 4) / 4; cnt.set(k, (cnt.get(k) || 0) + 1); }
    let best = f.size, bn = 0; for (const [k, v] of cnt) if (v > bn){ bn = v; best = k; }
    f.size = best;
    const main = f.gl.filter(g => !g.sp && Math.abs(g.h - best) < best * 0.12);
    f.y = main.length ? median(main.map(g => g.y)) : f.gl[0].y;
    f.text = f.gl.map(g => g.u).join('');
  }
  // 2) 同じ高さで近いかけらをつなげて行にする
  const sorted = frags.filter(f => f.text.trim()).sort((a, b) => b.y - a.y || a.x0 - b.x0);
  const lines = [];
  for (const f of sorted){
    let hit = null;
    for (let i = lines.length - 1; i >= 0 && i >= lines.length - 8; i--){
      const L = lines[i];
      if (Math.abs(L.y - f.y) < Math.min(L.size, f.size) * 0.3 && Math.abs(L.size - f.size) < 0.3 * L.size){
        const gap = f.x0 - L.x1;
        const gut = frags.gutters.some(u => u.x0 < f.x0 + 1 && u.x1 > L.x1 - 1 && Math.abs(u.y - f.y) < f.size * 3);
        if (!gut && gap > -L.size && gap < L.size * 0.9 && !L.gl.some(g => g.x > f.x0 + 0.5 && g.x < f.x1 - 0.5)){ hit = L; break; }
      }
    }
    if (hit){
      if (f.x0 - hit.x1 > hit.size * 0.11 && !/\s$/.test(hit.text)) hit.gl.push({u: ' ', sp: true, x: hit.x1, y: f.y, w: f.x0 - hit.x1, h: f.size, font: f.gl[0].font});
      hit.gl.push(...f.gl); hit.x1 = Math.max(hit.x1, f.x1); hit.text = hit.gl.map(g => g.u).join('');
    } else lines.push({gl: [...f.gl], x0: f.x0, x1: f.x1, y: f.y, size: f.size, text: f.text});
  }
  for (const L of lines){
    L.text = L.text.replace(/\s+/g, ' ').trim();
    L.top = L.y + L.size * 0.8; L.bot = L.y - L.size * 0.25;
    const fonts = L.gl.filter(g => !g.sp && g.font);
    L.bold = fonts.length > 0 && fonts.filter(g => g.font.bold).length > fonts.length * 0.6;
    L.mathRatio = fonts.length ? fonts.filter(g => g.font.math).length / fonts.length : 0;
  }
  // 3) 行を段落にまとめる（上から、同じ段の、行間が普通のものをつなげる）
  const pw = r.box[2] - r.box[0];
  lines.sort((a, b) => b.y - a.y || a.x0 - b.x0);
  const blocks = [];
  for (const L of lines){
    let best = null;
    for (let i = blocks.length - 1; i >= 0 && i >= blocks.length - 12; i--){
      const B = blocks[i], last = B.lines[B.lines.length - 1];
      const dy = last.y - L.y;
      const sz = Math.max(last.size, L.size);
      if (dy <= 0.5 || dy > sz * 1.75) continue;
      if (Math.abs(last.size - L.size) > 0.18 * last.size) continue;
      const ov = Math.min(B.x1, L.x1) - Math.max(B.x0, L.x0);
      if (ov < Math.min(B.x1 - B.x0, L.x1 - L.x0) * 0.5) continue;
      if (Math.abs(L.x0 - B.x0) > sz * 2.5 && Math.abs(L.x1 - B.x1) > sz * 2.5 && Math.abs((L.x0 + L.x1) - (B.x0 + B.x1)) > sz * 2) continue;
      if (B.lines.length > 1){ const prev = B.lines[B.lines.length - 2].y - last.y; if (Math.abs(dy - prev) > sz * 0.4) continue; }
      if (B.lines.length === 1 && last.bold !== L.bold && last.text.length < 80) continue;
      best = B; break;
    }
    if (best){ best.lines.push(L); best.x0 = Math.min(best.x0, L.x0); best.x1 = Math.max(best.x1, L.x1); }
    else blocks.push({lines: [L], x0: L.x0, x1: L.x1});
  }
  // 段落の切れ目（字下げ・短い行の後）で分ける
  for (let bi = 0; bi < blocks.length; bi++){
    const B = blocks[bi], ls = B.lines;
    if (ls.length < 3) continue;
    const minX = Math.min(...ls.map(l => l.x0)), maxX = Math.max(...ls.map(l => l.x1)), sz = median(ls.map(l => l.size));
    const full = ls.filter(l => l.x1 > maxX - sz * 0.8).length;
    if (full < ls.length * 0.6) continue;
    for (let i = 1; i < ls.length; i++){
      const indent = ls[i].x0 - minX > sz * 0.7 && ls[i - 1].x0 - minX < sz * 0.4;
      const short = ls[i - 1].x1 < maxX - sz * 1.5;
      if (indent || short){
        const rest = ls.splice(i);
        const nb = {lines: rest, x0: Math.min(...rest.map(l => l.x0)), x1: Math.max(...rest.map(l => l.x1))};
        B.x0 = Math.min(...ls.map(l => l.x0)); B.x1 = Math.max(...ls.map(l => l.x1));
        blocks.splice(bi + 1, 0, nb);
        break;
      }
    }
  }
  for (const B of blocks){
    B.top = Math.max(...B.lines.map(l => l.top)); B.bot = Math.min(...B.lines.map(l => l.bot));
    B.size = median(B.lines.map(l => l.size));
    B.gl = B.lines.flatMap(l => l.gl);
    B.bold = B.lines.every(l => l.bold);
    // 流れる段落か、1 行ずつの並び（表・記号表など）か
    const w = B.x1 - B.x0, ls = B.lines.slice(0, -1);
    const sz = median(B.lines.map(l => l.size));
    const upper = B.lines.filter(l => /^[A-Z0-9(•·\-–]/.test(l.text)).length / B.lines.length; // 表・記号表は行が大文字で始まる
    B.flow = B.lines.length === 1 || (ls.filter(l => l.x1 - l.x0 > w * 0.82).length >= ls.length * 0.7 && w > sz * 16 && (upper < 0.6 || B.lines.length < 3));
    B.lead = B.lines.length > 1 ? (B.lines[0].y - B.lines[B.lines.length - 1].y) / (B.lines.length - 1) : B.size * 1.2;
  }
  // 回った字（グラフの縦軸の名前など）: 字の向きにそろえた座標で 1 行ずつにする
  const rblocks = [];
  const groups = new Map();
  for (const g of rotated){ if (!g.u || g.h <= 0.5) continue; const k = Math.round(g.ang / (Math.PI / 36)); if (!groups.has(k)) groups.set(k, []); groups.get(k).push(g); }
  for (const [k, gl] of groups){
    const a = k * Math.PI / 36, c = Math.cos(a), sn = Math.sin(a);
    let cur = null;
    const rl = [];
    for (const g of gl){
      const lx = g.x * c + g.y * sn, ly = -g.x * sn + g.y * c;
      const q = {...g, x: lx, y: ly, orig: g};
      if (cur && Math.abs(ly - cur.y) < g.h * 0.35 && lx - cur.x1 > -g.h * 0.5 && lx - cur.x1 < g.h * 1.2){
        if (lx - cur.x1 > g.h * 0.11 && g.u !== ' ' && !/\s$/.test(cur.gl[cur.gl.length - 1].u)) cur.gl.push({u: ' ', sp: true, x: cur.x1, y: ly, w: lx - cur.x1, h: g.h, font: g.font});
        cur.gl.push(q); cur.x1 = Math.max(cur.x1, lx + g.w); continue;
      }
      cur = {gl: [q], x0: lx, x1: lx + g.w, y: ly, size: g.h};
      rl.push(cur);
    }
    for (const L of rl){
      L.text = L.gl.map(g => g.u).join('').replace(/\s+/g, ' ').trim();
      if (!L.text) continue;
      L.top = L.y + L.size * 0.8; L.bot = L.y - L.size * 0.25; L.mathRatio = 0;
      L.bold = false;
      rblocks.push({lines: [L], x0: L.x0, x1: L.x1, top: L.top, bot: L.bot, size: L.size, gl: L.gl, flow: true, lead: L.size * 1.2, ang: a, text: L.text});
    }
  }
  return {blocks, lines, rotated, rblocks, pw};
}
function median(a){ if (!a.length) return 0; const s = [...a].sort((x, y) => x - y); return s[s.length >> 1]; }

/** 段組みを考えた読む順（段をまたぐ段落で区切り、その間は左の段 → 右の段） */
function readingOrder(P){
  const W = P.box[2] - P.box[0], mid = P.box[0] + W / 2;
  const span = B => B.x0 < mid - W * 0.04 && B.x1 > mid + W * 0.04;
  const bl = [...P.blocks].sort((a, b) => b.top - a.top);
  const out = []; let band = [];
  const flush = () => { band.sort((a, b) => ((a.x0 + a.x1) / 2 < mid ? 0 : 1) - ((b.x0 + b.x1) / 2 < mid ? 0 : 1) || b.top - a.top); out.push(...band); band = []; };
  for (const B of bl){ if (span(B) && B.x1 - B.x0 > W * 0.55){ flush(); out.push(B); } else band.push(B); }
  flush();
  return out;
}
/* ===================== 種類を決める ===================== */
/** 文書全体の段落に種類をつける: body / heading / caption / label / title / skip */
function classify(pages){
  // 本文の字の大きさ（一番多い大きさ）
  const cnt = new Map();
  for (const P of pages) for (const B of P.blocks) for (const L of B.lines){ const k = Math.round(L.size * 2) / 2; cnt.set(k, (cnt.get(k) || 0) + L.text.length); }
  let body = 10, bn = 0; for (const [k, v] of cnt) if (v > bn){ bn = v; body = k; }
  // ページの上下に毎回出る行（ヘッダー・フッター）
  const edge = new Map();
  const norm = t => t.replace(/\d+/g, '#').toLowerCase();
  for (const P of pages) for (const B of P.blocks) if (B.lines.length <= 2){ const k = norm(B.lines.map(l => l.text).join(' ')); edge.set(k, (edge.get(k) || 0) + 1); }
  let inRefs = false;
  if (pages[0]){
    let mx = 0;
    for (const B of pages[0].blocks){
      const t = B.lines.map(l => l.text).join(' ');
      const nw = (t.match(/[A-Za-z]{2,}/g) || []).length, sc = B.size * Math.min(nw, 15);
      if (B.size > body * 1.25 && sc > mx && B.top > pages[0].box[3] * 0.4 && nw >= 4 && /[a-z]{3}/.test(t) && !/@/.test(t)){ mx = sc; pages[0].titleBlock = B; }
    }
  }
  pages.forEach((P, pi) => {
    for (const B of readingOrder(P)){
      const text = B.lines.map(l => l.text).join('\n');
      const flat = text.replace(/\n/g, ' ');
      const letters = (flat.match(/[A-Za-z]/g) || []).length;
      const words = (flat.match(/[A-Za-z]{3,}/g) || []).length;
      const math = B.gl.filter(g => !g.sp && g.font?.math).length / Math.max(1, B.gl.filter(g => !g.sp).length);
      B.text = flat;
      let kind = 'body';
      const isHeadText = /^((\d+(\.\d+)*\.?|[IVX]+\.|[A-Z]\.)\s+)?[A-Z][A-Za-z ,:&\-–—()/]{1,80}$/.test(flat.trim());
      if (/^(references|bibliography|literature cited|参考文献)\s*$/i.test(flat.replace(/^\d+\.?\s*|^[IVX]+\.\s*/, '').trim())){ inRefs = true; kind = 'heading'; }
      else if (/^(appendix|acknowledg|nomenclature)/i.test(flat.replace(/^\d+\.?\s*|^[IVX]+\.\s*/, '').trim()) && B.lines.length <= 2) { if (/^appendix/i.test(flat.replace(/^[\dIVX.]+\s*/, ''))) inRefs = false; kind = 'heading'; }
      else if (inRefs) kind = 'skip';
      else if (letters < 3 || words < 1) kind = 'skip';
      else if (math > 0.45) kind = 'skip';
      else if ((edge.get(norm(B.lines.map(l => l.text).join(' '))) || 0) >= 3 && (B.top > P.box[3] - 70 || B.bot < P.box[1] + 70)) kind = 'skip';
      else if (/^(fig\.?|figure|table|tab\.)\s*\d+/i.test(flat)) kind = 'caption';
      else if (/@|https?:\/\/|doi\.org|^doi:/i.test(flat) && words < 25) kind = 'skip';
      else if (pi === 0 && B.size > body * 1.3 && B.top > P.box[3] * 0.4) kind = B === P.titleBlock ? 'title' : 'skip';
      else if (B.lines.length <= 2 && flat.length < 90 && (B.bold || B.size > body * 1.12) && isHeadText) kind = 'heading';
      else if (B.lines.length === 1 && flat.length < 70 && isHeadText && /^(\d+(\.\d+)*\.?|[IVX]+\.|[A-Z]\.)\s+[A-Z]/.test(flat)) kind = 'heading';
      else if (B.size < body * 0.88 && B.lines.length <= 3 && flat.length < 120 && !/[.]\s*$/.test(flat)) kind = 'label';
      else if (B.lines.length === 1 && flat.length < 60 && words <= 4 && B.size < body * 0.95) kind = 'label';
      // 段落の中の行に数式が多いもの（式番号つきの行など）は、その行だけ外す
      B.kind = kind;
    }
  });
  const rcount = new Map();
  for (const P of pages) for (const B of P.rblocks || []){ const k = norm(B.text); rcount.set(k, (rcount.get(k) || 0) + 1); }
  for (const P of pages) for (const B of P.rblocks || []){
    if ((rcount.get(norm(B.text)) || 0) >= 3){ B.kind = 'skip'; continue; } // 毎ページの余白の縦書き（雑誌名・原稿の印など）
    const words = (B.text.match(/[A-Za-z]{3,}/g) || []).length;
    B.kind = words >= 1 && B.text.length < 90 && !/@|https?:|doi|downloaded|www\./i.test(B.text) && !(B.gl.filter(g => !g.sp && g.font?.math).length > B.gl.length * 0.45) ? 'label' : 'skip';
  }
  return body;
}
/* ===================== 圧縮（deflate）と PNG ===================== */
const CRC = (() => { const t = new Uint32Array(256); for (let n = 0; n < 256; n++){ let c = n; for (let k = 0; k < 8; k++) c = c & 1 ? 0xEDB88320 ^ (c >>> 1) : c >>> 1; t[n] = c >>> 0; } return t; })();
function crc32(b, c = 0){ c = ~c; for (let i = 0; i < b.length; i++) c = CRC[(c ^ b[i]) & 255] ^ (c >>> 8); return ~c >>> 0; }
function adler32(b){ let a = 1, d = 0; for (let i = 0; i < b.length; i++){ a = (a + b[i]) % 65521; d = (d + a) % 65521; } return ((d << 16) | a) >>> 0; }
/** zlib 形式で圧縮する（固定ハフマン＋LZ77。速さ優先） */
function deflate(data){
  const out = []; let bitbuf = 0, bitcnt = 0;
  const put = (v, n) => { bitbuf |= v << bitcnt; bitcnt += n; while (bitcnt >= 8){ out.push(bitbuf & 255); bitbuf >>>= 8; bitcnt -= 8; } };
  const rev = (v, n) => { let r = 0; for (let i = 0; i < n; i++){ r = (r << 1) | (v & 1); v >>= 1; } return r; };
  const lit = c => { if (c < 144) put(rev(0x30 + c, 8), 8); else if (c < 256) put(rev(0x190 + c - 144, 9), 9); else if (c < 280) put(rev(c - 256, 7), 7); else put(rev(0xC0 + c - 280, 8), 8); };
  const LB = [3,4,5,6,7,8,9,10,11,13,15,17,19,23,27,31,35,43,51,59,67,83,99,115,131,163,195,227,258], LE = [0,0,0,0,0,0,0,0,1,1,1,1,2,2,2,2,3,3,3,3,4,4,4,4,5,5,5,5,0];
  const DB = [1,2,3,4,5,7,9,13,17,25,33,49,65,97,129,193,257,385,513,769,1025,1537,2049,3073,4097,6145,8193,12289,16385,24577], DE = [0,0,0,0,1,1,2,2,3,3,4,4,5,5,6,6,7,7,8,8,9,9,10,10,11,11,12,12,13,13];
  out.push(0x78, 0x01);
  put(1, 1); put(1, 2); // 最後のブロック・固定ハフマン
  const head = new Int32Array(1 << 15).fill(-1), prev = new Int32Array(32768);
  const n = data.length;
  const hash = i => ((data[i] << 10) ^ (data[i + 1] << 5) ^ data[i + 2]) & 32767;
  for (let i = 0; i < n;){
    let bestLen = 0, bestDist = 0;
    if (i + 2 < n){
      const h = hash(i); let j = head[h], tries = 16;
      while (j >= 0 && i - j <= 32768 && tries--){
        if (data[j + bestLen] === data[i + bestLen]){
          let l = 0; while (l < 258 && i + l < n && data[j + l] === data[i + l]) l++;
          if (l > bestLen){ bestLen = l; bestDist = i - j; if (l === 258) break; }
        }
        j = prev[j & 32767];
      }
      prev[i & 32767] = head[h]; head[h] = i;
    }
    if (bestLen >= 3){
      let k = 0; while (LB[k + 1] <= bestLen && k < 28) k++;
      lit(257 + k); if (LE[k]) put(bestLen - LB[k], LE[k]);
      let d = 0; while (d < 29 && DB[d + 1] <= bestDist) d++;
      put(rev(d, 5), 5); if (DE[d]) put(bestDist - DB[d], DE[d]);
      for (let k2 = 1; k2 < bestLen; k2++){ const q = i + k2; if (q + 2 < n){ const h = hash(q); prev[q & 32767] = head[h]; head[h] = q; } }
      i += bestLen;
    } else { lit(data[i]); i++; }
  }
  lit(256);
  if (bitcnt) out.push(bitbuf & 255);
  const a = adler32(data);
  out.push(a >>> 24, (a >>> 16) & 255, (a >>> 8) & 255, a & 255);
  return Uint8Array.from(out);
}
function png(w, h, ch, pix){
  const row = w * ch, raw = new Uint8Array((row + 1) * h);
  for (let y = 0; y < h; y++) raw.set(pix.subarray(y * row, y * row + row), y * (row + 1) + 1);
  const chunk = (type, data) => { const t = bytesOf(type), len = data.length; const b = new Uint8Array(12 + len); const dv = new DataView(b.buffer); dv.setUint32(0, len); b.set(t, 4); b.set(data, 8); dv.setUint32(8 + len, crc32(concat([t, data]))); return b; };
  const ihdr = new Uint8Array(13); const dv = new DataView(ihdr.buffer); dv.setUint32(0, w); dv.setUint32(4, h); ihdr[8] = 8; ihdr[9] = ch === 1 ? 0 : 2;
  return concat([Uint8Array.from([137, 80, 78, 71, 13, 10, 26, 10]), chunk('IHDR', ihdr), chunk('IDAT', deflate(raw)), chunk('IEND', new Uint8Array(0))]);
}
/** 画像 XObject を、Claude に見せられる形（JPEG か PNG）にする。長い辺は max 画素まで縮める */
function imageFile(doc, x, max = 1100){
  const w = num(doc.get(x, 'Width')), h = num(doc.get(x, 'Height')), bpc = num(doc.get(x, 'BitsPerComponent'), 8);
  let cs = doc.get(x, 'ColorSpace');
  const data = doc.decode(x, true);
  const nameOf = c => c instanceof Name ? c.n : Array.isArray(c) ? doc.resolve(c[0])?.n : '';
  let base = cs, ncomp = 0, palette = null;
  if (nameOf(cs) === 'ICCBased'){ ncomp = num(doc.get(doc.resolve(cs[1]), 'N'), 3); }
  if (x.image === 'DCTDecode'){
    const n = nameOf(cs) === 'DeviceCMYK' || ncomp === 4 ? 4 : 0;
    return n === 4 ? null : {type: 'jpeg', bytes: data, w, h};
  }
  if (x.image) return null; // JPX・JBIG2・CCITT は見送り
  if (nameOf(cs) === 'Indexed'){
    base = doc.resolve(cs[1]); const hv = num(doc.resolve(cs[2])); let lk = doc.resolve(cs[3]);
    const bn = nameOf(base) === 'ICCBased' ? num(doc.get(doc.resolve(base[1]), 'N'), 3) : nameOf(base) === 'DeviceGray' ? 1 : nameOf(base) === 'DeviceRGB' ? 3 : 0;
    if (!bn || bn === 4) return null;
    const lb = lk instanceof Stream ? doc.decode(lk, true) : lk instanceof Str ? lk.b : null;
    if (!lb) return null;
    palette = {n: bn, lb, hv};
  }
  const nc = palette ? 1 : ncomp || (nameOf(cs) === 'DeviceGray' || nameOf(cs) === 'CalGray' ? 1 : nameOf(cs) === 'DeviceRGB' || nameOf(cs) === 'CalRGB' ? 3 : doc.get(x, 'ImageMask') ? 1 : 0);
  if (!nc || nc === 4 || ![1, 2, 4, 8].includes(bpc) || !w || !h) return null;
  const sc = Math.max(1, Math.ceil(Math.max(w, h) / max)), W = Math.floor(w / sc), H = Math.floor(h / sc);
  const och = palette ? palette.n : nc, pix = new Uint8Array(W * H * och), rowBytes = Math.ceil(w * nc * bpc / 8);
  const sample = (y, xx, k) => {
    const bit = (xx * nc + k) * bpc, byte = data[y * rowBytes + (bit >> 3)] || 0;
    if (bpc === 8) return byte;
    const v = (byte >> (8 - bpc - (bit & 7))) & ((1 << bpc) - 1);
    return palette ? v : Math.round(v * 255 / ((1 << bpc) - 1));
  };
  const mask = !!doc.get(x, 'ImageMask');
  for (let Y = 0; Y < H; Y++) for (let X = 0; X < W; X++){
    const y = Y * sc, xx = X * sc;
    if (palette){ const idx = Math.min(palette.hv, sample(y, xx, 0)); for (let k = 0; k < och; k++) pix[(Y * W + X) * och + k] = palette.lb[idx * palette.n + k] ?? 0; }
    else for (let k = 0; k < nc; k++){ let v = sample(y, xx, k); if (mask) v = 255 - v; pix[(Y * W + X) * och + k] = v; }
  }
  return {type: 'png', bytes: png(W, H, och, pix), w: W, h: H};
}

/* ===================== PDF を書き出す ===================== */
function fmt(v){ if (Number.isInteger(v)) return String(v); const s = v.toFixed(4).replace(/0+$/, '').replace(/\.$/, ''); return s === '-0' ? '0' : s; }
/** もとの PDF の数は精度を落とさずに書く（Type3 の FontMatrix など小さな値が 0 にならないように） */
function numStr(v){
  if (!isFinite(v)) return '0';
  if (Number.isInteger(v)) return String(v);
  let s = v.toFixed(12).replace(/0+$/, '').replace(/\.$/, '');
  return s === '-0' || s === '' ? '0' : s;
}
function ser(o, out){
  if (o === null || o === undefined) out.push('null');
  else if (typeof o === 'number') out.push(numStr(o));
  else if (typeof o === 'boolean') out.push(String(o));
  else if (o instanceof Name){ let s = '/'; for (const ch of o.n){ const c = ch.charCodeAt(0); s += c < 0x21 || c > 0x7E || '()<>[]{}/%#'.includes(ch) ? '#' + c.toString(16).padStart(2, '0') : ch; } out.push(s); }
  else if (o instanceof Ref) out.push(o.num + ' ' + o.gen + ' R');
  else if (o instanceof Str){ let s = '<'; for (const b of o.b) s += (b < 16 ? '0' : '') + b.toString(16); out.push(s + '>'); }
  else if (Array.isArray(o)){ out.push('['); o.forEach((x, i) => { if (i) out.push(' '); ser(x, out); }); out.push(']'); }
  else if (o instanceof Dict){ out.push('<<'); for (const k of o.keys()){ ser(N(k), out); out.push(' '); ser(o.get(k), out); out.push('\n'); } out.push('>>'); }
  else if (o instanceof Op) out.push(o.c);
  else out.push('null');
}
/** 文書を新しい PDF に書く（暗号は外し、古い形の xref で書く） */
function writePdf(doc, newObjs, trailerExtra){
  const parts = [], offs = new Map();
  let pos = 0;
  const push = x => { const b = typeof x === 'string' ? bytesOf(x) : x; parts.push(b); pos += b.length; };
  push('%PDF-1.7\n%\xE2\xE3\xCF\xD3\n');
  const encRef = doc.trailer.get('Encrypt');
  let maxId = 0;
  const writeObj = (id, gen, o) => {
    offs.set(id, {off: pos, gen});
    if (o instanceof Stream){
      const d = new Dict(); for (const k of o.dict.keys()) d.set(k, o.dict.get(k));
      d.set('Length', o.raw.length);
      const sb = []; ser(d, sb);
      push(id + ' ' + gen + ' obj\n' + sb.join('') + '\nstream\n'); push(o.raw); push('\nendstream\nendobj\n');
    } else { const sb = []; ser(o, sb); push(id + ' ' + gen + ' obj\n' + sb.join('') + '\nendobj\n'); }
  };
  const ids = [...doc.xref.keys()].sort((a, b) => a - b);
  for (const id of ids){
    if (newObjs.has(id)) continue;
    const e = doc.xref.get(id);
    if (!e || (e.t !== 1 && e.t !== 2)) continue;
    if (encRef instanceof Ref && encRef.num === id) continue;
    const o = doc.getObj(new Ref(id, e.gen || 0));
    if (o instanceof Stream && (isName(o.dict.get('Type'), 'ObjStm') || isName(o.dict.get('Type'), 'XRef'))) continue;
    writeObj(id, e.t === 1 ? e.gen || 0 : 0, o);
    maxId = Math.max(maxId, id);
  }
  for (const [id, o] of newObjs){ writeObj(id, 0, o); maxId = Math.max(maxId, id); }
  const xrefAt = pos;
  let x = 'xref\n0 ' + (maxId + 1) + '\n0000000000 65535 f \n';
  for (let i = 1; i <= maxId; i++){ const e = offs.get(i); x += e ? String(e.off).padStart(10, '0') + ' ' + String(e.gen).padStart(5, '0') + ' n \n' : '0000000000 65535 f \n'; }
  push(x);
  const tr = new Dict(); tr.set('Size', maxId + 1); tr.set('Root', doc.trailer.get('Root'));
  const info = doc.trailer.get('Info'); if (info instanceof Ref && offs.has(info.num)) tr.set('Info', info);
  const id = doc.resolve(doc.trailer.get('ID')); if (Array.isArray(id)) tr.set('ID', id);
  for (const [k, v] of Object.entries(trailerExtra || {})) tr.set(k, v);
  const sb = []; ser(tr, sb);
  push('trailer\n' + sb.join('') + '\nstartxref\n' + xrefAt + '\n%%EOF\n');
  return concat(parts);
}

/* ===================== 訳す単位を作る ===================== */
const LIG = /[ﬀ-ﬆ]/g;
const xmlEsc = s => s.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');
/** 行の字から、訳す文（数式や上付きは <m i="k"/> に置きかえ）を作る */
function lineSource(L, runs){
  const gl = [...L.gl].sort((a, b) => a.x - b.x);
  const isM = g => !g.sp && (g.font?.math || (g.h < L.size * 0.85 && Math.abs(g.y - L.y) > L.size * 0.18));
  let s = '', i = 0;
  while (i < gl.length){
    const g = gl[i];
    if (isM(g)){
      const run = [];
      let j = i;
      while (j < gl.length && (isM(gl[j]) || (gl[j].sp && j + 1 < gl.length && isM(gl[j + 1]) && gl[j].w < L.size * 0.4))){ if (!gl[j].sp) run.push(gl[j]); j++; }
      const x0 = Math.min(...run.map(r => r.x)), x1 = Math.max(...run.map(r => r.x + r.w));
      runs.push({gl: run, x0, w: x1 - x0, base: L.y, size: L.size});
      s += `<m i="${runs.length - 1}"/>`;
      i = j; continue;
    }
    s += xmlEsc(g.sp ? ' ' : g.u.replace(LIG, c => c.normalize('NFKC')));
    i++;
  }
  return s.replace(/\s+/g, ' ').trim();
}
/** 文書を読んで、訳す単位の一覧を作る */
function analyze(u8, opt = {}){
  const doc = new PdfDoc(u8);
  const plist = doc.pages();
  const fontCache = new Map();
  const pages = plist.map((pg, i) => {
    let r; try { r = interpretPage(doc, pg, {fontCache}); } catch (e){ r = {glyphs: [], images: [], paths: [], streams: [], box: [0, 0, 612, 792], err: String(e)}; }
    const L = layoutPage(r); L.box = r.box; L.r = r; L.pg = pg; L.index = i;
    return L;
  });
  const bodySize = classify(pages);
  // フォーム（XObject）が何回使われているか（ページをまたいで）
  const formUse = new Map();
  for (const P of pages) for (const st of P.r.streams) if (typeof st.sid === 'number') formUse.set(st.sid, (formUse.get(st.sid) || 0) + 1);
  const units = [];
  for (const P of pages){
    for (const B of [...P.blocks, ...(P.rblocks || [])]){
      if (B.kind === 'skip') continue;
      const lineMode = !B.flow || B.kind === 'label';
      const groups = lineMode ? B.lines.map(l => [l]) : [B.lines];
      for (const lines of groups){
        const runs = [];
        let src = '';
        lines.forEach((l, k) => {
          const t = lineSource(l, runs);
          if (!k) src = t;
          else if (/[A-Za-z]-$/.test(src) && /^[a-z]/.test(t)) src = src.slice(0, -1) + t;
          else src += ' ' + t;
        });
        const plain = src.replace(/<m i="\d+"\/>/g, ' ');
        if (!/[A-Za-z]{2,}/.test(plain)) continue;
        if (!/[A-Za-z]{3,}/.test(plain) && B.kind === 'label') continue;
        units.push({id: units.length, page: P.index, kind: B.kind, block: B, lines, runs, src, line: lineMode, ang: B.ang || 0,
          x0: Math.min(...lines.map(l => l.x0)), x1: Math.max(...lines.map(l => l.x1)), top: Math.max(...lines.map(l => l.top)), bot: Math.min(...lines.map(l => l.bot)),
          size: median(lines.map(l => l.size)), lead: lines.length > 1 ? (lines[0].y - lines[lines.length - 1].y) / (lines.length - 1) : B.lead});
      }
    }
  }
  // 段落の下の空き（次の段落・図までの余白）。訳が長いときは少しはみ出してよい
  for (const u of units){
    const P = pages[u.page];
    if (u.ang){ u.room = 0; continue; }
    let below = P.box[1] + 30;
    const ov = (a0, a1) => Math.min(a1, u.x1) - Math.max(a0, u.x0) > 2;
    for (const B of P.blocks) if (B.top < u.bot - 0.5 && ov(B.x0, B.x1) && !u.lines.includes(B.lines[0])) below = Math.max(below, B.top);
    for (const im of P.r.images) if (im.y1 < u.bot - 0.5 && ov(im.x0, im.x1)) below = Math.max(below, im.y1);
    for (const pa of P.r.paths) if (pa.y1 < u.bot - 0.5 && pa.y1 > u.bot - 200 && ov(pa.x0, pa.x1)) below = Math.max(below, pa.y1);
    u.room = Math.max(0, u.bot - below - u.size * 0.4);
  }
  // 図（大きめの画像）
  const figures = [];
  for (const P of pages) for (const im of P.r.images){
    if (im.inline || im.ref == null || !im.up) continue; // 回転・裏返しの図は字の位置が合わせられないので飛ばす
    const pw = im.x1 - im.x0, ph = im.y1 - im.y0;
    if (pw < 90 || ph < 60 || im.pw * im.ph < 30000) continue;
    if (figures.some(f => f.ref === im.ref && f.page === P.index)) continue;
    figures.push({page: P.index, ref: im.ref, x0: im.x0, y0: im.y0, x1: im.x1, y1: im.y1});
  }
  return {doc, pages, units, figures, bodySize, formUse};
}
/** 図の画像を取り出す（Claude に見せる用） */
function figureImage(A, f, max){ const x = A.doc.getObj(f.ref); return x instanceof Stream ? imageFile(A.doc, x, max) : null; }

/* ===================== 日本語を置く ===================== */
const NO_START = '、。，．,.)）」』】〕〉》”’ーァィゥェォッャュョヮヵヶぁぃぅぇぉっゃゅょゎ…・：；:;？！?!%％]］}｝゛゜々';
const NO_END = '(（「『【〔〈《“‘[［{｛';
const FIXCH = {'≤': '≦', '≥': '≧', '≈': '≒', ' ': ' ', ' ': ' ', ' ': ' ', ' ': ' ', ' ': ' ', 'ﬁ': 'fi', 'ﬂ': 'fl', 'ﬀ': 'ff', 'ﬃ': 'ffi', 'ﬄ': 'ffl'};
const chW = ch => { const c = ch.charCodeAt(0); return c >= 0x20 && c < 0x7F ? (c === 32 ? 0.25 : 0.5) : (c >= 0xFF61 && c <= 0xFF9F ? 0.5 : 1); };
/** 訳文を部品（文字・英単語・数式）に分ける */
function tokens(ja, runs, scale){
  const out = [];
  const re = /<m i="(\d+)"\s*\/>|<m i="(\d+)">\s*<\/m>/g;
  let last = 0, m;
  const text = t => {
    t = t.replace(/<[^>]*>/g, '').replace(/&lt;/g, '<').replace(/&gt;/g, '>').replace(/&quot;/g, '"').replace(/&apos;/g, "'").replace(/&amp;/g, '&');
    t = t.replace(/[≤≥≈     ﬁﬂﬀﬃﬄ]/g, c => FIXCH[c]);
    // 英数字のかたまりは 1 つにする（長すぎるもの: URL・DOI などは 12 字ずつに切って、段からはみ出さないように）
    const parts = (t.match(/[\x21-\x7E]+|\s+|[\s\S]/gu) || []).flatMap(p => p.length > 24 && /^[\x21-\x7E]+$/.test(p) ? p.match(/.{1,12}/g) : [p]);
    for (const p of parts){
      if (/^\s+$/.test(p)){ out.push({t: 's', s: ' ', w: 0.25}); continue; }
      let s = p; if (s.length === 2 && s.codePointAt(0) > 0xFFFF) s = '〓';
      out.push({t: 'c', s, w: [...s].reduce((a, ch) => a + chW(ch), 0)});
    }
  };
  while ((m = re.exec(ja))){
    text(ja.slice(last, m.index));
    const run = runs[+(m[1] ?? m[2])];
    if (run && !run.used){ run.used = true; out.push({t: 'm', run, w: run.w * scale}); }
    last = re.lastIndex;
  }
  text(ja.slice(last));
  // 使われなかった数式は最後に足す（消えないように）
  for (const run of runs) if (!run.used){ out.push({t: 's', s: ' ', w: 0.25}); out.push({t: 'm', run, w: run.w * scale}); run.used = true; }
  return out;
}
/** 部品を、幅 width（pt）で行に分ける。fs は字の大きさ */
function breakLines(toks, fs, width){
  const lines = []; let cur = [], w = 0;
  const wOf = t => t.t === 'm' ? t.w : t.w * fs;
  for (let i = 0; i < toks.length; i++){
    const t = toks[i], tw = wOf(t);
    if (t.t === 's' && !cur.length) continue;
    if (w + tw > width + 0.01 && cur.length){
      // 行頭に来てはいけない字はぶら下げる
      if (t.t === 'c' && NO_START.includes(t.s[0]) && tw <= fs){ cur.push(t); w += tw; continue; }
      // 行末に来てはいけない字は次の行へ
      const moved = [];
      while (cur.length > 1 && cur[cur.length - 1].t === 'c' && NO_END.includes(cur[cur.length - 1].s)) moved.unshift(cur.pop());
      while (cur.length && cur[cur.length - 1].t === 's') cur.pop();
      lines.push(cur); cur = [...moved]; w = moved.reduce((a, x) => a + wOf(x), 0);
      if (t.t === 's') continue;
    }
    cur.push(t); w += tw;
  }
  while (cur.length && cur[cur.length - 1].t === 's') cur.pop();
  if (cur.length) lines.push(cur);
  return lines.map(l => ({toks: l, w: l.reduce((a, x) => a + wOf(x), 0)}));
}
const hex4 = s => { let h = ''; for (const ch of s){ let c = ch.codePointAt(0); if (c > 0xFFFF) c = 0x3013; h += c.toString(16).padStart(4, '0'); } return h; };
/** 1 つの単位を描く命令を作る。戻り値は内容ストリームの文字列 */
function drawUnit(u, ja, fonts, mathFont){
  const gothic = u.kind === 'heading' || u.kind === 'title' || u.kind === 'label';
  const F = gothic ? 'PJg' : 'PJm';
  const scale0 = 0.94;
  let fs = u.size * scale0;
  const single = u.line || u.lines.length === 1;
  const width = single ? Math.max(u.x1 - u.x0, u.size * 2) * (u.line ? 1.08 : 1.02) : (u.x1 - u.x0);
  const avail = u.lines[0].y - u.lines[u.lines.length - 1].y; // 最初と最後の行の基準線の差
  const ratio = Math.max(1.12, Math.min(2.2, (u.lead || u.size * 1.2) / u.size));
  let lines, pitch;
  for (let k = 0; k < 14; k++){
    u.runs.forEach(r => { r.used = false; });
    const toks = tokens(ja, u.runs, fs / u.size);
    if (single){
      const w = toks.reduce((a, t) => a + (t.t === 'm' ? t.w : t.w * fs), 0);
      if (w > width && k < 13){ fs = Math.max(u.size * 0.5, fs * Math.max(0.6, width / w)); if (fs > u.size * 0.5 + 0.01) continue; u.runs.forEach(r => { r.used = false; }); }
      u.runs.forEach(r => { r.used = false; });
      lines = [{toks: tokens(ja, u.runs, fs / u.size), w: 0}]; lines[0].w = lines[0].toks.reduce((a, t) => a + (t.t === 'm' ? t.w : t.w * fs), 0);
      pitch = fs; break;
    }
    pitch = fs * ratio;
    lines = breakLines(toks, fs, width);
    const need = (lines.length - 1) * pitch;
    if (need <= avail + Math.min(u.room || 0, u.size * 3) + u.size * 0.1 || fs < u.size * 0.55) break;
    fs *= Math.max(0.8, Math.min(0.97, Math.sqrt(avail / need)));
  }
  const ops = [];
  const ca = Math.cos(u.ang || 0), sa = Math.sin(u.ang || 0);
  const TM = (x, y) => u.ang ? `${fmt(ca)} ${fmt(sa)} ${fmt(-sa)} ${fmt(ca)} ${fmt(x * ca - y * sa)} ${fmt(x * sa + y * ca)}` : `1 0 0 1 ${fmt(x)} ${fmt(y)}`;
  let y = u.lines[0].y;
  lines.forEach((ln, li) => {
    const justify = !single && li < lines.length - 1 && ln.w > width * 0.75;
    const nGap = ln.toks.reduce((a, t) => a + (t.t === 'm' ? 1 : [...t.s].length), 0) - 1;
    const tc = justify && nGap > 0 ? (width - ln.w) / nGap : 0;
    let x = u.x0;
    let seg = '';
    const flush = () => { if (seg){ ops.push(`BT /${F} ${fmt(fs)} Tf ${fmt(tc)} Tc ${TM(segX, y)} Tm [${seg}] TJ ET`); seg = ''; } };
    let segX = x;
    for (const t of ln.toks){
      if (t.t === 'm'){
        flush();
        const sc = fs / u.size;
        const run = t.run;
        for (const g of run.gl){
          const name = mathFont(g.font);
          if (!name) continue;
          const gx = x + (g.x - run.x0) * sc, gy = y + (g.y - run.base) * sc;
          ops.push(`BT /${name} ${fmt(g.h * sc)} Tf ${TM(gx, gy)} Tm <${g.bytes.map(b => (b < 16 ? '0' : '') + b.toString(16)).join('')}> Tj ET`);
        }
        x += t.w + tc; segX = x;
      } else {
        if (!seg) segX = x;
        if (t.t === 's') seg += `<0020> 250 `; else seg += `<${hex4(t.s)}> `;
        x += t.w * fs + tc * [...t.s].length;
      }
    }
    flush();
    y -= pitch;
  });
  return '0 g\n' + ops.join('\n');
}

/** 内容ストリームから、消す字を抜いた新しい中身を作る */
function stripStream(st, kill){
  // kill: Map(oi -> Set(ci))
  const data = st.data, ops = st.ops, pieces = [];
  let pos = 0;
  const hex = bytes => '<' + bytes.map(b => (b < 16 ? '0' : '') + b.toString(16)).join('') + '>';
  for (const [oi, set] of [...kill].sort((a, b) => a[0] - b[0])){
    const o = ops[oi], g = st.glyphsByOp.get(oi) || [];
    const byCi = new Map(g.map(x => [x.ci, x]));
    const items = [];
    let pre = '';
    if (o.op === 'Tj' || o.op === "'") items.push(o.args[0]);
    else if (o.op === '"'){ items.push(o.args[2]); pre = `${fmt(num(o.args[0]))} Tw ${fmt(num(o.args[1]))} Tc `; }
    else if (o.op === 'TJ') items.push(...(Array.isArray(o.args[0]) ? o.args[0] : []));
    if (o.op === "'" || o.op === '"') pre += 'T* ';
    let ci = 0, outArr = [], acc = 0, keep = [];
    const flushKeep = () => { if (keep.length){ outArr.push(hex(keep)); keep = []; } };
    const flushAcc = () => { if (acc){ outArr.push(fmt(-acc)); acc = 0; } };
    // 字ごとに処理しなおす（各 Str が何字か数えるため、字の bytes 長で分ける）
    for (const it of items){
      if (typeof it === 'number'){ flushKeep(); flushAcc(); outArr.push(fmt(it)); continue; }
      if (!(it instanceof Str)) continue;
      let used = 0;
      while (used < it.b.length){
        const gg = byCi.get(ci);
        if (!gg){ // 想定外: 残りはそのまま
          flushAcc(); keep.push(...it.b.subarray(used)); used = it.b.length; break;
        }
        const nb = gg.bytes.length;
        if (set.has(ci)){ flushKeep(); acc += gg.tj; }
        else { flushAcc(); keep.push(...it.b.subarray(used, used + nb)); }
        used += nb; ci++;
      }
    }
    flushKeep(); flushAcc();
    pieces.push(data.subarray(pos, o.s));
    pieces.push(bytesOf(' ' + pre + '[' + outArr.join(' ') + '] TJ\n'));
    pos = o.e;
  }
  pieces.push(data.subarray(pos));
  return concat(pieces);
}

/**
 * 訳を PDF に書き込む
 * tr: Map(unit.id -> 日本語)、figs: [{fig, items:[{ja, box:[x0,y0,x1,y1] (0〜1000, 左上が原点)}]}]
 */
function render(A, tr, figs = []){
  const doc = A.doc;
  let nextId = Math.max(0, ...doc.xref.keys()) + 1;
  const newObjs = new Map();
  const add = o => { const id = nextId++; newObjs.set(id, o); return new Ref(id, 0); };
  const cjk = (base, ord) => {
    const desc = new Dict(); desc.set('Type', N('FontDescriptor')); desc.set('FontName', N(base)); desc.set('Flags', 4); desc.set('FontBBox', [-170, -331, 1024, 903]);
    desc.set('ItalicAngle', 0); desc.set('Ascent', 859); desc.set('Descent', -141); desc.set('CapHeight', 709); desc.set('StemV', 80);
    const cid = new Dict(); cid.set('Type', N('Font')); cid.set('Subtype', N('CIDFontType0')); cid.set('BaseFont', N(base));
    const si = new Dict(); si.set('Registry', new Str(bytesOf('Adobe'))); si.set('Ordering', new Str(bytesOf('Japan1'))); si.set('Supplement', ord);
    cid.set('CIDSystemInfo', si); cid.set('FontDescriptor', add(desc)); cid.set('DW', 1000); cid.set('W', [231, 325, 500]);
    const f = new Dict(); f.set('Type', N('Font')); f.set('Subtype', N('Type0')); f.set('BaseFont', N(base + '-UniJIS-UCS2-HW-H'));
    f.set('Encoding', N('UniJIS-UCS2-HW-H')); f.set('DescendantFonts', [add(cid)]);
    return add(f);
  };
  const fMin = cjk('HeiseiMin-W3', 2), fGo = cjk('HeiseiKakuGo-W5', 2);
  // 消す字を流れ（ストリーム）ごとに集める
  const byPage = new Map();
  for (const u of A.units){
    const ja = tr.get(u.id);
    if (!ja) continue;
    const plain = s => s.replace(/<[^>]+>/g, '').replace(/\s+/g, ' ').trim().toLowerCase();
    if (plain(ja) === plain(u.src)) continue; // 訳されなかった
    if (!byPage.has(u.page)) byPage.set(u.page, []);
    byPage.get(u.page).push([u, ja]);
  }
  const formKill = new Map(); // ref 番号 -> {st, kill}
  const figsByPage = new Map();
  for (const f of figs){ if (!figsByPage.has(f.fig.page)) figsByPage.set(f.fig.page, []); figsByPage.get(f.fig.page).push(f); }
  for (const P of A.pages){
    const list = byPage.get(P.index) || [], fl = figsByPage.get(P.index) || [];
    if (!list.length && !fl.length) continue;
    const r = P.r;
    for (const st of r.streams){ if (!st.glyphsByOp){ st.glyphsByOp = new Map(); } }
    for (const g of r.glyphs){ const st = r.streams[g.sid]; if (!st.glyphsByOp.has(g.oi)) st.glyphsByOp.set(g.oi, []); st.glyphsByOp.get(g.oi).push(g); }
    const kills = new Map(); // si -> Map(oi -> Set(ci))
    const mathFonts = new Map(); let mi = 0;
    const fontsDict = new Dict();
    const mathFont = f => {
      if (!f) return null;
      if (!mathFonts.has(f)){ const name = 'PJx' + (mi++); mathFonts.set(f, name); fontsDict.set(name, f.ref instanceof Ref ? f.ref : f.dict); }
      return mathFonts.get(f);
    };
    const draw = [];
    for (const [u, ja] of list){
      // 何か所でも使われるフォーム（ヘッダー・ロゴなど）の中の字は、消すとほかの場所からも消えるので訳さない
      const gls = u.lines.flatMap(L => L.gl).filter(g => !g.sp && g.sid !== undefined);
      if (gls.some(g => { const sid = r.streams[g.sid].sid; return typeof sid === 'number' && (A.formUse.get(sid) || 0) > 1; })) continue;
      let d;
      try { d = drawUnit(u, ja, null, mathFont); } catch (e){ continue; } // 描けなかったら英語のまま残す
      draw.push(d);
      for (const g of gls){
        if (!kills.has(g.sid)) kills.set(g.sid, new Map());
        const k = kills.get(g.sid); if (!k.has(g.oi)) k.set(g.oi, new Set()); k.get(g.oi).add(g.ci);
      }
    }
    // 図の中の文字（Claude が読んだもの）: 白い四角で隠して日本語を書く
    for (const f of fl){
      const W = f.fig.x1 - f.fig.x0, H = f.fig.y1 - f.fig.y0;
      for (const it of f.items || []){
        const b = (it.box || []).map(Number);
        if (b.length !== 4 || b.some(v => !isFinite(v)) || !it.ja) continue;
        let [bx0, by0, bx1, by1] = b.map(v => Math.max(0, Math.min(1000, v)));
        if (bx1 <= bx0 || by1 <= by0) continue;
        if ((bx1 - bx0) * (by1 - by0) > 1000 * 1000 * 0.2) continue;
        const x0 = f.fig.x0 + bx0 / 1000 * W, x1 = f.fig.x0 + bx1 / 1000 * W, y1 = f.fig.y1 - by0 / 1000 * H, y0 = f.fig.y1 - by1 / 1000 * H;
        const pad = 1;
        const vert = it.vertical || (y1 - y0) > (x1 - x0) * 2.2;
        const bw = x1 - x0, bh = y1 - y0;
        draw.push(`1 g ${fmt(x0 - pad)} ${fmt(y0 - pad)} ${fmt(bw + 2 * pad)} ${fmt(bh + 2 * pad)} re f 0 g`);
        const s = String(it.ja).replace(/[≤≥≈]/g, c => FIXCH[c]);
        const w1 = [...s].reduce((a, ch) => a + chW(ch), 0);
        if (vert){
          let fs = Math.min(bw * 0.9, bh / Math.max(1, w1) * 0.95); fs = Math.max(3, fs);
          draw.push(`BT /PJg ${fmt(fs)} Tf 0 1 -1 0 ${fmt(x0 + bw / 2 + fs * 0.35)} ${fmt(y0 + (bh - w1 * fs) / 2)} Tm <${hex4(s)}> Tj ET`);
        } else {
          let fs = Math.min(bh * 0.85, bw / Math.max(0.5, w1)); fs = Math.max(3, fs);
          draw.push(`BT /PJg ${fmt(fs)} Tf 1 0 0 1 ${fmt(x0 + (bw - w1 * fs) / 2)} ${fmt(y0 + (bh - fs) / 2 + fs * 0.14)} Tm <${hex4(s)}> Tj ET`);
        }
      }
    }
    // ページの中身を書き換える
    const pageSt = r.streams[0];
    let pageData = pageSt.data;
    for (const [si, kill] of kills){
      const st = r.streams[si];
      if (si === 0) pageData = stripStream(st, kill);
      else if (typeof st.sid === 'number'){
        if (!formKill.has(st.sid)) formKill.set(st.sid, {st, kill: new Map()});
        const fk = formKill.get(st.sid).kill;
        for (const [oi, set] of kill){ if (!fk.has(oi)) fk.set(oi, new Set()); for (const c of set) fk.get(oi).add(c); }
      }
    }
    const content = concat([bytesOf('q\n'), pageData, bytesOf('\nQ\nq\n' + draw.join('\n') + '\nQ\n')]);
    const sd = new Dict(); sd.set('Filter', N('FlateDecode'));
    const cs = new Stream(sd, deflate(content));
    const cref = add(cs);
    // 資源（フォント）を足す
    const res0 = doc.resolve(P.pg.inherit.Resources);
    const res = new Dict(); if (res0 instanceof Dict) for (const k of res0.keys()) res.set(k, res0.get(k));
    const f0 = doc.resolve(res.get('Font')); const fd = new Dict(); if (f0 instanceof Dict) for (const k of f0.keys()) fd.set(k, f0.get(k));
    fd.set('PJm', fMin); fd.set('PJg', fGo);
    for (const k of fontsDict.keys()) fd.set(k, fontsDict.get(k));
    res.set('Font', fd);
    const pd = P.pg.dict;
    // ページ辞書を差し替える（直接書き換えて、書き出し時に使う）
    pd.set('Contents', cref); pd.set('Resources', res);
    if (P.pg.ref) newObjs.set(P.pg.ref.num, pd);
  }
  for (const [num, {st, kill}] of formKill){
    const x = doc.getObj(num);
    if (!(x instanceof Stream)) continue;
    const data = stripStream(st, kill);
    const d = new Dict(); for (const k of x.dict.keys()) if (k !== 'Filter' && k !== 'DecodeParms' && k !== 'Length') d.set(k, x.dict.get(k));
    d.set('Filter', N('FlateDecode'));
    newObjs.set(num, new Stream(d, deflate(data)));
  }
  return writePdf(doc, newObjs);
}




/* ===================== 専門用語の候補（Claude に聞く前に、手元で数える） ===================== */
const STOP = new Set(('a an the and or but nor of in on at to for from by with without within into onto over under between among through during before after above below up down out off ' +
  'is are was were be been being am do does did done has have had having can could may might must shall should will would not no yes this that these those it its they them their there here ' +
  'we our us you your he she his her i me my which who whom whose what when where why how than then thus also as such both each either neither all any some many much more most less least few ' +
  'other another same so very only just even still yet however therefore hence moreover furthermore although though while whereas because since if unless until whether ' +
  'figure fig table eq equation section paper study studies work works result results method methods approach present presented shown show shows showed using used use based case cases ' +
  'first second third one two three four five six seven eight nine ten new different various several respectively given obtained found compared comparison respect order terms term ' +
  'high low large small higher lower larger smaller increase increased increases decrease decreased value values number numbers et al data figure figures ref refs reference references ' +
  'can also well good better best main major important significant significantly approximately about around per via e.g i.e etc time times way ways part parts point points').split(' '));
function termCandidates(A, known = new Set(), limit = 80){
  const cnt = new Map(), weight = new Map(), orig = new Map();
  for (const u of A.units){
    if (!['body', 'caption', 'heading', 'title', 'label'].includes(u.kind)) continue;
    const w0 = u.kind === 'title' || u.kind === 'heading' ? 3 : u.kind === 'caption' ? 2 : 1;
    const plain = u.src.replace(/<m i="\d+"\/>/g, ' , ').replace(/&lt;|&gt;|&amp;/g, ' ');
    for (const sent of plain.split(/[.;:,()\[\]?!"“”]+/)){
      const ws = sent.match(/[A-Za-z][A-Za-z\-]*[A-Za-z]|[A-Z]/g) || [];
      for (let n = 1; n <= 3; n++) for (let i = 0; i + n <= ws.length; i++){
        const g = ws.slice(i, i + n);
        if (STOP.has(g[0].toLowerCase()) || STOP.has(g[n - 1].toLowerCase())) continue;
        if (g.some(w => w.length < 2)) continue;
        if (n === 1){
          const w = g[0];
          const acro = /^[A-Z][A-Z0-9]{1,5}s?$/.test(w);
          if (!acro && (w.length < 7 || /^[A-Z]/.test(w))) continue; // 短い一般語・人名などは外す
        }
        const k = g.join(' ').toLowerCase();
        cnt.set(k, (cnt.get(k) || 0) + 1); weight.set(k, (weight.get(k) || 0) + w0);
        if (!orig.has(k)) orig.set(k, /^[A-Z][A-Z0-9]{1,5}s?$/.test(g[0]) || n > 1 ? g.join(' ') : g.join(' ').toLowerCase());
      }
    }
  }
  const knownHas = k => known.has(k) || known.has(k.replace(/s$/, '')) || known.has(k + 's');
  let list = [...cnt].filter(([k, c]) => c >= 2 && !knownHas(k)).map(([k, c]) => ({k, c, s: weight.get(k) * (k.split(' ').length > 1 ? 1.6 : 1)}));
  // 長い語句と同じ回数しか出ない短い語句は外す（「wing rotor」は「flapping wing rotor」に含める）
  const byK = new Map(list.map(x => [x.k, x]));
  list = list.filter(x => ![...byK.values()].some(y => y !== x && y.k.length > x.k.length && (' ' + y.k + ' ').includes(' ' + x.k + ' ') && y.c >= x.c * 0.8));
  list.sort((a, b) => b.s - a.s);
  return list.slice(0, limit).map(x => orig.get(x.k));
}
const PdfJa = {termCandidates,analyze, render, figureImage, writePdf, deflate, png, crc32, tokens, breakLines, layoutPage, classify, Font, parseCMap, glyphUni, tokenizeContent, interpretPage, latin1, bytesOf, concat, inflate, md5, rc4, AES, sha256, sha512, Name, N, Ref, Str, Dict, Stream, Op, Lexer, parseObj, PdfDoc, isName, num};
root.PdfJa = PdfJa;
if (typeof module !== 'undefined' && module.exports) module.exports = PdfJa;
})(typeof globalThis !== 'undefined' ? globalThis : this);
