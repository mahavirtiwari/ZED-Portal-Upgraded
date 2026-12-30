/**
 * Test pictures for the "real picture" check (src/photo/realPicture.ts): scenes made of flat pieces, cylinders and boxes, drawn in
 * perspective from two camera positions with noise, blur, exposure change and JPEG-like loss, plus a cut at the camera's full
 * resolution with a screen's pixel grid or a print's dots.
 *
 * Synthetic pictures only: they show whether the geometry works, not how often real phones and real screens behave this way.
 */
import type { GreyPicture } from '../../src/photo/realPicture';

export type Vec = [number, number, number];
export type Rng = () => number;

export function rng(seed: number): Rng {
  let s = (seed * 2654435761) >>> 0 || 1;
  return () => {
    s = (s + 0x6d2b79f5) >>> 0;
    let t = s;
    t = Math.imul(t ^ (t >>> 15), t | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}
const between = (r: Rng, a: number, b: number) => a + (b - a) * r();
const pick = <T,>(r: Rng, list: readonly T[]): T => list[Math.min(list.length - 1, Math.floor(r() * list.length))]!;
const gauss = (r: Rng) => Math.sqrt(-2 * Math.log(1 - r() * 0.999999)) * Math.cos(2 * Math.PI * r());

// ---- Textures: small grey pictures -----------------------------------------------------------------------------

export type Tex = { w: number; h: number; d: Float32Array };

function blank(w: number, h: number, v: number): Tex {
  return { w, h, d: new Float32Array(w * h).fill(v) };
}
function rect(t: Tex, x0: number, y0: number, x1: number, y1: number, v: number) {
  for (let y = Math.max(0, Math.floor(y0)); y < Math.min(t.h, y1); y++) for (let x = Math.max(0, Math.floor(x0)); x < Math.min(t.w, x1); x++) t.d[y * t.w + x] = v;
}
function disc(t: Tex, cx: number, cy: number, rad: number, v: number) {
  for (let y = Math.max(0, Math.floor(cy - rad)); y <= Math.min(t.h - 1, cy + rad); y++)
    for (let x = Math.max(0, Math.floor(cx - rad)); x <= Math.min(t.w - 1, cx + rad); x++) if ((x - cx) ** 2 + (y - cy) ** 2 <= rad * rad) t.d[y * t.w + x] = v;
}
/** Uneven surface (dirt, wear): smooth noise in several sizes. */
function wear(t: Tex, r: Rng, amp: number, octaves = 4) {
  for (let o = 0; o < octaves; o++) {
    const n = 4 << o;
    const g = Float32Array.from({ length: (n + 2) * (n + 2) }, () => (r() - 0.5) * 2);
    const a = amp / (1 + o * 0.6);
    for (let y = 0; y < t.h; y++) {
      const fy = (y / t.h) * n, iy = Math.floor(fy), ty = fy - iy;
      for (let x = 0; x < t.w; x++) {
        const fx = (x / t.w) * n, ix = Math.floor(fx), tx = fx - ix;
        const k = iy * (n + 2) + ix;
        t.d[y * t.w + x]! += a * ((g[k]! * (1 - tx) + g[k + 1]! * tx) * (1 - ty) + (g[k + n + 2]! * (1 - tx) + g[k + n + 3]! * tx) * ty);
      }
    }
  }
}
/** Rows of small dark strokes, as print. */
function writing(t: Tex, r: Rng, x0: number, y0: number, x1: number, y1: number, size: number, v: number) {
  for (let y = y0; y + size < y1; y += size * 1.9) {
    let x = x0;
    while (x < x1 - size) {
      const w = size * between(r, 0.3, 0.9);
      if (r() < 0.82) {
        if (r() < 0.5) rect(t, x, y, x + Math.max(1, w * 0.3), y + size, v);
        else rect(t, x, y + (r() < 0.5 ? 0 : size * 0.6), x + w, y + size * (r() < 0.5 ? 0.35 : 1), v);
      }
      x += w + size * 0.35;
    }
  }
}
function panel(r: Rng, base: number, busy = 1): Tex {
  const t = blank(160, 160, base);
  const lines = Math.round(between(r, 1, 4) * busy);
  for (let i = 0; i < lines; i++) {
    const p = between(r, 10, 150), v = base * between(r, 0.45, 0.8);
    if (r() < 0.5) rect(t, p, 0, p + 2, 160, v);
    else rect(t, 0, p, 160, p + 2, v);
  }
  for (let i = 0; i < 7 * busy; i++) {
    const x = between(r, 4, 140), y = between(r, 4, 140), w = between(r, 6, 42), h = between(r, 5, 30);
    rect(t, x, y, x + w, y + h, between(r, 20, 235));
    if (r() < 0.5) writing(t, r, x + 2, y + 2, x + w - 2, y + h - 1, 3, between(r, 10, 240));
  }
  for (let i = 0; i < 8 * busy; i++) disc(t, between(r, 5, 155), between(r, 5, 155), between(r, 1.5, 6), between(r, 15, 240));
  rect(t, 0, 0, 160, 2, base * 0.5);
  rect(t, 0, 158, 160, 160, base * 0.5);
  rect(t, 0, 0, 2, 160, base * 0.5);
  rect(t, 158, 0, 160, 160, base * 0.5);
  wear(t, r, 12);
  return t;
}
function wall(r: Rng, base: number, marks = 14): Tex {
  const t = blank(200, 200, base);
  wear(t, r, 14, 5);
  for (let i = 0; i < marks; i++) disc(t, between(r, 0, 200), between(r, 0, 200), between(r, 0.7, 2.5), base * between(r, 0.4, 0.85));
  return t;
}
function floorTex(r: Rng): Tex {
  const base = between(r, 80, 150), t = blank(256, 256, base);
  wear(t, r, 20, 6);
  const n = Math.floor(between(r, 4, 14));
  if (r() < 0.6) for (let i = 1; i < n; i++) {
    rect(t, (256 * i) / n, 0, (256 * i) / n + 1.6, 256, base * 0.6);
    rect(t, 0, (256 * i) / n, 256, (256 * i) / n + 1.6, base * 0.6);
  }
  for (let i = 0; i < 50; i++) disc(t, between(r, 0, 256), between(r, 0, 256), between(r, 0.8, 4), base * between(r, 0.4, 1.4));
  return t;
}
/** Corrugated sheet or brick: the same thing over and over. */
function repeated(r: Rng, base: number, n: number, brick: boolean): Tex {
  const t = blank(256, 256, base);
  const s = 256 / n;
  for (let y = 0; y < 256; y++) for (let x = 0; x < 256; x++) {
    if (brick) {
      const row = Math.floor(y / (s / 2)), off = (row % 2) * (s / 2);
      if (y % (s / 2) < 1.5 || (x + off) % s < 1.5) t.d[y * 256 + x] = base * 0.55;
    } else t.d[y * 256 + x] = base * (0.8 + 0.25 * Math.cos((2 * Math.PI * x) / s));
  }
  wear(t, r, 9, 5);
  return t;
}
/** A board with papers, notices and small pictures. */
function board(r: Rng, photos: Tex[]): Tex {
  const t = blank(320, 220, between(r, 70, 170));
  wear(t, r, 6);
  for (let i = 0; i < 9; i++) {
    const x = 8 + (i % 3) * 104 + between(r, 0, 10), y = 8 + Math.floor(i / 3) * 70 + between(r, 0, 6), w = between(r, 60, 92), h = between(r, 44, 60);
    rect(t, x, y, x + w, y + h, between(r, 190, 245));
    if (r() < 0.3 && photos.length) paste(t, pick(r, photos), x + 4, y + 4, w - 8, h * 0.6);
    writing(t, r, x + 4, y + (r() < 0.5 ? 4 : h * 0.6), x + w - 4, y + h - 3, between(r, 2, 4), between(r, 20, 90));
  }
  rect(t, 0, 0, 320, 4, 60);
  rect(t, 0, 216, 320, 220, 60);
  rect(t, 0, 0, 4, 220, 60);
  rect(t, 316, 0, 320, 220, 60);
  return t;
}
function paste(t: Tex, p: Tex, x0: number, y0: number, w: number, h: number) {
  for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) {
    const X = Math.floor(x0 + x), Y = Math.floor(y0 + y);
    if (X >= 0 && Y >= 0 && X < t.w && Y < t.h) t.d[Y * t.w + X] = p.d[Math.floor((y / h) * p.h) * p.w + Math.floor((x / w) * p.w)]!;
  }
}
function plate(r: Rng): Tex {
  const t = blank(300, 200, between(r, 150, 210));
  wear(t, r, 6);
  rect(t, 6, 6, 294, 9, 40);
  rect(t, 6, 191, 294, 194, 40);
  rect(t, 6, 6, 9, 194, 40);
  rect(t, 291, 6, 294, 194, 40);
  writing(t, r, 20, 18, 270, 50, 15, 25);
  writing(t, r, 20, 62, 280, 185, 8, 30);
  for (const [x, y] of [[15, 15], [285, 15], [15, 185], [285, 185]]) disc(t, x!, y!, 5, 90);
  return t;
}
function keyboard(r: Rng): Tex {
  const t = blank(300, 200, 50);
  for (let y = 0; y < 6; y++) for (let x = 0; x < 15; x++) rect(t, 8 + x * 19, 10 + y * 17, 8 + x * 19 + 16, 10 + y * 17 + 14, 25 + r() * 10);
  rect(t, 105, 125, 195, 190, 65);
  return t;
}

// ---- Pieces of a scene -----------------------------------------------------------------------------------------

/** How a surface looks at the camera's full resolution: a screen's pixels or a print's dots, `pitch` metres apart. */
type Grid = { pitch: number; depth: number; kind: 'pixels' | 'dots' };
type Piece =
  | { kind: 'quad'; o: Vec; u: Vec; v: Vec; n: Vec; uu: number; vv: number; tex: Tex; light: number; lu: number; lv: number; grid?: Grid; lamp?: boolean }
  | { kind: 'cyl'; c: Vec; rad: number; h: number; axis: 0 | 1; tex: Tex; light: number };

const sub = (a: Vec, b: Vec): Vec => [a[0] - b[0], a[1] - b[1], a[2] - b[2]];
const add = (a: Vec, b: Vec): Vec => [a[0] + b[0], a[1] + b[1], a[2] + b[2]];
const mul = (a: Vec, k: number): Vec => [a[0] * k, a[1] * k, a[2] * k];
const dot = (a: Vec, b: Vec) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
const cross = (a: Vec, b: Vec): Vec => [a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]];
const unit = (a: Vec): Vec => mul(a, 1 / Math.sqrt(dot(a, a)));
const SUN = unit([-0.4, -0.8, -0.5]);

/** x right, y down, z away from the camera. `o` is the corner at the texture's top left. */
function quad(o: Vec, u: Vec, v: Vec, tex: Tex, extra: { grid?: Grid; lamp?: boolean; light?: number } = {}): Piece {
  const n = unit(cross(u, v));
  const light = extra.light ?? (extra.lamp ? 1 : 0.62 + 0.38 * Math.abs(dot(n, SUN)));
  return { kind: 'quad', o, u, v, n, uu: dot(u, u), vv: dot(v, v), tex, light, lu: Math.sqrt(dot(u, u)), lv: Math.sqrt(dot(v, v)), grid: extra.grid, lamp: extra.lamp };
}
function box(c: Vec, s: Vec, yaw: number, tex: () => Tex): Piece[] {
  const co = Math.cos(yaw), si = Math.sin(yaw);
  const X: Vec = [co * s[0], 0, si * s[0]], Y: Vec = [0, s[1], 0], Z: Vec = [-si * s[2], 0, co * s[2]];
  const o = sub(sub(sub(c, mul(X, 0.5)), mul(Y, 0.5)), mul(Z, 0.5));
  return [quad(o, X, Y, tex()), quad(o, Z, Y, tex()), quad(add(o, X), Z, Y, tex()), quad(o, X, Z, tex()), quad(add(o, Y), X, Z, tex())];
}

type Camera = { c: Vec; r: [Vec, Vec, Vec]; f: number; /** The lens bends the picture by this share at its corners. */ bend?: number };
/** Looking at `at`, turned by `roll`, with small aiming errors. */
export function lookAt(c: Vec, at: Vec, roll: number, f: number): Camera {
  const z = unit(sub(at, c));
  const x0 = unit(cross([0, 1, 0], z));
  const y0 = cross(z, x0);
  const co = Math.cos(roll), si = Math.sin(roll);
  return { c, r: [add(mul(x0, co), mul(y0, si)), add(mul(y0, co), mul(x0, -si)), z], f };
}

function sampleTex(t: Tex, a: number, b: number): number {
  const x = Math.min(t.w - 1.001, Math.max(0, a * t.w - 0.5)), y = Math.min(t.h - 1.001, Math.max(0, b * t.h - 0.5));
  const ix = x | 0, iy = y | 0, fx = x - ix, fy = y - iy, k = iy * t.w + ix;
  return (t.d[k]! * (1 - fx) + t.d[k + 1]! * fx) * (1 - fy) + (t.d[k + t.w]! * (1 - fx) + t.d[k + t.w + 1]! * fx) * fy;
}

function cast(pieces: readonly Piece[], c: Vec, d: Vec, ambient: number, fine: boolean, hit?: Set<Piece>): number {
  let best = Infinity, val = 215;
  let bp: Piece | null = null, ba = 0, bb = 0;
  for (const p of pieces) {
    if (p.kind === 'quad') {
      const dn = d[0] * p.n[0] + d[1] * p.n[1] + d[2] * p.n[2];
      if (dn > -1e-9 && dn < 1e-9) continue;
      const ox = p.o[0] - c[0], oy = p.o[1] - c[1], oz = p.o[2] - c[2];
      const t = (ox * p.n[0] + oy * p.n[1] + oz * p.n[2]) / dn;
      if (t <= 0.02 || t >= best) continue;
      const qx = d[0] * t - ox, qy = d[1] * t - oy, qz = d[2] * t - oz;
      const a = (qx * p.u[0] + qy * p.u[1] + qz * p.u[2]) / p.uu;
      if (a < 0 || a > 1) continue;
      const b = (qx * p.v[0] + qy * p.v[1] + qz * p.v[2]) / p.vv;
      if (b < 0 || b > 1) continue;
      best = t; bp = p; ba = a; bb = b;
    } else {
      const i = p.axis === 1 ? 0 : 1; // the other cross axis; z always
      const ox = c[i]! - p.c[i]!, oz = c[2] - p.c[2], dx = d[i]!, dz = d[2];
      const A = dx * dx + dz * dz, B = ox * dx + oz * dz, C = ox * ox + oz * oz - p.rad * p.rad;
      const D = B * B - A * C;
      if (D < 0) continue;
      const t = (-B - Math.sqrt(D)) / A;
      if (t <= 0.02 || t >= best) continue;
      const along = c[p.axis]! + d[p.axis]! * t - p.c[p.axis]!;
      if (Math.abs(along) > p.h / 2) continue;
      best = t; bp = p;
      ba = (Math.atan2(ox + dx * t, -(oz + dz * t)) / Math.PI + 1) / 2;
      bb = along / p.h + 0.5;
    }
  }
  if (!bp) return val;
  if (hit) hit.add(bp);
  val = sampleTex(bp.tex, ba, bb);
  if (bp.kind === 'quad') {
    if (bp.grid && fine) {
      const g = bp.grid, x = ((ba * bp.lu) / g.pitch) % 1, y = ((bb * bp.lv) / g.pitch) % 1;
      if (g.kind === 'pixels') {
        // Red, green and blue strips with their brightness weights, black lines between the rows.
        const strip = x < 0.3 ? 0.3 * 3 : x < 0.36 ? 0 : x < 0.63 ? 0.59 * 3.4 : x < 0.69 ? 0 : x < 0.95 ? 0.11 * 3.6 : 0;
        const m = (y < 0.88 ? 1.12 : 0) * strip;
        val *= 1 - g.depth + g.depth * m;
      } else {
        // Offset print: dots at 45 degrees whose size follows the darkness.
        const a = (x + y) * Math.PI, b = (x - y) * Math.PI;
        const s = (Math.cos(2 * a) + Math.cos(2 * b)) / 4 + 0.5;
        val = val * (1 - g.depth) + g.depth * (s < val / 255 ? 245 : 25);
      }
    }
    if (bp.lamp) return val;
  }
  return val * (bp.light) * ambient;
}

export type Loss = { noise: number; blur: number; gain: number; gamma: number; quality: number };

function draw(pieces: readonly Piece[], cam: Camera, w: number, h: number, ss: number, ambient: number, x0 = 0, y0 = 0, full?: { w: number; h: number; fine: boolean }): Float32Array {
  const out = new Float32Array(w * h);
  const cx = (full?.w ?? w) / 2, cy = (full?.h ?? h) / 2;
  const fine = !!full?.fine;
  const corner = cx * cx + cy * cy;
  for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) {
    let sum = 0;
    for (let j = 0; j < ss; j++) for (let i = 0; i < ss; i++) {
      const dx = x0 + x + (i + 0.5) / ss - cx, dy = y0 + y + (j + 0.5) / ss - cy;
      const lens = (1 + (cam.bend ?? 0) * ((dx * dx + dy * dy) / corner)) / cam.f;
      const px = dx * lens, py = dy * lens;
      const [X, Y, Z] = cam.r;
      sum += cast(pieces, cam.c, [X[0] * px + Y[0] * py + Z[0], X[1] * px + Y[1] * py + Z[1], X[2] * px + Y[2] * py + Z[2]], ambient, fine);
    }
    out[y * w + x] = sum / (ss * ss);
  }
  return out;
}

function blur(a: Float32Array, w: number, h: number, s: number): Float32Array {
  if (s <= 0.05) return a;
  const R = Math.ceil(s * 3), k = Array.from({ length: 2 * R + 1 }, (_, i) => Math.exp(-((i - R) ** 2) / (2 * s * s)));
  const n = k.reduce((p, c) => p + c, 0);
  const run = (src: Float32Array, dx: number, dy: number) => {
    const o = new Float32Array(w * h);
    for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) {
      let v = 0;
      for (let i = -R; i <= R; i++) v += k[i + R]! * src[Math.min(h - 1, Math.max(0, y + dy * i)) * w + Math.min(w - 1, Math.max(0, x + dx * i))]!;
      o[y * w + x] = v / n;
    }
    return o;
  };
  return run(run(a, 1, 0), 0, 1);
}

/** The loss of a JPEG: every 8 x 8 square kept only to a step size per frequency. */
function jpeg(a: Float32Array, w: number, h: number, step: number): void {
  if (step <= 0) return;
  const C = Array.from({ length: 8 }, (_, u) => Array.from({ length: 8 }, (_v, x) => (u ? 0.5 : Math.SQRT1_2 / 2 * 1) * Math.cos(((2 * x + 1) * u * Math.PI) / 16)));
  const b = new Float32Array(64), t = new Float32Array(64);
  for (let by = 0; by + 8 <= h; by += 8) for (let bx = 0; bx + 8 <= w; bx += 8) {
    for (let u = 0; u < 8; u++) for (let y = 0; y < 8; y++) {
      let s = 0;
      for (let x = 0; x < 8; x++) s += C[u]![x]! * a[(by + y) * w + bx + x]!;
      t[y * 8 + u] = s;
    }
    for (let v = 0; v < 8; v++) for (let u = 0; u < 8; u++) {
      let s = 0;
      for (let y = 0; y < 8; y++) s += C[v]![y]! * t[y * 8 + u]!;
      const q = step * (1 + (u + v) * 0.6);
      b[v * 8 + u] = Math.round(s / q) * q;
    }
    for (let v = 0; v < 8; v++) for (let x = 0; x < 8; x++) {
      let s = 0;
      for (let u = 0; u < 8; u++) s += C[u]![x]! * b[v * 8 + u]!;
      t[v * 8 + x] = s;
    }
    for (let x = 0; x < 8; x++) for (let y = 0; y < 8; y++) {
      let s = 0;
      for (let v = 0; v < 8; v++) s += C[v]![y]! * t[v * 8 + x]!;
      a[(by + y) * w + bx + x] = s;
    }
  }
}

function finish(a: Float32Array, w: number, h: number, l: Loss, r: Rng): Uint8Array {
  const b = blur(a, w, h, l.blur);
  for (let i = 0; i < b.length; i++) b[i] = 255 * Math.pow(Math.min(1, Math.max(0, (b[i]! * l.gain) / 255)), l.gamma) + gauss(r) * l.noise;
  jpeg(b, w, h, l.quality);
  const o = new Uint8Array(w * h);
  for (let i = 0; i < o.length; i++) o[i] = Math.max(0, Math.min(255, Math.round(b[i]!)));
  return o;
}

// ---- Scenes ----------------------------------------------------------------------------------------------------

/** `at`: what the camera looks at; `dist`: from where; `step`: the usual sideways step for it (metres). */
export type Scene = { pieces: Piece[]; at: Vec; dist: number; height: number; step: [number, number]; ambient: number };

const bigStep: [number, number] = [0.3, 0.75];

function hall(r: Rng, deep: number): Piece[] {
  const w = between(r, 4, 8), H = 3.2;
  const wt = pick(r, [() => wall(r, between(r, 120, 205), 25), () => repeated(r, between(r, 120, 190), 14, true), () => repeated(r, between(r, 120, 190), 24, false)]);
  return [
    quad([-w, 1.5, -1], [2 * w, 0, 0], [0, 0, deep + 1], floorTex(r)),
    quad([-w, 1.5 - H, deep], [2 * w, 0, 0], [0, H, 0], wt()),
    quad([-w, 1.5 - H, -1], [0, 0, deep + 1], [0, H, 0], wt()),
    quad([w, 1.5 - H, -1], [0, 0, deep + 1], [0, H, 0], wt()),
    quad([-w, 1.5 - H, -1], [2 * w, 0, 0], [0, 0, deep + 1], wall(r, 150)),
    // Things on the back wall: a window, a pipe, a panel.
    quad([between(r, -w, 0), 1.5 - H + 0.4, deep - 0.05], [1.2, 0, 0], [0, 1, 0], panel(r, 190)),
    quad([between(r, 0, w - 1), 1.5 - H + 0.6, deep - 0.1], [0.8, 0, 0], [0, 1.1, 0], panel(r, 110)),
    { kind: 'cyl', c: [between(r, -w, w), 0, deep - 0.15], rad: 0.06, h: 3.2, axis: 1, tex: wall(r, 90), light: 0.9 },
  ];
}
function machine(r: Rng, z: number): Piece[] {
  const p: Piece[] = [];
  const W = between(r, 1.2, 2.2), base = between(r, 60, 190);
  p.push(...box([0, 1.1, z], [W, 0.8, between(r, 0.7, 1.1)], between(r, -0.3, 0.3), () => panel(r, base)));
  p.push(...box([between(r, -0.3, 0.3), 0.25, z + 0.15], [W * between(r, 0.4, 0.7), 0.95, 0.5], between(r, -0.3, 0.3), () => panel(r, base * between(r, 0.7, 1.2))));
  p.push(...box([between(r, -W / 2, W / 2), 0.1, z - 0.45], [0.35, 0.45, 0.14], between(r, -0.5, 0.5), () => panel(r, between(r, 60, 200), 1.4)));
  for (let i = 0; i < 3; i++) p.push(...box([between(r, -W / 2, W / 2), between(r, 0.45, 0.68), z - between(r, 0, 0.4)], [between(r, 0.1, 0.35), between(r, 0.1, 0.35), between(r, 0.1, 0.3)], between(r, -0.6, 0.6), () => panel(r, between(r, 40, 220))));
  p.push({ kind: 'cyl', c: [between(r, -W / 2, W / 2), between(r, -0.3, 0.4), z - 0.2], rad: between(r, 0.05, 0.16), h: between(r, 0.4, 0.9), axis: r() < 0.5 ? 0 : 1, tex: panel(r, between(r, 70, 200)), light: 0.9 });
  return p;
}
function clutter(r: Rng, n: number, x: [number, number], z: [number, number]): Piece[] {
  const p: Piece[] = [];
  for (let i = 0; i < n; i++) {
    const h = between(r, 0.25, 1.4), s = between(r, 0.25, 0.8);
    p.push(...box([between(r, x[0], x[1]), 1.5 - h / 2, between(r, z[0], z[1])], [s, h, s], between(r, -0.8, 0.8), () => panel(r, between(r, 50, 210))));
  }
  return p;
}
/** What stands behind and around a desk, further away than the screen on it. */
const behind = (r: Rng) => [...hall(r, between(r, 2, 4.5)), ...clutter(r, 3, [-1.6, 1.6], [1.3, 2.2])];

const machineRoom = (r: Rng): Scene => {
  const z = between(r, 2, 4);
  return { pieces: [...hall(r, z + between(r, 1, 4)), ...machine(r, z), ...clutter(r, 3, [-3, 3], [z, z + 2])], at: [0, 0.5, z], dist: z, height: 0, step: bigStep, ambient: 1 };
};
const aisle = (r: Rng): Scene => ({
  pieces: [...hall(r, between(r, 8, 14)), ...clutter(r, 6, [-2.6, -1], [2, 8]), ...clutter(r, 6, [1, 2.6], [2, 8])],
  at: [0, 0.4, 5], dist: 5, height: 0, step: bigStep, ambient: 1,
});
const racks = (r: Rng): Scene => {
  const z = between(r, 1.8, 3.2), p = hall(r, z + 0.7);
  for (let s = 0; s < 4; s++) {
    const y = 1.35 - s * 0.6;
    p.push(...box([0, y, z + 0.25], [3.4, 0.04, 0.5], 0, () => wall(r, 100)));
    for (let i = 0; i < 6; i++) {
      const h = between(r, 0.15, 0.45);
      p.push(...box([-1.5 + i * 0.6 + between(r, -0.08, 0.08), y - 0.02 - h / 2, z + between(r, 0.1, 0.35)], [between(r, 0.2, 0.5), h, 0.3], between(r, -0.2, 0.2), () => panel(r, between(r, 60, 220))));
    }
  }
  return { pieces: p, at: [0, 0.3, z], dist: z, height: 0, step: bigStep, ambient: 1 };
};
function facade(r: Rng, z: number): Piece[] {
  const t = blank(400, 200, between(r, 140, 200));
  wear(t, r, 10, 6);
  for (let y = 0; y < 3; y++) for (let x = 0; x < 9; x++) if (r() < 0.85) {
    const v = between(r, 25, 110);
    rect(t, 14 + x * 43, 14 + y * 62, 40 + x * 43, 50 + y * 62, v);
    rect(t, 26 + x * 43, 14 + y * 62, 28 + x * 43, 50 + y * 62, 200);
  }
  rect(t, 120, 60, 290, 78, 235);
  writing(t, r, 126, 63, 286, 77, 9, 30);
  return [quad([-14, 1.5 - 12, z], [28, 0, 0], [0, 12, 0], t), quad([-3, 1.5 - 3.4, z - 1.6], [6, 0, 0], [0, 0, 1.6], wall(r, 90))];
}
const gate = (r: Rng): Scene => {
  const z = between(r, 14, 25);
  const p = [...facade(r, z), quad([-20, 1.5, 0.5], [40, 0, 0], [0, 0, z], floorTex(r)), ...clutter(r, 5, [-6, 6], [5, z - 3])];
  for (let i = 0; i < 2; i++) p.push(...box([i ? 2.4 : -2.4, 0.3, z * 0.6], [0.5, 2.4, 0.5], 0, () => panel(r, 150)));
  return { pieces: p, at: [0, -0.5, z], dist: z, height: 0, step: bigStep, ambient: 1 };
};
/** Only the building, nothing nearer in the picture. */
const farFacade = (r: Rng): Scene => {
  const z = between(r, 15, 25);
  return { pieces: facade(r, z), at: [0, -4.5, z], dist: z, height: 0, step: bigStep, ambient: 1 };
};
const boardOnWall = (close: boolean) => (r: Rng, photos: Tex[]): Scene => {
  const d = close ? between(r, 1.3, 1.9) : between(r, 2.3, 3.4);
  const p: Piece[] = [
    quad([-4, -1.7, 0], [8, 0, 0], [0, 3.2, 0], wall(r, between(r, 140, 205), 40)),
    ...box([0, 0, -0.012], [1.8, 1.2, 0.024], 0, () => board(r, photos)),
    quad([-4, 1.5, -5], [8, 0, 0], [0, 0, 5], floorTex(r)),
  ];
  if (!close) p.push(...box([between(r, 0.9, 1.4), 1.1, -0.35], [0.9, 0.8, 0.6], 0, () => panel(r, 120)), ...box([between(r, -1.7, -1.2), 1.2, -0.3], [0.45, 0.6, 0.45], 0.2, () => panel(r, 90)));
  return { pieces: p, at: [0, close ? 0 : 0.35, 0], dist: d, height: 0, step: bigStep, ambient: 1 };
};
const extinguisher = (r: Rng): Scene => {
  const p: Piece[] = [
    quad([-3, -1.7, 0], [6, 0, 0], [0, 3.2, 0], wall(r, between(r, 140, 205), 60)),
    { kind: 'cyl', c: [0, 0.3, -0.11], rad: 0.08, h: 0.5, axis: 1, tex: panel(r, 70), light: 0.95 },
    { kind: 'cyl', c: [0, 0, -0.11], rad: 0.03, h: 0.12, axis: 1, tex: panel(r, 40), light: 0.95 },
    ...box([0.35, -0.3, -0.01], [0.3, 0.4, 0.02], 0, () => panel(r, 200)),
    ...box([-0.45, 0.2, -0.08], [0.35, 0.5, 0.16], 0, () => panel(r, 190)),
    quad([-3, 1.5, -3], [6, 0, 0], [0, 0, 3], floorTex(r)),
  ];
  return { pieces: p, at: [0, 0.15, 0], dist: between(r, 1.1, 1.9), height: 0, step: bigStep, ambient: 1 };
};
/** A control panel seen from near: knobs, buttons and a small display on a flat front. */
const controlPanel = (r: Rng): Scene => {
  const p: Piece[] = [quad([-0.5, -0.4, 0], [1, 0, 0], [0, 0.8, 0], panel(r, between(r, 110, 200), 1.5))];
  for (let i = 0; i < 12; i++) p.push(...box([-0.36 + (i % 6) * 0.14, i < 6 ? 0.08 : 0.22, -0.02], [0.05, 0.05, 0.045], between(r, 0, 1), () => panel(r, between(r, 20, 230))));
  p.push(...box([-0.15, -0.18, -0.015], [0.4, 0.25, 0.03], 0, () => panel(r, 60, 1.5)));
  p.push(...hall(r, 3));
  return { pieces: p, at: [0, 0, 0], dist: between(r, 0.7, 1.1), height: 0, step: [0.2, 0.5], ambient: 1 };
};
/** An electrical cabinet with flat doors in a hall. */
const cabinet = (r: Rng): Scene => {
  const z = between(r, 1.9, 2.8);
  const p = [...hall(r, z + between(r, 1.5, 4)), ...box([0, 0.45, z + 0.3], [1.3, 2.1, 0.5], between(r, -0.3, 0.3), () => panel(r, between(r, 110, 200))), ...clutter(r, 3, [-2.6, 2.6], [z, z + 1.4])];
  p.push(...box([0.05, 0.4, z - 0.02], [0.04, 0.22, 0.07], 0, () => panel(r, 40)));
  return { pieces: p, at: [0, 0.35, z], dist: z, height: 0, step: bigStep, ambient: 1 };
};
const benchTop = (r: Rng): Scene => {
  const p: Piece[] = [quad([-1, 0.35, 0.2], [2, 0, 0], [0, 0, 1.2], floorTex(r)), ...behind(r)];
  for (let i = 0; i < 9; i++) {
    const h = between(r, 0.05, 0.25);
    p.push(...box([between(r, -0.5, 0.5), 0.35 - h / 2, between(r, 0.5, 1.2)], [between(r, 0.06, 0.25), h, between(r, 0.06, 0.2)], between(r, -1, 1), () => panel(r, between(r, 30, 220))));
  }
  return { pieces: p, at: [0, 0.3, 0.85], dist: 0.9, height: -0.2, step: [0.2, 0.5], ambient: 1 };
};
/** A roller shutter, a wire mesh door or a tiled wall, flat and the same all over, seen from near. */
const meshDoor = (r: Rng): Scene => {
  const n = pick(r, [30, 60, 110]), t = blank(1024, 1024, between(r, 110, 190)), s = 1024 / n, cross2 = r() < 0.6;
  for (let y = 0; y < 1024; y++) for (let x = 0; x < 1024; x++) if (y % s < s * 0.3 || (cross2 && x % s < s * 0.3)) t.d[y * 1024 + x]! *= 0.55;
  wear(t, r, 14, 6);
  for (let i = 0; i < 25; i++) disc(t, between(r, 0, 1024), between(r, 0, 1024), between(r, 3, 14), between(r, 40, 230));
  return { pieces: [quad([-1.2, -1.2, 0], [2.4, 0, 0], [0, 2.4, 0], t), quad([-4, -1.7, 0.1], [8, 0, 0], [0, 3.2, 0], wall(r, 170, 40)), quad([-4, 1.5, -5], [8, 0, 0], [0, 0, 5.1], floorTex(r))], at: [0, 0, 0], dist: between(r, 1.4, 2.4), height: 0, step: bigStep, ambient: 1 };
};
const namePlate = (r: Rng): Scene => ({
  pieces: [
    quad([-0.4, -0.3, 0], [0.8, 0, 0], [0, 0.6, 0], panel(r, between(r, 70, 180), 0.6)),
    ...box([0, 0, -0.001], [0.15, 0.1, 0.002], 0, () => plate(r)),
    ...box([0.14, 0.02, -0.02], [0.04, 0.3, 0.04], 0, () => panel(r, 90)),
  ],
  at: [0, 0, 0], dist: between(r, 0.22, 0.4), height: 0, step: [0.06, 0.2], ambient: 1,
});
/** A store room with the light off: hardly anything to see. */
const darkRoom = (r: Rng): Scene => ({ ...machineRoom(r), ambient: 0.1 });

// Pictures of pictures.
const PIXELS = (pitch: number): Grid => ({ pitch, depth: 0.9, kind: 'pixels' });
const laptop = (fill: [number, number], room: number) => (r: Rng, photos: Tex[]): Scene => {
  const w = 0.31, h = 0.19, tilt = between(r, 0.05, 0.35);
  const top: Vec = [-w / 2, 0.2 - Math.cos(tilt) * h - 0.02, 0.6 + Math.sin(tilt) * h];
  const v: Vec = [0, Math.cos(tilt) * h, -Math.sin(tilt) * h];
  // The dark frame lies a little behind the screen.
  const m = 0.01, uv = unit(v), n0 = unit(cross([1, 0, 0], v)), n = n0[2] > 0 ? n0 : mul(n0, -1);
  const p: Piece[] = [
    ...behind(r),
    quad([-1, 0.22, 0.1], [2, 0, 0], [0, 0, 1], floorTex(r)),
    quad(add(sub(top, mul(uv, m)), add([-m, 0, 0], mul(n, 0.001))), [w + 2 * m, 0, 0], add(v, mul(uv, 2.5 * m)), blank(8, 8, 25)),
    quad(top, [w, 0, 0], v, pick(r, photos), { lamp: true, grid: PIXELS(w / pick(r, [1366, 1920, 1920, 2560])) }),
    quad([-w / 2, 0.205, 0.6 - 0.22], [w, 0, 0], [0, 0, 0.22], keyboard(r)),
    ...box([between(r, 0.26, 0.4), 0.16, 0.65], [0.08, 0.1, 0.08], 0.3, () => panel(r, 200)),
  ];
  const at: Vec = add(top, add([w / 2, 0, 0], mul(v, 0.5)));
  const share = between(r, fill[0], fill[1]);
  return { pieces: p, at, dist: w / share / 1.33, height: -between(r, 0, 0.1), step: [0.12, 0.45], ambient: room };
};
const monitor = (r: Rng, photos: Tex[]): Scene => {
  const w = 0.53, h = 0.3;
  const p: Piece[] = [
    ...behind(r),
    quad([-1, 0.3, 0.1], [2, 0, 0], [0, 0, 1.1], floorTex(r)),
    ...box([0, 0, 0.72], [w + 0.03, h + 0.03, 0.03], 0, () => blank(8, 8, 25)),
    quad([-w / 2, -h / 2, 0.704], [w, 0, 0], [0, h, 0], pick(r, photos), { lamp: true, grid: PIXELS(w / 1920) }),
    ...box([0, 0.23, 0.74], [0.06, 0.15, 0.04], 0, () => blank(8, 8, 40)),
  ];
  return { pieces: p, at: [0, 0, 0.7], dist: w / between(r, 0.6, 0.95) / 1.33, height: 0, step: [0.15, 0.5], ambient: between(r, 0.4, 1) };
};
const phoneScreen = (r: Rng, photos: Tex[]): Scene => {
  const w = 0.145, h = 0.068;
  return {
    pieces: [...behind(r), ...box([0, 0, 0.004], [w + 0.012, h + 0.008, 0.007], 0, () => blank(8, 8, 20)), quad([-w / 2, -h / 2, 0], [w, 0, 0], [0, h, 0], pick(r, photos), { lamp: true, grid: PIXELS(0.000063) })],
    at: [0, 0, 0], dist: w / between(r, 0.65, 0.95) / 1.33, height: between(r, -0.03, 0.03), step: [0.05, 0.16], ambient: between(r, 0.5, 1),
  };
};
/** A photo print held in the hand, `bend`: how far the paper's middle stands out (metres). */
const print = (wide: number, share: [number, number], withDots: boolean) => (r: Rng, photos: Tex[]): Scene => {
  const w = wide, h = w * 0.7, bend = r() < 0.5 ? 0 : between(r, 0.002, 0.012) * (w / 0.28), tex = pick(r, photos);
  const p: Piece[] = [...behind(r)];
  const N = 12;
  const depth = (a: number) => -bend * (1 - (2 * a - 1) ** 2);
  for (let i = 0; i < N; i++) {
    const a = i / N, b = (i + 1) / N;
    const cut: Tex = { w: Math.floor(tex.w / N) + 1, h: tex.h, d: new Float32Array((Math.floor(tex.w / N) + 1) * tex.h) };
    for (let y = 0; y < cut.h; y++) for (let x = 0; x < cut.w; x++) cut.d[y * cut.w + x] = tex.d[y * tex.w + Math.min(tex.w - 1, Math.round(a * tex.w) + x)]!;
    p.push(quad([(a - 0.5) * w, -h / 2, depth(a)], [w / N, 0, depth(b) - depth(a)], [0, h, 0], cut, { light: 0.9, grid: withDots ? { pitch: 0.00017, depth: 0.5, kind: 'dots' } : undefined }));
  }
  // The hand.
  p.push(...box([w * 0.45, h * 0.45, 0.01], [0.07, 0.09, 0.03], 0.3, () => wall(r, 150)));
  return { pieces: p, at: [0, 0, 0], dist: w / between(r, share[0], share[1]) / 1.33, height: 0, step: [0.1, 0.35], ambient: 1 };
};
const tv = (r: Rng, photos: Tex[]): Scene => {
  const w = 0.95, h = 0.54;
  return {
    pieces: [
      quad([-4, -1.7, 0.06], [8, 0, 0], [0, 3.2, 0], wall(r, between(r, 140, 205), 40)),
      quad([-4, 1.5, -5], [8, 0, 0], [0, 0, 5.06], floorTex(r)),
      ...box([0, 0, 0.03], [w + 0.04, h + 0.04, 0.05], 0, () => blank(8, 8, 25)),
      quad([-w / 2, -h / 2, 0], [w, 0, 0], [0, h, 0], pick(r, photos), { lamp: true, grid: PIXELS(w / 1920) }),
    ],
    at: [0, 0, 0], dist: w / between(r, 0.65, 0.95) / 1.33, height: 0, step: bigStep, ambient: between(r, 0.4, 0.9),
  };
};

export type SceneName = keyof typeof SCENES;
/** `genuine`: must not be refused as a screen; otherwise a picture of a picture. */
export const SCENES = {
  'machine in a hall': { genuine: true, make: machineRoom },
  'long aisle': { genuine: true, make: aisle },
  'storage racks': { genuine: true, make: racks },
  'gate and building, 14 to 25 m': { genuine: true, make: gate },
  'far building only, 15 to 25 m': { genuine: true, make: farFacade },
  'electrical cabinet': { genuine: true, make: cabinet },
  'fire extinguisher on a wall': { genuine: true, make: extinguisher },
  'control panel, near': { genuine: true, make: controlPanel },
  'bench with tools, near': { genuine: true, make: benchTop },
  'notice board, near': { genuine: true, make: boardOnWall(true) },
  'notice board with the room': { genuine: true, make: boardOnWall(false) },
  'shutter or mesh door, near': { genuine: true, make: meshDoor },
  'dark room': { genuine: true, make: darkRoom },
  'name plate, close-up': { genuine: true, make: namePlate },
  'laptop on a desk': { genuine: false, make: laptop([0.5, 0.8], 0.8) },
  'laptop on a desk, dim room': { genuine: false, make: laptop([0.5, 0.8], 0.35) },
  'laptop filling the picture': { genuine: false, make: laptop([1.02, 1.3], 0.7) },
  'desk monitor': { genuine: false, make: monitor },
  'phone screen': { genuine: false, make: phoneScreen },
  'printed photo, A4 in the hand': { genuine: false, make: print(0.28, [0.55, 0.95], true) },
  'small print, 6 x 4 inch': { genuine: false, make: print(0.15, [0.6, 0.95], false) },
  'print filling the picture': { genuine: false, make: print(0.28, [1.05, 1.3], false) },
  'wall television': { genuine: false, make: tv },
} as const satisfies Record<string, { genuine: boolean; make: (r: Rng, photos: Tex[]) => Scene }>;

// ---- Two views -------------------------------------------------------------------------------------------------

export type View = { step?: number; /** The step as a share of the distance. */ share?: number; blur?: number; noise?: number; landscape?: boolean; detail?: boolean };
/** 26 mm lens (35 mm film): the focal length is 0.6 of the diagonal. */
const FOCAL = 26 / 43.27;
const FULL = 4000;

const photoCache = new Map<number, Tex>();
/** The pictures shown on screens and prints: other scenes of this file, drawn larger. */
export function photosFor(seeds: readonly number[]): Tex[] {
  return seeds.map(s => {
    let t = photoCache.get(s);
    if (!t) {
      const r = rng(9000 + s);
      const scene = pick(r, [machineRoom, aisle, racks, gate])(r);
      const cam = lookAt([0, scene.height, scene.at[2] - scene.dist], scene.at, 0, 0.6 * Math.hypot(480, 360));
      t = { w: 480, h: 360, d: draw(scene.pieces, cam, 480, 360, 2, 1) };
      photoCache.set(s, t);
    }
    return t;
  });
}

export function twoViews(name: SceneName, seed: number, opts: View = {}, photos = photosFor([1, 2, 3, 4])): { first: GreyPicture; second: GreyPicture; step: number; dist: number } {
  const r = rng(seed * 7919 + name.length * 131);
  const scene = SCENES[name].make(r, photos) as Scene;
  const step = opts.step ?? (opts.share ? opts.share * scene.dist : between(r, scene.step[0], scene.step[1]));
  const land = opts.landscape ?? r() < 0.6;
  const w = land ? 320 : 240, h = land ? 240 : 320;
  const near = scene.dist;
  const aim = (k: number): Vec => add(scene.at, [gauss(r) * 0.05 * near * k, gauss(r) * 0.04 * near * k, 0]);
  const c1: Vec = [scene.at[0] + between(r, -0.15, 0.15) * near, scene.at[1] * 0.3 + scene.height + between(r, -0.05, 0.05) * near, scene.at[2] - near];
  // One step to the side: also a little up, down, forward and back, and the picture aimed again.
  const c2: Vec = add(c1, [step, gauss(r) * 0.06 * Math.max(step, 0.03), gauss(r) * 0.12 * Math.max(step, 0.03)]);
  // The phone's true focal length is not quite what it writes in the picture, changes a little with the focus, and lenses bend.
  const f = FOCAL * Math.hypot(w, h) * between(r, 0.93, 1.07), bend = between(r, -0.012, 0.012);
  const cams: Camera[] = [lookAt(c1, aim(1), gauss(r) * 0.03, f), { ...lookAt(c2, aim(1.2), gauss(r) * 0.04, f * between(r, 0.985, 1.015)), bend }];
  cams[0]!.bend = bend;
  const pics = cams.map((cam, i) => {
    const loss: Loss = {
      noise: (opts.noise ?? between(r, 1.2, 3)) * (scene.ambient < 0.2 ? 2.2 : 1),
      blur: opts.blur ?? between(r, 0.45, 0.9),
      gain: (i ? between(r, 0.8, 1.2) : between(r, 0.9, 1.1)) * (scene.ambient < 0.2 ? 1.6 : 1),
      gamma: between(r, 0.92, 1.08),
      quality: between(r, 1, 3),
    };
    const data = finish(draw(scene.pieces, cam, w, h, 2, scene.ambient), w, h, loss, r);
    let detail: Uint8Array | null = null;
    const n = 256;
    if (opts.detail !== false) {
      const k = FULL / 320, big = { ...cam, f: cam.f * k };
      const X = (w * k - n) / 2, Y = (h * k - n) / 2;
      // Only the pieces the cut can show, to keep the drawing short.
      const hit = new Set<Piece>();
      for (let j = 0; j <= 8; j++) for (let q = 0; q <= 8; q++) {
        const px = (X + (n * q) / 8 - (w * k) / 2) / big.f, py = (Y + (n * j) / 8 - (h * k) / 2) / big.f;
        const [A, B, C] = big.r;
        cast(scene.pieces, big.c, [A[0] * px + B[0] * py + C[0], A[1] * px + B[1] * py + C[1], A[2] * px + B[2] * py + C[2]], 1, false, hit);
      }
      detail = finish(draw([...hit], big, n, n, 3, scene.ambient, X, Y, { w: w * k, h: h * k, fine: true }), n, n, { ...loss, noise: loss.noise * 1.3, blur: 0.55 + (opts.blur ?? 0) * 6, quality: loss.quality * 1.5 }, r);
    }
    return { width: w, height: h, data, focal35: 26, detail, detailSize: detail ? n : 0 } satisfies GreyPicture;
  });
  return { first: pics[0]!, second: pics[1]!, step, dist: near };
}
