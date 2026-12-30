/**
 * Is this a picture of the real thing, or of a screen or a printed picture? (2026-12-30, the user: "Block completely",
 * "Please capture the real picture.") Two pictures are taken, the second about one step aside:
 *
 * 1. Corners of the first picture are found again in the second.
 * 2. Flat surfaces are looked for among them (RANSAC) and each is followed over the whole picture.
 * 3. A screen or a print is ONE flat surface, close by: the step is large against its distance and nothing inside its outline
 *    stands out of it. A machine or a room has parts nearer and further away.
 * 4. A cut of the middle at full resolution is searched for a screen's pixels. The waves they make with the camera's own pixels
 *    change between the two pictures; a mesh or tiles keep their pattern.
 *
 * What it cannot tell: a real flat thing (notice board, plain wall) from a print of the same size at the same distance. That is
 * "unsure" and the person is asked to step back, so that the room around it is seen; it is never called a screen by that alone.
 *
 * Plain arithmetic on two small grey pictures: no library, no network. Measured on drawn scenes only
 * (`__tests__/realPicture.test.ts`); the limits need a trial on real phones.
 */
import type { NativeGreyPicture } from '../native/NativeZedDevice';

export type GreyPicture = {
  width: number;
  height: number;
  data: Uint8Array;
  /** The lens as a 35 mm focal length (EXIF); 26 when the phone does not say. */
  focal35?: number;
  /** A square cut of the middle at full resolution. */
  detail?: Uint8Array | null;
  detailSize?: number;
};

/** Every limit of the check. "Drawn scenes" are those of `__tests__/helpers/twoViews.ts`, seeds 1 to 12. */
export const REAL_LIMITS = {
  // ----- Finding the same corners in both pictures -----
  /** Corners used of the first and the second picture: more cost time (their product is compared) and found nothing new. */
  corners: 340,
  cornersSecond: 560,
  /** The weakest corner used (Shi-Tomasi, grey levels squared): twice what the noise of a phone picture gives. */
  minCorner: 60,
  /** Lowe's ratio test; he gives 0.8. Looser, as the planes sort out the wrong pairs. */
  ratio: 0.88,
  /** With fewer pairs nothing is said: a plane takes 4 and chance gives up to about 10. */
  minMatches: 14,
  /** Below this many corners in a picture there is too little to see (a dark or blurred picture had 0 to 50). */
  fewCorners: 60,
  /** Average brightness below which the place is dark (dark rooms were 13 to 23, a dim room with a lit screen 46 and more). */
  dark: 40,
  // ----- Following a flat surface -----
  /** Flat surfaces looked for: a screen in front of a detailed wall was the second or third. */
  planes: 4,
  /** Grey variance a patch needs to be recognised at all. */
  minPatch: 6,
  /** Likeness (-1 to 1) from which a patch counts as found again; other patches gave below 0.6. */
  follow: 0.75,
  /** Pixels a corner may be off the surface: a share of the shift the step makes (a sheet in the hand bends a little). */
  flatTolerance: 0.012,
  minTolerance: 1.5,
  maxTolerance: 4,
  // ----- The movement, as a share of the distance -----
  /** Below this the pictures are "not moved": a held phone turned on the spot gave up to 0.10 on something at arm's length. */
  leastMove: 0.1,
  /** For a name plate the relief is not judged, so less is enough; not moved at all gave up to 0.06. */
  leastMoveLabel: 0.08,
  /** A clean flat surface this near is a screen or a print: a step of 0.6 m at less than 1 m. Notice boards stayed below 0.56. */
  near: 0.6,
  /** With another sign (the things around are far behind it) from here. */
  nearWithGap: 0.3,
  // ----- What is a sheet -----
  /** Seen along its surface it is a floor or a table top, not a sheet held up (1 faces the camera). */
  facing: 0.45,
  /** The least share of the picture it fills, and the least corners inside it: smaller is a poster or a machine's side. */
  sheetArea: 0.12,
  sheetCorners: 25,
  /** Too few corners to call it a sheet, enough to doubt: a blurred print in the hand had 21. */
  doubtCorners: 12,
  /** Share of the corners inside its outline that lie on it: screens and prints 0.96 to 1.00, machines and cabinets below 0.90. */
  sheetClean: 0.94,
  /** From here a surface is flat enough to need things around it that are clearly nearer or further. */
  mostlyFlat: 0.72,
  /** Typical distance of its corners from it, pixels, and the share of the step's shift allowed for bent paper. */
  sheetRough: 0.5,
  sheetRoughShare: 0.84,
  /** Things more than 2.6 times as far as the sheet: this many, and twice as many as those about as far, are a gap behind it. */
  gapPoints: 6,
  /** Things beside a sheet, about as far away, that show a real room around it. */
  besideSheet: 8,
  beside: 5,
  /**
   * Corners off the main surface that agree on one camera movement: this many are depth. 8 accepted a few screens and prints
   * of which too little was recognised (they had 8 to 13); most real places have 20 and more.
   */
  depthPoints: 14,
  // ----- A screen's pixels -----
  /** The slowest pattern looked for, waves per pixel: slower ones are things in the picture. */
  slowestPattern: 0.09,
  /** How far a pattern stands out of its surroundings to be one, and to be found again in the other picture. */
  pattern: 100,
  patternThere: 25,
  /** On a flat surface it blocks an acceptance from here (notice boards up to 342, one of 24; most screens over 1000). */
  patternOnSheet: 300,
  /**
   * Anywhere, flat surface found or not, it blocks an acceptance from here (real places up to 985, half of the screens over
   * 3000). Added after the first hold-out run, where a dark photo on a phone screen gave no clear surface and was accepted.
   */
  patternAnywhere: 3000,
  /** On a name plate in both pictures it is a screen or a coarse print (plates stayed below 70, wire mesh below 1000). */
  patternOnLabel: 1000,
};
const L = REAL_LIMITS;

type Level = { w: number; h: number; scale: number; g: Uint8Array; gx: Int16Array; gy: Int16Array };
type Corners = { n: number; x: Float32Array; y: Float32Array; level: Uint8Array; desc: Uint8Array; code: Int32Array };

/** Half-width of the descriptor's square and the border kept free around a corner. */
const HALF = 8;
const BORDER = HALF + 2;

function smooth(src: Uint8Array, w: number, h: number): Uint8Array {
  const t = new Uint16Array(w * h);
  const o = new Uint8Array(w * h);
  for (let y = 0; y < h; y++) {
    const r = y * w;
    t[r] = src[r]! * 4;
    t[r + w - 1] = src[r + w - 1]! * 4;
    let a = src[r]!, b = src[r + 1]!;
    for (let x = 1; x < w - 1; x++) {
      const c = src[r + x + 1]!;
      t[r + x] = a + 2 * b + c;
      a = b;
      b = c;
    }
  }
  for (let x = 0; x < w; x++) {
    o[x] = t[x]! >> 2;
    o[(h - 1) * w + x] = t[(h - 1) * w + x]! >> 2;
  }
  for (let i = w; i < (h - 1) * w; i++) o[i] = (t[i - w]! + 2 * t[i]! + t[i + w]! + 8) >> 4;
  return o;
}

function shrink(src: Uint8Array, w: number, h: number, k: number): { g: Uint8Array; w: number; h: number } {
  const W = Math.floor(w / k), H = Math.floor(h / k);
  const g = new Uint8Array(W * H);
  for (let y = 0; y < H; y++) {
    const sy = (y + 0.5) * k - 0.5, iy = Math.min(h - 2, Math.floor(sy)), fy = sy - iy;
    for (let x = 0; x < W; x++) {
      const sx = (x + 0.5) * k - 0.5, ix = Math.min(w - 2, sx | 0), fx = sx - ix, i = iy * w + ix;
      g[y * W + x] = (src[i]! * (1 - fx) + src[i + 1]! * fx) * (1 - fy) + (src[i + w]! * (1 - fx) + src[i + w + 1]! * fx) * fy + 0.5;
    }
  }
  return { g, w: W, h: H };
}

function slopes(g: Uint8Array, w: number, h: number, scale: number): Level {
  const gx = new Int16Array(w * h), gy = new Int16Array(w * h);
  for (let y = 1; y < h - 1; y++) for (let i = y * w + 1, e = y * w + w - 1; i < e; i++) {
    gx[i] = g[i + 1]! - g[i - 1]!;
    gy[i] = g[i + w]! - g[i - w]!;
  }
  return { w, h, scale, g, gx, gy };
}

function levelsOf(p: GreyPicture): Level[] {
  const s0 = smooth(p.data, p.width, p.height);
  const out = [slopes(s0, p.width, p.height, 1)];
  let g = s0, w = p.width, h = p.height;
  for (let i = 1; i < 3; i++) {
    const r = shrink(smooth(g, w, h), w, h, 1.5);
    g = r.g; w = r.w; h = r.h;
    out.push(slopes(g, w, h, Math.pow(1.5, i)));
  }
  return out;
}

/** The smaller eigenvalue of the 5 x 5 gradient matrix at every pixel (Shi and Tomasi's corner measure). */
function cornerStrength(l: Level): Float32Array {
  const { w, h, gx, gy } = l;
  const n = w * h;
  const cxx = new Float32Array(n), cyy = new Float32Array(n), cxy = new Float32Array(n), out = new Float32Array(n);
  // Running sums over 5 pixels along the rows, then down the columns.
  for (let y = 0; y < h; y++) {
    let a = 0, b = 0, c = 0;
    const r = y * w;
    for (let x = 0; x < w; x++) {
      const i = r + x, X = gx[i]!, Y = gy[i]!;
      a += X * X; b += Y * Y; c += X * Y;
      if (x >= 5) {
        const p = gx[i - 5]!, q = gy[i - 5]!;
        a -= p * p; b -= q * q; c -= p * q;
      }
      if (x >= 2) { cxx[i - 2] = a; cyy[i - 2] = b; cxy[i - 2] = c; }
    }
  }
  const sa = new Float32Array(w), sb = new Float32Array(w), sc = new Float32Array(w);
  for (let y = 0; y < h; y++) {
    const r = y * w, old = r - 5 * w, mid = r - 2 * w;
    for (let x = 0; x < w; x++) {
      let a = sa[x]! + cxx[r + x]!, b = sb[x]! + cyy[r + x]!, c = sc[x]! + cxy[r + x]!;
      if (y >= 5) { a -= cxx[old + x]!; b -= cyy[old + x]!; c -= cxy[old + x]!; }
      sa[x] = a; sb[x] = b; sc[x] = c;
      if (y >= 4) {
        const d = a - b;
        out[mid + x] = (a + b - Math.sqrt(d * d + 4 * c * c)) / 50;
      }
    }
  }
  return out;
}

function findCorners(levels: Level[], want: number): Corners {
  const xs: number[] = [], ys: number[] = [], ls: number[] = [];
  const share = [0.56, 0.28, 0.16];
  for (let li = 0; li < levels.length; li++) {
    const l = levels[li]!, s = cornerStrength(l), { w, h } = l;
    // The strongest few of every square, so that one busy corner of the picture does not take them all.
    const cell = li === 0 ? 20 : li === 1 ? 18 : 16;
    const nx = Math.max(1, Math.round((w - 2 * BORDER) / cell)), ny = Math.max(1, Math.round((h - 2 * BORDER) / cell));
    const per = Math.max(1, Math.ceil((want * share[li]!) / (nx * ny)));
    const found: { x: number; y: number; s: number }[] = [];
    for (let cy = 0; cy < ny; cy++) for (let cx = 0; cx < nx; cx++) {
      const x0 = BORDER + Math.floor((cx * (w - 2 * BORDER)) / nx), x1 = BORDER + Math.floor(((cx + 1) * (w - 2 * BORDER)) / nx);
      const y0 = BORDER + Math.floor((cy * (h - 2 * BORDER)) / ny), y1 = BORDER + Math.floor(((cy + 1) * (h - 2 * BORDER)) / ny);
      const top: { x: number; y: number; s: number }[] = [];
      for (let y = y0; y < y1; y++) for (let x = x0; x < x1; x++) {
        const i = y * w + x, v = s[i]!;
        if (v < L.minCorner || (top.length === per && v <= top[per - 1]!.s)) continue;
        if (v < s[i - 1]! || v <= s[i + 1]! || v < s[i - w]! || v <= s[i + w]! || v < s[i - w - 1]! || v <= s[i + w + 1]! || v < s[i - w + 1]! || v <= s[i + w - 1]!) continue;
        let k = top.length;
        while (k > 0 && top[k - 1]!.s < v) k--;
        top.splice(k, 0, { x, y, s: v });
        if (top.length > per) top.pop();
      }
      for (const t of top) found.push(t);
    }
    found.sort((a, b) => b.s - a.s);
    for (const c of found.slice(0, Math.round(want * share[li]!))) { xs.push(c.x); ys.push(c.y); ls.push(li); }
  }
  const n = xs.length;
  const out: Corners = { n, x: new Float32Array(n), y: new Float32Array(n), level: new Uint8Array(n), desc: new Uint8Array(n * 128), code: new Int32Array(n * 4) };
  const cells = new Float32Array(128);
  for (let k = 0; k < n; k++) {
    const l = levels[ls[k]!]!;
    out.x[k] = (xs[k]! + 0.5) * l.scale - 0.5;
    out.y[k] = (ys[k]! + 0.5) * l.scale - 0.5;
    out.level[k] = ls[k]!;
    describe(l, xs[k]!, ys[k]!, cells, out, k);
  }
  return out;
}

/** 4 x 4 squares of 4 x 4 pixels, each the gradient split over eight directions (as SIFT, not turned: the phone is held upright). */
function describe(l: Level, x: number, y: number, cells: Float32Array, out: Corners, k: number): void {
  cells.fill(0);
  const { gx, gy, w } = l;
  for (let j = 0; j < 16; j++) {
    const cj = (j >> 2) * 32, row = (y - HALF + j) * w + x - HALF, dj = j < 8 ? j + 1 : 16 - j;
    for (let i = 0; i < 16; i++) {
      const X = gx[row + i]!, Y = gy[row + i]!;
      if (X === 0 && Y === 0) continue;
      const ax = X < 0 ? -X : X, ay = Y < 0 ? -Y : Y;
      const di = i < 8 ? i + 1 : 16 - i;
      const weight = (di + 3) * (dj + 3);
      const c = cj + (i >> 2) * 8;
      // A gradient is the sum of its two neighbouring directions out of eight.
      const axis = ax > ay ? (X > 0 ? 0 : 4) : Y > 0 ? 2 : 6;
      const diagonal = X > 0 ? (Y > 0 ? 1 : 7) : Y > 0 ? 3 : 5;
      const small = ax > ay ? ay : ax, big = ax > ay ? ax : ay;
      cells[c + axis]! += (big - small) * weight;
      cells[c + diagonal]! += small * 1.4142 * weight;
    }
  }
  let sum = 0;
  for (let i = 0; i < 128; i++) sum += cells[i]! * cells[i]!;
  // Unit length, large values cut (a reflection must not decide), unit length again.
  const cut = 0.22 * Math.sqrt(sum);
  sum = 0;
  let mean = 0;
  for (let i = 0; i < 128; i++) {
    const v = cells[i]! > cut ? cut : cells[i]!;
    cells[i] = v;
    sum += v * v;
    mean += v;
  }
  mean /= 128;
  const f = 512 / Math.sqrt(sum || 1);
  const o = k * 128;
  for (let i = 0; i < 128; i++) {
    const v = cells[i]!;
    const q = v * f;
    out.desc[o + i] = q > 255 ? 255 : q;
    if (v > mean * 0.8) out.code[k * 4 + (i >> 5)]! |= 1 << (i & 31);
  }
}

function bits(v: number): number {
  v = v - ((v >>> 1) & 0x55555555);
  v = (v & 0x33333333) + ((v >>> 2) & 0x33333333);
  return (((v + (v >>> 4)) & 0x0f0f0f0f) * 0x01010101) >>> 24;
}

type Matches = { n: number; ax: Float32Array; ay: Float32Array; bx: Float32Array; by: Float32Array; a: Int32Array };

function match(a: Corners, b: Corners): Matches {
  const KEEP = 4;
  const owner = new Int32Array(b.n).fill(-1), ownerD = new Float32Array(b.n);
  const chosen = new Int32Array(a.n).fill(-1);
  const top = new Int32Array(KEEP), topD = new Int32Array(KEEP);
  for (let i = 0; i < a.n; i++) {
    topD.fill(999);
    const c0 = a.code[i * 4]!, c1 = a.code[i * 4 + 1]!, c2 = a.code[i * 4 + 2]!, c3 = a.code[i * 4 + 3]!;
    let worst = 999;
    for (let j = 0, q = 0; j < b.n; j++, q += 4) {
      let d = bits(c0 ^ b.code[q]!) + bits(c1 ^ b.code[q + 1]!);
      if (d >= worst) continue;
      d += bits(c2 ^ b.code[q + 2]!) + bits(c3 ^ b.code[q + 3]!);
      if (d >= worst) continue;
      let k = KEEP - 1;
      while (k > 0 && topD[k - 1]! > d) { topD[k] = topD[k - 1]!; top[k] = top[k - 1]!; k--; }
      topD[k] = d; top[k] = j;
      worst = topD[KEEP - 1]!;
    }
    let best = 1e9, second = 1e9, bj = -1;
    for (let k = 0; k < KEEP; k++) {
      if (topD[k] === 999) break;
      const j = top[k]!;
      let s = 0;
      for (let t = 0, p = i * 128, q = j * 128; t < 128; t++) { const v = a.desc[p + t]! - b.desc[q + t]!; s += v * v; }
      if (s < best) {
        if (bj >= 0 && Math.abs(b.x[bj]! - b.x[j]!) + Math.abs(b.y[bj]! - b.y[j]!) > 6) second = best;
        best = s; bj = j;
      } else if (s < second && Math.abs(b.x[bj]! - b.x[j]!) + Math.abs(b.y[bj]! - b.y[j]!) > 6) second = s;
    }
    if (bj < 0 || best > L.ratio * L.ratio * second || best > 130000) continue;
    const o = owner[bj]!;
    if (o >= 0) {
      if (ownerD[bj]! <= best) continue;
      chosen[o] = -1;
    }
    owner[bj] = i; ownerD[bj] = best; chosen[i] = bj;
  }
  let n = 0;
  for (let i = 0; i < a.n; i++) if (chosen[i]! >= 0) n++;
  const m: Matches = { n, ax: new Float32Array(n), ay: new Float32Array(n), bx: new Float32Array(n), by: new Float32Array(n), a: new Int32Array(n) };
  for (let i = 0, k = 0; i < a.n; i++) {
    const j = chosen[i]!;
    if (j < 0) continue;
    m.a[k] = i; m.ax[k] = a.x[i]!; m.ay[k] = a.y[i]!; m.bx[k] = b.x[j]!; m.by[k] = b.y[j]!;
    k++;
  }
  return m;
}

// ---- Planes ----------------------------------------------------------------------------------------------------

/** The map of a plane from the first picture to the second; coordinates run from the picture's middle, in focal lengths. */
type Map3 = Float64Array;

/** Solves the 8 x 8 system a h = b kept as 8 x 9; null when it has no single answer. */
function solve8(a: Float64Array): Map3 | null {
  for (let c = 0; c < 8; c++) {
    let p = c;
    for (let r = c + 1; r < 8; r++) if (Math.abs(a[r * 9 + c]!) > Math.abs(a[p * 9 + c]!)) p = r;
    if (Math.abs(a[p * 9 + c]!) < 1e-10) return null;
    if (p !== c) for (let k = c; k < 9; k++) { const t = a[c * 9 + k]!; a[c * 9 + k] = a[p * 9 + k]!; a[p * 9 + k] = t; }
    for (let r = c + 1; r < 8; r++) {
      const f = a[r * 9 + c]! / a[c * 9 + c]!;
      if (f !== 0) for (let k = c; k < 9; k++) a[r * 9 + k]! -= f * a[c * 9 + k]!;
    }
  }
  const h = new Float64Array(9);
  h[8] = 1;
  for (let r = 7; r >= 0; r--) {
    let s = a[r * 9 + 8]!;
    for (let k = r + 1; k < 8; k++) s -= a[r * 9 + k]! * h[k]!;
    h[r] = s / a[r * 9 + r]!;
  }
  return h;
}

/** The best map for these pairs (least squares); `w` 0 leaves a pair out. */
function fitPlane(n: number, ax: Float32Array, ay: Float32Array, bx: Float32Array, by: Float32Array, w: Float32Array | null): Map3 | null {
  const a = new Float64Array(72);
  const e = new Float64Array(9);
  const put = (weight: number) => {
    for (let r = 0; r < 8; r++) {
      const v = e[r]! * weight;
      if (v !== 0) for (let c = r; c < 9; c++) a[r * 9 + c]! += v * e[c]!;
    }
  };
  for (let i = 0; i < n; i++) {
    const wi = w ? w[i]! : 1;
    if (wi === 0) continue;
    const x = ax[i]!, y = ay[i]!, u = bx[i]!, v = by[i]!;
    e[0] = x; e[1] = y; e[2] = 1; e[3] = 0; e[4] = 0; e[5] = 0; e[6] = -x * u; e[7] = -y * u; e[8] = u;
    put(wi);
    e[0] = 0; e[1] = 0; e[2] = 0; e[3] = x; e[4] = y; e[5] = 1; e[6] = -x * v; e[7] = -y * v; e[8] = v;
    put(wi);
  }
  for (let r = 1; r < 8; r++) for (let c = 0; c < r; c++) a[r * 9 + c] = a[c * 9 + r]!;
  return solve8(a);
}

/** A repeatable sequence: the same two pictures always give the same answer. */
function sequence(seed: number): () => number {
  let s = seed;
  return () => {
    s = (Math.imul(s, 1103515245) + 12345) & 0x7fffffff;
    return (s >>> 8) / 0x800000;
  };
}

/** Turns a plane inside out or upside down: no camera sees that. */
function sane(h: Map3): boolean {
  const det = h[0]! * h[4]! - h[1]! * h[3]!;
  return det > 0.08 && det < 12 && h[0]! > 0.1 && h[4]! > 0.1;
}

function ransac(m: Matches, use: Uint8Array, tol: number, rounds: number, rnd: () => number): { h: Map3; count: number } | null {
  const idx: number[] = [];
  for (let i = 0; i < m.n; i++) if (use[i]) idx.push(i);
  const n = idx.length;
  if (n < 8) return null;
  const sx = new Float32Array(4), sy = new Float32Array(4), tx = new Float32Array(4), ty = new Float32Array(4);
  let best: Map3 | null = null, most = 0;
  const t2 = tol * tol;
  const w = new Float32Array(m.n);
  const count = (h: Map3, mark: boolean) => {
    let c = 0;
    const h0 = h[0]!, h1 = h[1]!, h2 = h[2]!, h3 = h[3]!, h4 = h[4]!, h5 = h[5]!, h6 = h[6]!, h7 = h[7]!;
    for (let k = 0; k < n; k++) {
      const i = idx[k]!, x = m.ax[i]!, y = m.ay[i]!;
      const d = h6 * x + h7 * y + 1;
      const ex = (h0 * x + h1 * y + h2) / d - m.bx[i]!, ey = (h3 * x + h4 * y + h5) / d - m.by[i]!;
      const ok = d > 0.1 && ex * ex + ey * ey < t2;
      if (ok) c++;
      if (mark) w[i] = ok ? 1 : 0;
    }
    return c;
  };
  for (let it = 0; it < rounds; it++) {
    const first = idx[Math.floor(rnd() * n)]!;
    sx[0] = m.ax[first]!; sy[0] = m.ay[first]!; tx[0] = m.bx[first]!; ty[0] = m.by[first]!;
    // Every other try takes four neighbours: a plane that fills only a part of the picture is found sooner so.
    const near = it & 1 ? 0.35 : 9;
    let k = 1;
    for (let tries = 0; k < 4 && tries < 30; tries++) {
      const i = idx[Math.floor(rnd() * n)]!;
      const x = m.ax[i]!, y = m.ay[i]!;
      if (Math.abs(x - sx[0]!) > near || Math.abs(y - sy[0]!) > near) continue;
      let apart = true;
      for (let q = 0; q < k; q++) if (Math.abs(x - sx[q]!) + Math.abs(y - sy[q]!) < 0.05) apart = false;
      if (!apart) continue;
      sx[k] = x; sy[k] = y; tx[k] = m.bx[i]!; ty[k] = m.by[i]!;
      k++;
    }
    if (k < 4) continue;
    const h = fitExact(sx, sy, tx, ty);
    if (!h || !sane(h)) continue;
    const c = count(h, false);
    if (c > most) {
      most = c;
      best = h;
      // The pairs that agree give a better plane, which more pairs agree with.
      for (let q = 0; q < 2; q++) {
        count(best, true);
        const f = fitPlane(m.n, m.ax, m.ay, m.bx, m.by, w);
        if (!f || !sane(f)) break;
        const cf = count(f, false);
        if (cf < most) break;
        most = cf;
        best = f;
      }
    }
  }
  return best && most >= 8 ? { h: best, count: most } : null;
}

const exact = new Float64Array(72);
function fitExact(sx: Float32Array, sy: Float32Array, tx: Float32Array, ty: Float32Array): Map3 | null {
  exact.fill(0);
  for (let i = 0; i < 4; i++) {
    const x = sx[i]!, y = sy[i]!, u = tx[i]!, v = ty[i]!, p = i * 18, q = p + 9;
    exact[p] = x; exact[p + 1] = y; exact[p + 2] = 1; exact[p + 6] = -x * u; exact[p + 7] = -y * u; exact[p + 8] = u;
    exact[q + 3] = x; exact[q + 4] = y; exact[q + 5] = 1; exact[q + 6] = -x * v; exact[q + 7] = -y * v; exact[q + 8] = v;
  }
  return solve8(exact);
}

/**
 * How far the camera moved against the plane's distance (0 = it only turned, 0.5 = half the distance): a plane's map is
 * R + t nT / d, and the difference of its largest and smallest singular values against the middle one is the length of t / d.
 */
function movedShare(h: Map3): number {
  // H^T H, its eigenvalues in closed form (symmetric 3 x 3).
  const g = (i: number, j: number) => h[i]! * h[j]! + h[i + 3]! * h[j + 3]! + h[i + 6]! * h[j + 6]!;
  const a = g(0, 0), b = g(1, 1), c = g(2, 2), d = g(0, 1), e = g(1, 2), f = g(0, 2);
  const q = (a + b + c) / 3;
  const p2 = (a - q) ** 2 + (b - q) ** 2 + (c - q) ** 2 + 2 * (d * d + e * e + f * f);
  const p = Math.sqrt(p2 / 6);
  if (p < 1e-12) return 0;
  const A = (a - q) / p, B = (b - q) / p, C = (c - q) / p, D = d / p, E = e / p, F = f / p;
  const r = (A * (B * C - E * E) - D * (D * C - E * F) + F * (D * E - B * F)) / 2;
  const phi = Math.acos(Math.max(-1, Math.min(1, r))) / 3;
  const l1 = q + 2 * p * Math.cos(phi), l3 = q + 2 * p * Math.cos(phi + (2 * Math.PI) / 3), l2 = 3 * q - l1 - l3;
  return (Math.sqrt(Math.max(0, l1)) - Math.sqrt(Math.max(0, l3))) / Math.sqrt(Math.max(1e-12, l2));
}

// ---- Following a plane over the whole picture ----------------------------------------------------------------------

const PATCH = 5; // an 11 x 11 patch
const WIN = new Float32Array(23 * 23);
const HERE = new Float32Array(121);
const LIKE = new Float32Array(15 * 15);

/**
 * The patch around the corner (x, y) of the first picture looked for in the second, bent as the map bends it there, at most
 * `reach` pixels around the place the map gives. Into `res`: the likeness (-1 to 1), how far off the place it was found, and
 * the place itself (second picture's pixels). False: not in the second picture, or nothing to see there.
 */
function follow(as: readonly Level[], b: Level, h: Map3, fa: number, fb: number, x: number, y: number, reach: number, res: Float64Array): boolean {
  const X = (x - as[0]!.w / 2 + 0.5) / fa, Y = (y - as[0]!.h / 2 + 0.5) / fa;
  const d = h[6]! * X + h[7]! * Y + 1;
  if (d < 0.1) return false;
  const U = (h[0]! * X + h[1]! * Y + h[2]!) / d, V = (h[3]! * X + h[4]! * Y + h[5]!) / d;
  const u = U * fb + b.w / 2 - 0.5, v = V * fb + b.h / 2 - 0.5;
  if (u < 0 || v < 0 || u >= b.w || v >= b.h) return false;
  const k = fb / fa;
  let xx = ((h[0]! - U * h[6]!) / d) * k, xy = ((h[1]! - U * h[7]!) / d) * k, yx = ((h[3]! - V * h[6]!) / d) * k, yy = ((h[4]! - V * h[7]!) / d) * k;
  // Seen much smaller in the second picture (turned away): compared on a coarser first picture, which has as little detail.
  const li = xx * yy - xy * yx < 0.6 ? 1 : 0;
  const a = as[li]!, sc = a.scale;
  xx *= sc; xy *= sc; yx *= sc; yy *= sc;
  const lx = (x + 0.5) / sc - 0.5, ly = (y + 0.5) / sc - 0.5;
  const ix = Math.round(lx), iy = Math.round(ly);
  if (ix < PATCH || iy < PATCH || ix >= a.w - PATCH || iy >= a.h - PATCH) return false;
  const R = PATCH + reach, S = 2 * R + 1;
  const spanX = R * (Math.abs(xx) + Math.abs(xy)) + 2, spanY = R * (Math.abs(yx) + Math.abs(yy)) + 2;
  if (u - spanX < 0 || v - spanY < 0 || u + spanX >= b.w - 1 || v + spanY >= b.h - 1) return false;
  const P = 2 * PATCH + 1, N = P * P;
  let ma = 0;
  for (let j = 0, q = 0; j < P; j++) for (let i = 0, o = (iy - PATCH + j) * a.w + ix - PATCH; i < P; i++, q++, o++) { const g = a.g[o]!; HERE[q] = g; ma += g; }
  ma /= N;
  let va = 0;
  for (let q = 0; q < N; q++) { const g = HERE[q]! - ma; HERE[q] = g; va += g * g; }
  if (va < N * L.minPatch) return false;
  // The second picture's surroundings, straightened to the first picture's shape.
  const bw = b.w, bg = b.g;
  const ox = u + (ix - lx) * xx + (iy - ly) * xy, oy = v + (ix - lx) * yx + (iy - ly) * yy;
  for (let j = 0, q = 0; j < S; j++) {
    let px = ox - R * xx + (j - R) * xy, py = oy - R * yx + (j - R) * yy;
    for (let i = 0; i < S; i++, q++) {
      const qx = px | 0, qy = py | 0, fx = px - qx, fy = py - qy, o = qy * bw + qx;
      WIN[q] = (bg[o]! * (1 - fx) + bg[o + 1]! * fx) * (1 - fy) + (bg[o + bw]! * (1 - fx) + bg[o + bw + 1]! * fx) * fy;
      px += xx; py += yx;
    }
  }
  const W = 2 * reach + 1;
  LIKE.fill(-2, 0, W * W);
  const like = (i: number, j: number): number => {
    const at = j * W + i;
    if (LIKE[at]! > -2) return LIKE[at]!;
    let s = 0, sb = 0, sbb = 0;
    for (let q = 0, t = 0; q < P; q++) for (let o = (j + q) * S + i, e = o + P; o < e; o++, t++) { const g = WIN[o]!; s += HERE[t]! * g; sb += g; sbb += g * g; }
    const vb = sbb - (sb * sb) / N;
    return (LIKE[at] = vb > N * 0.5 ? s / Math.sqrt(va * vb) : -1);
  };
  // Every second place first, then its neighbours.
  let best = -2, bi = reach, bj = reach;
  for (let j = reach & 1; j < W; j += 2) for (let i = reach & 1; i < W; i += 2) { const c = like(i, j); if (c > best) { best = c; bi = i; bj = j; } }
  for (let turn = 0; turn < 2; turn++) {
    const ci = bi, cj = bj;
    for (let j = Math.max(0, cj - 1); j <= Math.min(W - 1, cj + 1); j++) for (let i = Math.max(0, ci - 1); i <= Math.min(W - 1, ci + 1); i++) { const c = like(i, j); if (c > best) { best = c; bi = i; bj = j; } }
    if (ci === bi && cj === bj) break;
  }
  let dx = 0, dy = 0;
  if (bi > 0 && bi < W - 1) { const l = like(bi - 1, bj), r = like(bi + 1, bj), q = l + r - 2 * best; if (q < -1e-6) dx = (l - r) / (2 * q); }
  if (bj > 0 && bj < W - 1) { const l = like(bi, bj - 1), r = like(bi, bj + 1), q = l + r - 2 * best; if (q < -1e-6) dy = (l - r) / (2 * q); }
  const mx = bi - reach + dx, my = bj - reach + dy;
  res[0] = best;
  res[1] = mx * xx + my * xy;
  res[2] = mx * yx + my * yy;
  res[3] = u;
  res[4] = v;
  return true;
}

export type Plane = {
  /** The camera's movement as a share of the plane's distance. */
  moved: number;
  /** Corners that lie on it. */
  on: number;
  /** Of the corners inside its outline: on it, and not on it. */
  inOn: number;
  inBad: number;
  /** Its outline's share of the picture. */
  outline: number;
  /** How far its corners typically are from it, in pixels. */
  rough: number;
  /** Matched corners off it that agree on one camera movement: clearly nearer, about as far, further, much further away. */
  nearer: number;
  similar: number;
  further: number;
  muchFurther: number;
  off: number;
  /** 1: faces the camera, 0: seen along its surface (a floor). */
  facing: number;
  /** How a small shift in the middle of the first picture shows in the second (2 x 2). */
  bend: number[];
};
export type Measured = { corners: number; matches: number; planes: Plane[] };
export type Debug = { x: Float32Array; y: Float32Array; labels: Uint8Array[] };

export function measure(first: GreyPicture, second: GreyPicture, debug?: (d: Debug) => void): Measured {
  const la = levelsOf(first), lb = levelsOf(second);
  const A = la[0]!, B = lb[0]!;
  const fa = focalOf(first), fb = focalOf(second);
  const a = findCorners(la, L.corners), b = findCorners(lb, L.cornersSecond);
  const m = match(a, b);
  const out: Measured = { corners: Math.min(a.n, b.n), matches: m.n, planes: [] };
  // From the picture's middle, in focal lengths.
  for (let i = 0; i < m.n; i++) {
    m.ax[i] = (m.ax[i]! - A.w / 2 + 0.5) / fa; m.ay[i] = (m.ay[i]! - A.h / 2 + 0.5) / fa;
    m.bx[i] = (m.bx[i]! - B.w / 2 + 0.5) / fb; m.by[i] = (m.by[i]! - B.h / 2 + 0.5) / fb;
  }
  const n = a.n;
  const X = new Float32Array(n), Y = new Float32Array(n), U = new Float32Array(n), V = new Float32Array(n), w = new Float32Array(n), err = new Float32Array(n);
  for (let i = 0; i < n; i++) { X[i] = (a.x[i]! - A.w / 2 + 0.5) / fa; Y[i] = (a.y[i]! - A.h / 2 + 0.5) / fa; }
  const rnd = sequence(12345);
  const free = new Uint8Array(m.n).fill(1);
  const res = new Float64Array(5);
  const labels: Uint8Array[] = [];
  for (let k = 0; k < L.planes; k++) {
    const r = ransac(m, free, 3 / fb, k === 0 ? 260 : 160, rnd);
    if (!r) break;
    let h = r.h, tol = 2;
    const label = new Uint8Array(n); // 0 not in both pictures, 1 on the plane, 2 not on it
    let on = 0;
    for (let round = 0; round < 3; round++) {
      tol = Math.max(L.minTolerance, Math.min(L.maxTolerance, L.flatTolerance * fb * movedShare(h)));
      const reach = Math.ceil(tol);
      on = 0;
      for (let i = 0; i < n; i++) {
        w[i] = 0; label[i] = 0;
        if (!follow(la, B, h, fa, fb, a.x[i]!, a.y[i]!, reach, res)) continue;
        label[i] = 2;
        if (res[0]! < L.follow) continue;
        const e = Math.sqrt(res[1]! * res[1]! + res[2]! * res[2]!);
        if (e > tol) continue;
        U[i] = (res[3]! + res[1]! - B.w / 2 + 0.5) / fb; V[i] = (res[4]! + res[2]! - B.h / 2 + 0.5) / fb;
        label[i] = 1; err[i] = e; w[i] = 1 / (0.3 + e);
        on++;
      }
      if (round === 2 || on < 8) break;
      const f = fitPlane(n, X, Y, U, V, w);
      if (!f || !sane(f)) break;
      h = f;
    }
    // The next plane is looked for among the pairs this one leaves.
    let left = 0;
    for (let i = 0; i < m.n; i++) {
      if (!free[i]) continue;
      const d = h[6]! * m.ax[i]! + h[7]! * m.ay[i]! + 1;
      const ex = (h[0]! * m.ax[i]! + h[1]! * m.ay[i]! + h[2]!) / d - m.bx[i]!, ey = (h[3]! * m.ax[i]! + h[4]! * m.ay[i]! + h[5]!) / d - m.by[i]!;
      if (label[m.a[i]!] === 1 || Math.sqrt(ex * ex + ey * ey) * fb < 3) free[i] = 0; else left++;
    }
    out.planes.push(judgePlane(h, a, label, err, m, on, tol, fb, fb / fa, A));
    labels.push(label);
    if (left < 10) break;
  }
  debug?.({ x: a.x, y: a.y, labels });
  return out;
}

function focalOf(p: GreyPicture): number {
  const f35 = p.focal35 && p.focal35 > 8 && p.focal35 < 250 ? p.focal35 : 26;
  return (f35 / 43.27) * Math.sqrt(p.width * p.width + p.height * p.height);
}

function judgePlane(h: Map3, a: Corners, label: Uint8Array, err: Float32Array, m: Matches, on: number, tol: number, fb: number, zoom: number, A: Level): Plane {
  const moved = movedShare(h);
  const p: Plane = { moved, on, inOn: 0, inBad: 0, outline: 0, rough: 0, nearer: 0, similar: 0, further: 0, muchFurther: 0, off: 0, facing: 1,
    bend: [h[0]! - h[2]! * h[6]!, h[1]! - h[2]! * h[7]!, h[3]! - h[5]! * h[6]!, h[4]! - h[5]! * h[7]!].map(v => v * zoom) };
  const n = a.n;
  // Points on the plane with company: a single one elsewhere is chance.
  const good: number[] = [];
  const errs: number[] = [];
  for (let i = 0; i < n; i++) {
    if (label[i] !== 1) continue;
    let near = 0, same = 0;
    for (let j = 0; j < n; j++) {
      if (j === i || label[j] === 0) continue;
      const dx = a.x[j]! - a.x[i]!, dy = a.y[j]! - a.y[i]!;
      if (dx < 28 && dx > -28 && dy < 28 && dy > -28) { near++; if (label[j] === 1) same++; }
    }
    if (same >= 2 && same >= near * 0.5) { good.push(i); errs.push(err[i]!); }
  }
  errs.sort((x, y) => x - y);
  p.rough = errs.length ? errs[Math.floor(errs.length * 0.7)]! : 0;
  const hull = outline(good, a.x, a.y);
  let area = 0;
  for (let i = 0; i < hull.length; i++) { const s = hull[i]!, t = hull[(i + 1) % hull.length]!; area += a.x[s]! * a.y[t]! - a.x[t]! * a.y[s]!; }
  p.outline = Math.abs(area) / 2 / (A.w * A.h);
  for (let i = 0; i < n; i++) {
    if (label[i] === 0 || !within(hull, a.x, a.y, a.x[i]!, a.y[i]!, 4)) continue;
    if (label[i] === 1) p.inOn++; else p.inBad++;
  }
  // Matched corners clearly elsewhere than the plane says.
  const off: number[] = [], px: number[] = [], py: number[] = [], du: number[] = [], dv: number[] = [];
  for (let k = 0; k < m.n; k++) {
    if (label[m.a[k]!] === 1) continue;
    const x = m.ax[k]!, y = m.ay[k]!, d = h[6]! * x + h[7]! * y + 1;
    const u = (h[0]! * x + h[1]! * y + h[2]!) / d, v = (h[3]! * x + h[4]! * y + h[5]!) / d;
    const ex = (m.bx[k]! - u) * fb, ey = (m.by[k]! - v) * fb;
    if (d < 0.1 || Math.sqrt(ex * ex + ey * ey) < Math.max(3, 1.3 * tol)) continue;
    off.push(k); px.push(u * fb); py.push(v * fb); du.push(ex); dv.push(ey);
  }
  const agreed = oneMovement(px, py, du, dv);
  p.off = agreed.length;
  if (moved > 0.015) depths(h, m, agreed.map(i => off[i]!), fb, p);
  return p;
}

/** One camera movement moves everything off a plane along lines through one point; the largest group that agrees on one. */
function oneMovement(px: number[], py: number[], u: number[], v: number[]): number[] {
  const n = px.length;
  if (n < 3) return [];
  const rnd = sequence(777);
  let best: number[] = [];
  for (let it = 0; it < 60; it++) {
    const i = Math.floor(rnd() * n), j = Math.floor(rnd() * n);
    if (i === j) continue;
    const li0 = v[i]!, li1 = -u[i]!, li2 = u[i]! * py[i]! - v[i]! * px[i]!, lj0 = v[j]!, lj1 = -u[j]!, lj2 = u[j]! * py[j]! - v[j]! * px[j]!;
    const x = li1 * lj2 - li2 * lj1, y = li2 * lj0 - li0 * lj2, z = li0 * lj1 - li1 * lj0;
    const got: number[] = [];
    for (let k = 0; k < n; k++) {
      const dx = x - z * px[k]!, dy = y - z * py[k]!, len = Math.sqrt(dx * dx + dy * dy);
      if (len > 1e-9 && Math.abs(u[k]! * dy - v[k]! * dx) / len < 1.6) got.push(k);
    }
    if (got.length > best.length) best = got;
  }
  return best;
}

/** How far away the points off a plane are, against the plane: the map split into the camera's turn and its step. */
function depths(h: Map3, m: Matches, points: number[], fb: number, p: Plane): void {
  let best: number[] | null = null, bestErr = Infinity;
  p.facing = 0;
  for (const s of split(h)) {
    const { r, t, n } = s;
    const errs: number[] = [], ratio: number[] = [];
    for (const k of points) {
      const x = m.ax[k]!, y = m.ay[k]!, u = m.bx[k]!, v = m.by[k]!;
      const a0 = r[0]! * x + r[1]! * y + r[2]!, a1 = r[3]! * x + r[4]! * y + r[5]!, a2 = r[6]! * x + r[7]! * y + r[8]!;
      // (u, v) must lie on the line through the step's and the turned point's places.
      const l0 = t[1]! * a2 - t[2]! * a1, l1 = t[2]! * a0 - t[0]! * a2, l2 = t[0]! * a1 - t[1]! * a0;
      errs.push((Math.abs(l0 * u + l1 * v + l2) / Math.sqrt(l0 * l0 + l1 * l1 + 1e-12)) * fb);
      const c0 = v * a2 - a1, c1 = a0 - u * a2, c2 = u * a1 - v * a0, e0 = v * t[2]! - t[1]!, e1 = t[0]! - u * t[2]!, e2 = u * t[1]! - v * t[0]!;
      const z = -(c0 * e0 + c1 * e1 + c2 * e2) / (c0 * c0 + c1 * c1 + c2 * c2 + 1e-9);
      const plane = 1 / (n[0]! * x + n[1]! * y + n[2]!);
      ratio.push(z <= 0 || plane <= 0 ? 99 : z / plane);
    }
    const facing = n[2]! / Math.sqrt(dot3(n, n));
    if (points.length < 3) { p.facing = Math.max(p.facing, facing); continue; }
    const e = [...errs].sort((x, y) => x - y)[Math.floor(errs.length / 2)]!;
    if (e < bestErr) { bestErr = e; best = ratio.filter((_, i) => errs[i]! < 4); p.facing = facing; }
  }
  for (const q of best ?? []) {
    if (q < 0.75) p.nearer++;
    else if (q < 1.6) p.similar++;
    else if (q < 2.6) p.further++;
    else p.muchFurther++;
  }
}

type Split = { r: number[]; t: number[]; n: number[] };
/** The two possible (turn, step / distance, facing) of a plane's map (Faugeras; Ma, Soatto, Kosecka and Sastry, 5.3). */
function split(h: Map3): Split[] {
  const g: number[] = [];
  for (let i = 0; i < 3; i++) for (let j = 0; j < 3; j++) g.push(h[i]! * h[j]! + h[i + 3]! * h[j + 3]! + h[i + 6]! * h[j + 6]!);
  const { values, vectors } = eigen3(g);
  const s2 = Math.sqrt(values[1]!);
  const l1 = values[0]! / values[1]!, l3 = values[2]! / values[1]!;
  if (!(l1 - l3 > 1e-9)) return [];
  const H = Array.from(h, v => v / s2);
  const [v1, v2, v3] = vectors as [number[], number[], number[]];
  const p = Math.sqrt(Math.max(0, 1 - l3) / (l1 - l3)), q = Math.sqrt(Math.max(0, l1 - 1) / (l1 - l3));
  const out: Split[] = [];
  for (const sign of [1, -1]) {
    const u = [0, 1, 2].map(i => p * v1[i]! + sign * q * v3[i]!);
    let n = cross(v2, u);
    const Hv = times(H, v2), Hu = times(H, u), Hn = cross(Hv, Hu);
    // R maps v2, u and n to Hv, Hu and Hv x Hu.
    const r: number[] = [];
    for (let i = 0; i < 3; i++) for (let j = 0; j < 3; j++) r.push(Hv[i]! * v2[j]! + Hu[i]! * u[j]! + Hn[i]! * n[j]!);
    let t = [0, 1, 2].map(i => (H[i * 3]! - r[i * 3]!) * n[0]! + (H[i * 3 + 1]! - r[i * 3 + 1]!) * n[1]! + (H[i * 3 + 2]! - r[i * 3 + 2]!) * n[2]!);
    if (n[2]! < 0) { n = n.map(v => -v); t = t.map(v => -v); }
    out.push({ r, t, n });
  }
  return out;
}
const dot3 = (a: readonly number[], b: readonly number[]) => a[0]! * b[0]! + a[1]! * b[1]! + a[2]! * b[2]!;
const cross = (a: readonly number[], b: readonly number[]) => [a[1]! * b[2]! - a[2]! * b[1]!, a[2]! * b[0]! - a[0]! * b[2]!, a[0]! * b[1]! - a[1]! * b[0]!];
const times = (m: readonly number[], v: readonly number[]) => [0, 1, 2].map(i => m[i * 3]! * v[0]! + m[i * 3 + 1]! * v[1]! + m[i * 3 + 2]! * v[2]!);

/** Eigenvalues (largest first) and vectors of a symmetric 3 x 3 matrix, by Jacobi turns. */
function eigen3(m: number[]): { values: number[]; vectors: number[][] } {
  const a = [...m], v = [1, 0, 0, 0, 1, 0, 0, 0, 1];
  for (let sweep = 0; sweep < 12; sweep++) for (const [p, q] of [[0, 1], [0, 2], [1, 2]] as const) {
    const apq = a[p * 3 + q]!;
    if (Math.abs(apq) < 1e-15) continue;
    const th = (a[q * 4]! - a[p * 4]!) / (2 * apq), t = (th >= 0 ? 1 : -1) / (Math.abs(th) + Math.sqrt(th * th + 1)), c = 1 / Math.sqrt(t * t + 1), s = t * c;
    for (let k = 0; k < 3; k++) { const x = a[k * 3 + p]!, y = a[k * 3 + q]!; a[k * 3 + p] = c * x - s * y; a[k * 3 + q] = s * x + c * y; }
    for (let k = 0; k < 3; k++) { const x = a[p * 3 + k]!, y = a[q * 3 + k]!; a[p * 3 + k] = c * x - s * y; a[q * 3 + k] = s * x + c * y; }
    for (let k = 0; k < 3; k++) { const x = v[k * 3 + p]!, y = v[k * 3 + q]!; v[k * 3 + p] = c * x - s * y; v[k * 3 + q] = s * x + c * y; }
  }
  const order = [0, 1, 2].sort((i, j) => a[j * 4]! - a[i * 4]!);
  return { values: order.map(i => Math.max(1e-12, a[i * 4]!)), vectors: order.map(i => [v[i]!, v[3 + i]!, v[6 + i]!]) };
}

function outline(p: number[], x: Float32Array, y: Float32Array): number[] {
  if (p.length < 3) return p;
  const s = [...p].sort((i, j) => x[i]! - x[j]! || y[i]! - y[j]!);
  const half = (list: number[]) => {
    const o: number[] = [];
    for (const i of list) {
      while (o.length >= 2) {
        const a = o[o.length - 2]!, b = o[o.length - 1]!;
        if ((x[b]! - x[a]!) * (y[i]! - y[a]!) - (y[b]! - y[a]!) * (x[i]! - x[a]!) > 0) break;
        o.pop();
      }
      o.push(i);
    }
    o.pop();
    return o;
  };
  return [...half(s), ...half([...s].reverse())];
}
/** Inside the outline and at least `m` pixels from its edge. */
function within(hull: number[], x: Float32Array, y: Float32Array, px: number, py: number, m: number): boolean {
  if (hull.length < 3) return false;
  for (let i = 0; i < hull.length; i++) {
    const a = hull[i]!, b = hull[(i + 1) % hull.length]!;
    const dx = x[b]! - x[a]!, dy = y[b]! - y[a]!;
    if (dx * (py - y[a]!) - dy * (px - x[a]!) < m * Math.sqrt(dx * dx + dy * dy)) return false;
  }
  return true;
}

// ---- A screen's pixels or a print's dots -----------------------------------------------------------------------------

export type Pattern = { strength: number; u: number; v: number; n: number; power: Float32Array };

/**
 * The strongest single repeating pattern of the full-resolution cut and how far it stands out of its surroundings in the
 * spectrum. Edges make lines through the spectrum's middle and noise is even; a screen's pixels, print dots and the waves they
 * make with the camera's own pixels (moire) make lonely peaks, but so do a wire mesh or a tiled wall.
 */
function repeating(d: Uint8Array | null | undefined, n: number): Pattern | null {
  if (!d || n < 64 || (n & (n - 1)) !== 0 || d.length < n * n) return null;
  const re = new Float32Array(n * n), im = new Float32Array(n * n), win = new Float32Array(n), cos = new Float32Array(n / 2), sin = new Float32Array(n / 2);
  let mean = 0;
  for (let i = 0; i < n * n; i++) mean += d[i]!;
  mean /= n * n;
  for (let i = 0; i < n; i++) win[i] = 0.5 - 0.5 * Math.cos((2 * Math.PI * (i + 0.5)) / n);
  for (let i = 0; i < n / 2; i++) { cos[i] = Math.cos((2 * Math.PI * i) / n); sin[i] = -Math.sin((2 * Math.PI * i) / n); }
  for (let y = 0; y < n; y++) for (let x = 0; x < n; x++) re[y * n + x] = (d[y * n + x]! - mean) * win[x]! * win[y]!;
  for (let y = 0; y < n; y++) fft(re, im, y * n, 1, n, cos, sin);
  for (let x = 0; x < n; x++) fft(re, im, x, n, n, cos, sin);
  for (let i = 0; i < n * n; i++) re[i] = re[i]! * re[i]! + im[i]! * im[i]!;
  const out: Pattern = { strength: 0, u: 0, v: 0, n, power: re };
  const lo = Math.round(n * L.slowestPattern), hi = n / 2 - 9, eighth = n / 8, k = n - 1;
  // Half of the spectrum: the other half is its mirror.
  for (let v = 0; v <= hi; v++) for (let u = v === 0 ? lo : -hi; u <= hi; u++) {
    if (u * u + v * v < lo * lo) continue;
    const c = re[(v & k) * n + (u & k)]!;
    if (c < re[(v & k) * n + ((u + 1) & k)]! || c < re[(v & k) * n + ((u - 1) & k)]! || c < re[((v + 1) & k) * n + (u & k)]! || c < re[((v - 1) & k) * n + (u & k)]!) continue;
    // JPEG's own 8 x 8 squares.
    const ju = Math.abs(u) % eighth, jv = v % eighth;
    if ((ju <= 1 || ju >= eighth - 1) && (jv <= 1 || jv >= eighth - 1)) continue;
    const q = stands(out, u, v);
    if (q > out.strength) { out.strength = q; out.u = u; out.v = v; }
  }
  return out;
}

function stands(p: Pattern, u: number, v: number): number {
  const k = p.n - 1;
  let ring = 0;
  for (let i = 0; i < RING.length; i += 2) ring += p.power[((v + RING[i + 1]!) & k) * p.n + ((u + RING[i]!) & k)]!;
  return p.power[(v & k) * p.n + (u & k)]! / (ring / (RING.length / 2) + 1e-3);
}

/** The pattern of one picture is on the thing itself: it is found in the other picture where the plane's map puts it. */
function sticks(a: Pattern, b: Pattern, m: readonly number[]): boolean {
  const det = m[0]! * m[3]! - m[1]! * m[2]!;
  if (Math.abs(det) < 1e-6) return true;
  const u = Math.round((m[3]! * a.u - m[2]! * a.v) / det), v = Math.round((-m[1]! * a.u + m[0]! * a.v) / det);
  const r = 3 + Math.round(0.04 * Math.sqrt(u * u + v * v));
  for (let j = -r; j <= r; j++) for (let i = -r; i <= r; i++) if (stands(b, u + i, v + j) >= L.patternThere) return true;
  return false;
}

/**
 * A repeating pattern in both pictures that does not move with the plane: it is made by the screen's pixels and the camera's pixels
 * together, so it changes with the distance. A mesh, tiles or a corrugated sheet keep theirs.
 */
export function moire(a: Pattern | null, b: Pattern | null, m: readonly number[]): boolean {
  if (!a || !b || a.strength < L.pattern || b.strength < L.pattern) return false;
  const back = m[0]! * m[3]! - m[1]! * m[2]!;
  if (Math.abs(back) < 1e-6) return false;
  return !sticks(a, b, m) && !sticks(b, a, [m[3]! / back, -m[1]! / back, -m[2]! / back, m[0]! / back]);
}

const RING = [6, 0, 6, 2, 5, 4, 4, 5, 2, 6, 0, 6, -2, 6, -4, 5, -5, 4, -6, 2, -6, 0, -6, -2, -5, -4, -4, -5, -2, -6, 0, -6, 2, -6, 4, -5, 5, -4, 6, -2];

function fft(re: Float32Array, im: Float32Array, at: number, step: number, n: number, cos: Float32Array, sin: Float32Array): void {
  for (let i = 1, j = 0; i < n; i++) {
    let bit = n >> 1;
    for (; j & bit; bit >>= 1) j ^= bit;
    j ^= bit;
    if (i < j) {
      const a = at + i * step, b = at + j * step, x = re[a]!, y = im[a]!;
      re[a] = re[b]!; im[a] = im[b]!; re[b] = x; im[b] = y;
    }
  }
  for (let len = 2; len <= n; len <<= 1) {
    const half = len >> 1, k = n / len;
    for (let i = 0; i < n; i += len) for (let j = 0; j < half; j++) {
      const a = at + (i + j) * step, b = a + half * step, c = cos[j * k]!, s = sin[j * k]!;
      const x = re[b]! * c - im[b]! * s, y = re[b]! * s + im[b]! * c;
      re[b] = re[a]! - x; im[b] = im[a]! - y;
      re[a]! += x; im[a]! += y;
    }
  }
}

// ---- The answer ------------------------------------------------------------------------------------------------------

/**
 * `real`: accepted. `screen`: a screen or a printed picture. `move`: the phone did not move enough to tell. `unsure`: `why`
 * says what to do: `dark`, `blurred` (nothing to see in a bright picture), `different` (the two pictures show too little of the
 * same), `near` (too close), `flat` (one flat thing alone), `nodepth` (too little to go by).
 */
export type RealWhy = '' | 'near' | 'pixels' | 'gap' | 'dark' | 'blurred' | 'different' | 'flat' | 'nodepth';
export type RealVerdict = {
  result: 'real' | 'screen' | 'move' | 'unsure';
  why: RealWhy;
  /** An unsure answer without any sign of a screen or a print: several of these in a row may be let through (realTries). */
  harmless: boolean;
  /**
   * Not accepted, but nothing speaks against the unit seen from outside: no sign of a screen or a print, and nothing near. A gate
   * and a building 14 to 25 m away never moved enough to tell (0.01 to 0.09 of the distance, steps of 0 to 1.5 m, 36 pairs).
   */
  outside: boolean;
};

/** `label`: a close-up of a name plate, flat itself: only a screen's signs count, not the flatness. */
export function judgeReal(first: GreyPicture, second: GreyPicture, label = false): RealVerdict {
  const cut = (p: GreyPicture) => repeating(p.detail, p.detailSize ?? 0);
  return decide(measure(first, second), cut(first), cut(second), Math.min(light(first), light(second)), label);
}

const light = (p: GreyPicture): number => {
  let sum = 0;
  for (let i = 0; i < p.data.length; i++) sum += p.data[i]!;
  return sum / p.data.length;
};

export function decide(m: Measured, pa: Pattern | null, pb: Pattern | null, bright: number, label = false): RealVerdict {
  const say = (result: RealVerdict['result'], why: RealWhy = '', harmless = false, outside = false): RealVerdict => ({ result, why, harmless, outside });
  const strong = Math.max(pa?.strength ?? 0, pb?.strength ?? 0), both = Math.min(pa?.strength ?? 0, pb?.strength ?? 0);
  if (m.corners < L.fewCorners && m.matches < L.minMatches) return bright < L.dark ? say('unsure', 'dark', strong < L.pattern, strong < L.pattern) : say('unsure', 'blurred');
  if (m.matches < L.minMatches || m.planes.length === 0) return say('unsure', 'different');
  const main = m.planes[0]!;
  let doubt: 'near' | 'flat' | null = null, flat = false, sign = false;
  for (const p of m.planes) {
    const inside = p.inOn + p.inBad, clean = inside ? p.inOn / inside : 0;
    if (p.facing < L.facing || p.outline < L.sheetArea || p.inOn < L.doubtCorners || clean < 0.5) continue;
    const beside = p.nearer + p.similar + p.further;
    const sheet = p.inOn >= L.sheetCorners && clean >= L.sheetClean && p.rough <= Math.max(L.sheetRough, L.sheetRoughShare * p.moved);
    const gap = p.muchFurther >= L.gapPoints && p.muchFurther > 2 * beside;
    if (sheet) {
      if (!label && p.moved >= L.near) return say('screen', 'near');
      if (p.moved >= L.leastMove && (moire(pa, pb, p.bend) || (label && both >= L.patternOnLabel))) return say('screen', 'pixels');
      if (p.moved >= L.nearWithGap && gap) return say('screen', 'gap');
    }
    if (p.moved >= L.near) { doubt = 'near'; continue; }
    if (clean < L.mostlyFlat) continue;
    flat = true;
    // So near, a group of things far behind is doubtful even with others beside it (the hand that holds a print).
    const behind = p.moved >= L.nearWithGap && p.muchFurther >= L.gapPoints;
    if (gap || behind || strong >= L.patternOnSheet || moire(pa, pb, p.bend)) { sign = true; doubt = doubt ?? 'flat'; }
    // A cabinet or a panel: parts of it stand out, the things around are not all far behind, and most of them fit the same step
    // (a reflection on a screen moves by itself).
    const relief = p.inBad >= 10 && clean < 0.88 && p.off >= 3 && p.muchFurther <= beside && 2 * (beside + p.muchFurther) >= p.off;
    if (!relief && beside < Math.max(sheet ? L.besideSheet : L.beside, p.muchFurther / 2)) doubt = doubt ?? 'flat';
  }
  const outside = !label && !sign && doubt !== 'near' && main.moved < L.nearWithGap && strong < L.patternOnSheet;
  if (main.moved < (label ? L.leastMoveLabel : L.leastMove)) return say('move', '', false, outside);
  if (label) return strong >= L.patternOnLabel ? say('unsure', 'flat') : say('real');
  if (doubt) return say('unsure', doubt, false, outside);
  if (main.moved >= L.near) return say('unsure', 'near');
  if (strong >= L.patternAnywhere) return say('unsure', 'nodepth');
  if (main.off >= (flat ? 3 : L.depthPoints)) return say('real');
  return say('unsure', 'nodepth', !sign && strong < L.patternOnSheet, outside);
}

/** Unsure tries without any sign of a screen, one after the other, after which the picture is let through. */
export const UNSURE_TRIES = 3;

/**
 * The tries at one picture. A doubtful picture is let through after UNSURE_TRIES harmless unsure tries in a row, so that a dark
 * store room does not stop a visit. Once a try was called a screen only a clear "real" is accepted; "not moved" never counts.
 *
 * `exterior` (2026-12-30, the user: "Yes."): the unit from outside is too far away for one step to tell, so there also "not moved"
 * counts, but only tries with nothing near and no sign of a screen (RealVerdict.outside). A blurred try or two pictures of different
 * things say nothing: neither counted nor starting again. The picture is marked "Not confirmed as real" for the agency.
 */
export class RealTries {
  private harmless = 0;
  private outside = 0;
  private screen = false;

  /** The verdict to act on: `unsure` with `accept` is let through. */
  next(v: RealVerdict, exterior = false): RealVerdict & { accept: boolean } {
    if (v.result === 'real') {
      this.reset();
      return { ...v, accept: true };
    }
    if (v.result === 'screen') this.screen = true;
    if (v.result === 'unsure') this.harmless = v.harmless ? this.harmless + 1 : 0;
    if (v.outside) this.outside++;
    else if (v.why !== 'blurred' && v.why !== 'different') this.outside = 0;
    const accept = !this.screen && (exterior ? v.outside && this.outside >= UNSURE_TRIES : v.result === 'unsure' && v.harmless && this.harmless >= UNSURE_TRIES);
    if (accept) this.reset();
    return { ...v, accept };
  }

  reset(): void {
    this.harmless = 0;
    this.outside = 0;
    this.screen = false;
  }
}

/** The phone's answer (`device.greyPicture`) as a picture. */
export function greyFromNative(n: NativeGreyPicture): GreyPicture {
  const data = bytesOf(n.grey);
  if (n.width < 64 || n.height < 64 || data.length !== n.width * n.height) throw new Error('The picture could not be read.');
  const detail = bytesOf(n.detail);
  const whole = n.detailSize > 0 && detail.length === n.detailSize * n.detailSize;
  return { width: n.width, height: n.height, data, focal35: n.focal35, detail: whole ? detail : null, detailSize: whole ? n.detailSize : 0 };
}

/** Base64 without line breaks, by hand: Hermes' atob goes through a string of the same length. */
export function bytesOf(s: string): Uint8Array {
  let end = s.length;
  while (end > 0 && s.charCodeAt(end - 1) === 61) end--;
  const out = new Uint8Array(Math.floor((end * 3) / 4));
  let hold = 0, have = 0, k = 0;
  for (let i = 0; i < end; i++) {
    const c = s.charCodeAt(i);
    const v = c >= 97 ? c - 71 : c >= 65 ? c - 65 : c >= 48 ? c + 4 : c === 43 ? 62 : 63;
    hold = ((hold << 6) | v) & 0xffff;
    have += 6;
    if (have >= 8) { have -= 8; out[k++] = (hold >> have) & 255; }
  }
  return out;
}
