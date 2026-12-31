"""make.py: the Autopilot mod's parts, made from nothing: their shapes (the game's own .mu format), their pictures and their settings,
into src/Autopilot/Parts. A box for the side of a rocket and rings to go between its stages; both carry a small ball that shows the
horizon and a light that shows what the autopilot is doing (a mesh of its own, "lamp", which the mod colours).

  python make.py [look=FOLDER]      (look: pictures of the parts as they will be, drawn here, to be judged without starting the game)

Lengths in metres; x across (to the right as one looks at its face), y up, z out from the rocket's side. (The game's axes are the other
hand's: its x is turned round as the file is written.) Needs numpy and Pillow."""
import math
import os
import struct
import sys

import numpy as np
from PIL import Image, ImageDraw, ImageFilter, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
OUT = os.path.join(HERE, "..", "..", "src", "Autopilot", "Parts")
SIZE = 2048                       # the picture every part shares
rng = np.random.default_rng(7)


# ---------------------------------------------------------------- shapes

class Shape:
    """Triangles with their normals and their places in the picture. A face's corners go round clockwise as seen from outside."""
    def __init__(self): self.v, self.n, self.t, self.f = [], [], [], []

    def add(self, places, normals, uvs, faces):
        base = len(self.v)
        self.v += [tuple(map(float, p)) for p in places]; self.n += [tuple(map(float, q)) for q in normals]; self.t += [tuple(map(float, u)) for u in uvs]
        for a, b, c in faces:
            pa, pb, pc = (np.array(places[k], float) for k in (a, b, c))
            face = np.cross(pb - pa, pc - pa)
            if np.linalg.norm(face) < 1e-12: continue
            out = np.array(normals[a], float) + np.array(normals[b], float) + np.array(normals[c], float)
            self.f.append((base + a, base + b, base + c) if np.dot(face, out) > 0 else (base + a, base + c, base + b))

    def moved(self, turn=None, by=(0, 0, 0)):
        m = np.eye(3) if turn is None else np.array(turn, float); s = Shape()
        s.v = [tuple(m @ np.array(p) + np.array(by)) for p in self.v]; s.n = [tuple(m @ np.array(q)) for q in self.n]; s.t = list(self.t); s.f = list(self.f)
        return s

    def join(self, o):
        base = len(self.v); self.v += o.v; self.n += o.n; self.t += o.t; self.f += [(a + base, b + base, c + base) for a, b, c in o.f]; return self


def strip(rows, closed=True):
    """A skin through rows of points; each row: (places, normals, uvs), all as long."""
    places, normals, uvs, faces = [], [], [], []; n = len(rows[0][0])
    for p, q, u in rows: places += list(p); normals += list(q); uvs += list(u)
    for r in range(len(rows) - 1):
        for i in range(n if closed else n - 1):
            j = (i + 1) % n; a, b, c, d = r * n + i, r * n + j, (r + 1) * n + j, (r + 1) * n + i
            faces += [(a, b, c), (a, c, d)]
    return places, normals, uvs, faces


def rounded(w, h, r, corner=5):
    """A rectangle with round corners, going round: (x, y) and the way outward at each."""
    out = []
    for cx, cy, start in ((w / 2 - r, h / 2 - r, 0), (-w / 2 + r, h / 2 - r, 90), (-w / 2 + r, -h / 2 + r, 180), (w / 2 - r, -h / 2 + r, 270)):
        for k in range(corner + 1):
            a = math.radians(start + 90 * k / corner); out.append((cx + r * math.cos(a), cy + r * math.sin(a), math.cos(a), math.sin(a)))
    return out


def region(name):
    x0, y0, x1, y1 = REGIONS[name]; return x0 / SIZE, 1 - y0 / SIZE, x1 / SIZE, 1 - y1 / SIZE


def into(name, a, b):
    """A place in one of the picture's regions, a across and b down, 0 to 1."""
    u0, v0, u1, v1 = region(name); return u0 + (u1 - u0) * a, v0 + (v1 - v0) * b


def turned(profile, uv, sides, back=False):
    """A body turned about z (or, for the rings, y): profile points (radius, height, normal's radial and height part); uv(angle 0..1, k) -> place."""
    rows = []
    for k, (r, h, nr, nh) in enumerate(profile):
        ring, norm, tex = [], [], []
        for i in range(sides + 1):
            a = 2 * math.pi * i / sides; c, s = math.cos(a), math.sin(a)
            ring.append((r * c, r * s, h)); norm.append((nr * c, nr * s, nh)); tex.append(uv(i / sides, k, r * c, r * s))
        rows.append((ring, norm, tex))
    return strip(rows, closed=False)


def bolt(x, y, z, r=0.0075, h=0.004, sides=6):
    s = Shape(); u = lambda a, k, px, py: into("bolt", 0.5 + 0.45 * px / r, 0.5 - 0.45 * py / r)
    s.add(*turned([(r, 0, 1, 0), (r, h * 0.7, 1, 0)], u, sides)); s.add(*turned([(r, h * 0.7, .5, .85), (r * 0.75, h, .1, 1), (0.0001, h, 0, 1)], u, sides))
    return s.moved(by=(x, y, z))


def ball(R, rise, sides=40, steps=9):
    """The little horizon ball under its glass: a cap of a sphere, R across at its foot, standing out by rise."""
    s = Shape(); big = (R * R + rise * rise) / (2 * rise); prof = []
    for k in range(steps + 1):
        r = R * math.cos(k / steps * math.pi / 2); h = math.sqrt(max(0, big * big - r * r)) - (big - rise); prof.append((max(r, 1e-4), h, r / big, math.sqrt(max(0, 1 - (r / big) ** 2))))
    s.add(*turned(prof, lambda a, k, px, py: into("ball", 0.5 + 0.5 * px / R, 0.5 - 0.5 * py / R), sides)); return s


def collar(inner, outer, high, name, sides=40):
    """A ring that stands out round something, its edges rounded."""
    s = Shape(); b = min(0.004, 0.3 * (outer - inner), high * 0.45); d = .7071
    prof = [(outer, 0, 1, 0), (outer, high - b, 1, 0), (outer - b * .3, high - b * .3, d, d), (outer - b, high, 0, 1), (inner + b, high, 0, 1), (inner + b * .3, high - b * .3, -d, d), (inner, high - b, -1, 0), (inner, 0, -1, 0)]
    total = [0]
    for p, q in zip(prof, prof[1:]): total.append(total[-1] + math.hypot(q[0] - p[0], q[1] - p[1]))
    s.add(*turned(prof, lambda a, k, px, py: into(name, a, total[k] / total[-1]), sides)); return s


def box():
    """The box for a rocket's side: rounded edges, a sunk dark face with the ball, its light round it, switches and bolts."""
    W, H, D, r, b = 0.30, 0.40, 0.115, 0.030, 0.014; body, lamp = Shape(), Shape()
    def loop(w, h, rr, z, nz, na, uv):
        ps = rounded(w, h, max(rr, 0.002)); return [(x, y, z) for x, y, _, _ in ps], [(nx * na, ny * na, nz) for _, _, nx, ny in ps], [uv(x, y, i / len(ps)) for i, (x, y, _, _) in enumerate(ps)]
    front = lambda x, y, i: into("front", 0.5 + x / W, 0.5 - y / H)
    wall = lambda z: (lambda x, y, i: into("side", i, 1 - z / D))
    d = .7071
    def close(rows):          # (the first corner again at the end, with its own place in the picture)
        out = []
        for p, n, t in rows: u0, v0, u1, v1 = region("side"); out.append((p + [p[0]], n + [n[0]], t + [(u1, t[0][1])]))
        return out
    body.add(*strip(close([loop(W, H, r, -0.012, 0, 1, wall(-0.0)), loop(W, H, r, D - b, 0, 1, wall(D - b))]), closed=False))
    body.add(*strip([loop(W, H, r, D - b, 0, 1, front), loop(W - b * .59, H - b * .59, r - b * .29, D - b * .29, d, d, front), loop(W - 2 * b, H - 2 * b, r - b, D, 1, 0, front)]))
    # the frame, the step down to the face, the face
    fw, fh, fr, sunk = W - 0.062, H - 0.062, 0.016, 0.007
    a, c = loop(W - 2 * b, H - 2 * b, r - b, D, 1, 0, front), loop(fw, fh, fr, D, 1, 0, front); body.add(*strip([a, c]))
    inner = lambda z: ([(x, y, z) for x, y, _, _ in rounded(fw, fh, fr)], [(-nx, -ny, 0.2) for _, _, nx, ny in rounded(fw, fh, fr)], [front(x, y, 0) for x, y, _, _ in rounded(fw, fh, fr)])
    body.add(*strip([inner(D), inner(D - sunk)]))
    face = loop(fw, fh, fr, D - sunk, 1, 0, front); n = len(face[0]); body.add(face[0] + [(0, 0, D - sunk)], face[1] + [(0, 0, 1)], face[2] + [front(0, 0, 0)], [(i, (i + 1) % n, n) for i in range(n)])
    z = D - sunk; top = 0.055
    body.join(ball(0.066, 0.026).moved(by=(0, top, z + 0.004))); body.join(collar(0.064, 0.0735, 0.010, "metal").moved(by=(0, top, z)))
    lamp.join(collar(0.0745, 0.0865, 0.0075, "lamp").moved(by=(0, top, z)))
    for x in (-0.135, 0.135):
        for y in (-0.185, 0.185): body.join(bolt(x * 0.985, y * 0.985, D - 0.0005))
    # three switches in a row under its name
    for k, x in enumerate((-0.062, 0.0, 0.062)):
        body.join(collar(0.0001, 0.0105, 0.004, "metal", 14).moved(by=(x, -0.128, z)))
        lean = math.radians(22 if k == 1 else -22); tilt = [[1, 0, 0], [0, math.cos(lean), -math.sin(lean)], [0, math.sin(lean), math.cos(lean)]]
        body.join(collar(0.0001, 0.0042, 0.021, "metal", 10).moved(tilt, (x, -0.128, z + 0.002)))
    # the plugs in its foot
    down = [[1, 0, 0], [0, 0, -1], [0, 1, 0]]
    for x in (-0.075, 0.0, 0.075): body.join(collar(0.012, 0.021, 0.020, "metal", 18).moved(down, (x, -H / 2 + 0.002, D * 0.45)))
    return body, lamp, (W, H, D)


def ring(size, high, tiles):
    """A ring to go between stages: a wall with rounded lips and a band set back, closed above and below; the ball on its front, four lights round it."""
    R = size / 2; body, lamp = Shape(), Shape(); lip, back, sides = 0.030, 0.010 + 0.004 * tiles, 24 * tiles + 24; h = high / 2; b = 0.006
    up = [[1, 0, 0], [0, 0, 1], [0, -1, 0]]      # (z of the turned bodies made y)
    prof = [(R - b, -h, 0.4, -0.9), (R, -h + b, 1, 0), (R, -h + lip - .003, 1, 0), (R - back, -h + lip + .004, .8, .6), (R - back, h - lip - .004, .8, -.6), (R, h - lip + .003, 1, 0), (R, h - b, 1, 0), (R - b, h, .4, .9)]
    flat = [(R - back, -h + lip + .004, 1, 0), (R - back, h - lip - .004, 1, 0)]
    wall = lambda a, y: into("band", 0, 0.5 - y / high)[1]
    u0, _, u1, _ = region("band")
    def skin(points):
        rows = []
        for r, y, nr, ny in points:
            ringp, norm, tex = [], [], []
            for i in range(sides + 1):
                a = 2 * math.pi * i / sides; ringp.append((r * math.sin(a), y, r * math.cos(a))); norm.append((nr * math.sin(a), ny, nr * math.cos(a))); tex.append((i / sides, wall(0, y)))
            rows.append((ringp, norm, tex))
        return rows
    def lay(rows):               # (the band goes several times round: each piece keeps to the picture's band)
        per = sides // tiles
        for k in range(tiles):
            part = [(p[k * per:(k + 1) * per + 1], n[k * per:(k + 1) * per + 1], [(u0 + (u1 - u0) * j / per, t[k * per + j][1]) for j in range(per + 1)]) for p, n, t in rows]
            body.add(*strip(part, closed=False))
    assert sides % tiles == 0
    lay(skin(prof[:2])); lay(skin(prof[1:3])); lay(skin(prof[2:4])); lay(skin(flat)); lay(skin(prof[4:6])); lay(skin(prof[5:7])); lay(skin(prof[6:8]))
    for s, y in ((1, h), (-1, -h)):
        rr = [R - b, R * 0.80, R * 0.79, 0.0001]; yy = [y, y, y - s * 0.02, y - s * 0.02]
        for k in range(3):
            rows = []
            for q in (k, k + 1):
                ny = (0, s, 0) if k != 1 else None; ps, ns, ts = [], [], []
                for i in range(sides + 1):
                    a = 2 * math.pi * i / sides; x, z = rr[q] * math.sin(a), rr[q] * math.cos(a); ps.append((x, yy[q], z)); ns.append(ny or (-math.sin(a), 0.2 * s, -math.cos(a))); ts.append(into("cap", 0.5 + 0.5 * x / R, 0.5 - 0.5 * z / R))
                rows.append((ps, ns, ts))
            body.add(*strip(rows, closed=False))
    # what stands on the band's front: the ball in its mount
    at = R - back; grow = 1.0
    mount = collar(0.0001, 0.070 * grow, 0.012, "metal", 40).join(ball(0.056 * grow, 0.022).moved(by=(0, 0, 0.012))).join(collar(0.055 * grow, 0.0625 * grow, 0.020, "metal"))
    body.join(mount.moved(by=(0, 0, at - 0.004)))
    # the lights: bars that follow the wall, a fifth of the way round between them
    for k in range(4 if tiles == 1 else 4 * tiles):
        many = 4 if tiles == 1 else 4 * tiles; mid = 2 * math.pi * (k + 0.5) / many; wide = 0.20 / R; tall = 0.011; out = at + 0.007; rows = []
        steps = 8; cut = [(at - .002, -tall, 0, -1), (out, -tall, .7, -.7), (out + .001, 0, 1, 0), (out, tall, .7, .7), (at - .002, tall, 0, 1)]
        for r, y, nr, ny in cut:
            ps, ns, ts = [], [], []
            for i in range(steps + 1):
                a = mid + wide * (i / steps - .5); ps.append((r * math.sin(a), y, r * math.cos(a))); ns.append((nr * math.sin(a), ny, nr * math.cos(a))); ts.append(into("lamp", i / steps, 0.5 + y / tall * 0.4))
            rows.append((ps, ns, ts))
        lamp.add(*strip(rows, closed=False))
        for e in (0, steps):
            a = mid + wide * (e / steps - .5); way = -1 if e == 0 else 1; ps = [(r * math.sin(a), y, r * math.cos(a)) for r, y, _, _ in cut]; lamp.add(ps, [(way * math.cos(a), 0, -way * math.sin(a))] * 5, [into("lamp", .5, .5)] * 5, [(0, 1, 2), (0, 2, 3), (0, 3, 4)])
    return body, lamp, (R, high)


# ---------------------------------------------------------------- the game's model file

def tangents(s):
    v, n, t = np.array(s.v), np.array(s.n), np.array(s.t); n = n / np.maximum(1e-9, np.linalg.norm(n, axis=1))[:, None]
    tan, bit = np.zeros_like(v), np.zeros_like(v)
    for a, b, c in s.f:
        e1, e2, d1, d2 = v[b] - v[a], v[c] - v[a], t[b] - t[a], t[c] - t[a]; det = d1[0] * d2[1] - d2[0] * d1[1]
        if abs(det) < 1e-14: continue
        x, y = (e1 * d2[1] - e2 * d1[1]) / det, (e2 * d1[0] - e1 * d2[0]) / det
        for k in (a, b, c): tan[k] += x; bit[k] += y
    tan -= n * np.sum(n * tan, axis=1)[:, None]; size = np.linalg.norm(tan, axis=1); poor = size < 1e-9
    tan[poor] = np.cross(n[poor], (0.3, 0.5, 0.8)); tan /= np.linalg.norm(tan, axis=1)[:, None]
    hand = np.where(np.sum(np.cross(n, tan) * bit, axis=1) < 0, -1.0, 1.0)
    return n, np.concatenate([tan, hand[:, None]], axis=1)


class Writer:
    def __init__(self): self.b = bytearray()
    def i(self, *v): self.b += struct.pack("<%di" % len(v), *v); return self
    def f(self, *v): self.b += struct.pack("<%df" % len(v), *v); return self
    def q(self, v): self.b += struct.pack("<?", v); return self
    def s(self, t):
        d = t.encode("utf-8"); n = len(d)
        while n > 127: self.b.append(n & 127 | 128); n >>= 7
        self.b.append(n); self.b += d; return self
    def head(self, name): return self.s(name).f(0, 0, 0).f(0, 0, 0, 1).f(1, 1, 1).i(24).s("Untagged").i(0)
    def mesh(self, s):
        n, t = tangents(s); self.i(13, len(s.v), 1).i(14).f(*np.array(s.v).ravel()).i(15).f(*np.array(s.t).ravel()).i(17).f(*n.ravel()).i(18).f(*t.ravel()).i(19, 3 * len(s.f)).i(*np.array(s.f).ravel()).i(22); return self


def hull(points, sides):
    """A plain body for bumping into: a prism of so many sides."""
    s = Shape(); R, h = points
    for y, k in ((-h / 2, -1), (h / 2, 1)):
        ps = [(R * math.sin(2 * math.pi * i / sides), y, R * math.cos(2 * math.pi * i / sides)) for i in range(sides)]; s.add(ps + [(0, y, 0)], [(0, k, 0)] * (sides + 1), [(0, 0)] * (sides + 1), [(i, (i + 1) % sides, sides) for i in range(sides)])
    rows = []
    for y in (-h / 2, h / 2): ps = [(R * math.sin(2 * math.pi * i / sides), y, R * math.cos(2 * math.pi * i / sides)) for i in range(sides)]; rows.append((ps, [(p[0], 0, p[2]) for p in ps], [(0, 0)] * sides))
    s.add(*strip(rows)); return s


def mirrored(s):
    o = Shape(); o.v = [(-x, y, z) for x, y, z in s.v]; o.n = [(-x, y, z) for x, y, z in s.n]; o.t = list(s.t); o.f = [(a, c, b) for a, b, c in s.f]; return o


def model(name, body, lamp, bump):
    body, lamp = mirrored(body), mirrored(lamp)
    w = Writer().i(76543, 5).s(name); w.head(name)
    w.i(0).head("body").i(7).mesh(body).i(8).q(True).q(True).i(1, 0).i(1)
    w.i(0).head("lamp").i(7).mesh(lamp).i(8).q(True).q(True).i(1, 1).i(1)
    w.i(0).head("collider")
    if bump[0] == "box": w.i(28).q(False).f(*bump[1]).f(*bump[2])
    else: w.i(25).q(False).q(True).mesh(mirrored(hull(bump[1], 20)))
    w.i(1)
    flat = (1, 1, 0, 0)
    w.i(10, 2)
    w.s("autopilot").s("KSP/Bumped Specular").i(5).s("_MainTex").i(4).i(0).f(*flat).s("_BumpMap").i(4).i(1).f(*flat).s("_Color").i(0).f(1, 1, 1, 1).s("_SpecColor").i(0).f(.55, .56, .58, 1).s("_Shininess").i(3).f(.35)
    w.s("autopilotLamp").s("KSP/Emissive/Specular").i(5).s("_MainTex").i(4).i(0).f(*flat).s("_SpecColor").i(0).f(.6, .6, .6, 1).s("_Shininess").i(3).f(.5).s("_Emissive").i(4).i(2).f(*flat).s("_EmissiveColor").i(0).f(0, 0, 0, 1)
    w.i(12, 3).s("autopilot.png").i(0).s("autopilotNRM.png").i(1).s("autopilotGlow.png").i(0)
    return bytes(w.b)


# ---------------------------------------------------------------- the pictures

REGIONS = {"band": (0, 0, 2048, 224), "cap": (0, 240, 880, 1120), "front": (900, 240, 1500, 1040), "side": (0, 1140, 2048, 1330), "ball": (1520, 240, 1920, 640), "metal": (1520, 660, 1840, 760),
           "lamp": (1520, 780, 2030, 860), "bolt": (1860, 660, 1960, 760)}


def noise(w, h, cell, wrap=False):
    """Soft blotches, so many pixels wide, -1 to 1."""
    gw, gh = max(2, w // cell), max(2, h // cell); g = rng.normal(size=(gh, gw)).astype(np.float32)
    if wrap: g = np.concatenate([g, g[:, :1]], axis=1); w2 = int(w * (gw + 1) / gw)
    else: w2 = w
    a = np.asarray(Image.fromarray(g).resize((w2, h), Image.BICUBIC))[:, :w]; return a / max(1e-6, np.abs(a).max())


def soft(a, by):
    """Blurred, so many pixels."""
    n = int(3 * by + 1); k = np.exp(-.5 * (np.arange(-n, n + 1) / by) ** 2); k /= k.sum()
    for axis in (0, 1): a = sum(np.roll(a, j - n, axis) * float(w) for j, w in enumerate(k))
    return a.astype(np.float32)


def font(size, bold=True):
    for name in (("bahnschrift.ttf", "arialbd.ttf") if bold else ("bahnschrift.ttf", "arial.ttf")):
        try: return ImageFont.truetype(name, size)
        except OSError: pass
    return ImageFont.load_default()


def paint():
    """The one picture: colour with its shine, the heights its bumps are worked out from, and what glows."""
    colour = Image.new("RGB", (SIZE, SIZE), (150, 152, 154)); shine = Image.new("L", (SIZE, SIZE), 90); height = Image.new("F", (SIZE, SIZE), 0.0)
    c, s, h = ImageDraw.Draw(colour), ImageDraw.Draw(shine), ImageDraw.Draw(height)
    white, grey, dark, black = (206, 207, 204), (128, 131, 134), (46, 48, 52), (24, 25, 27)
    def rivets(points, r=2.6):
        for x, y in points: h.ellipse((x - r, y - r, x + r, y + r), fill=1.4); s.ellipse((x - r, y - r, x + r, y + r), fill=150)
    def seam(a, b, wide=3): h.line((*a, *b), fill=-2.2, width=wide); c.line((*a, *b), fill=(92, 94, 96), width=max(1, wide - 1))

    # ---- the rings' wall: white lips, a dark band of panels with a hatch, vents and a stripe
    x0, y0, x1, y1 = REGIONS["band"]; c.rectangle((x0, y0, x1, y1), fill=white); s.rectangle((x0, y0, x1, y1), fill=95)
    e0, e1 = y0 + 34, y1 - 34; c.rectangle((x0, e0, x1, e1), fill=dark); s.rectangle((x0, e0, x1, e1), fill=70)
    n = 8; w = (x1 - x0) / n
    for k in range(n):
        a = x0 + k * w; seam((a, e0), (a, e1), 4); rivets([(a + 12, y) for y in range(e0 + 14, e1 - 6, 21)] + [(a + w - 12, y) for y in range(e0 + 14, e1 - 6, 21)]); rivets([(a + 12 + j * 23.2, yy) for j in range(1, 10) for yy in (e0 + 9, e1 - 9)], 2.0)
        if k % 4 == 1:      # a hatch
            box_ = (a + 60, e0 + 34, a + w - 60, e1 - 34); c.rounded_rectangle(box_, 10, fill=(70, 73, 78), outline=(30, 31, 33), width=3); h.rounded_rectangle(box_, 10, fill=1.6, outline=-2.0, width=3)
            rivets([(box_[0] + 11, box_[1] + 11), (box_[2] - 11, box_[1] + 11), (box_[0] + 11, box_[3] - 11), (box_[2] - 11, box_[3] - 11)], 3.2)
        if k % 4 == 3:      # vents
            for j in range(6): r = (a + 66, e0 + 40 + j * 13, a + w - 66, e0 + 46 + j * 13); c.rounded_rectangle(r, 3, fill=black); h.rounded_rectangle(r, 3, fill=-3.5)
    for y in (y0 + 14, y1 - 14): rivets([(x, y) for x in range(x0 + 16, x1, 32)], 2.4)
    f = font(30)
    for k in (2, 6): c.text((x0 + (k + .5) * w, (e0 + e1) / 2), "AUTOPILOT", font=f, fill=(188, 190, 190), anchor="mm")

    # ---- a ring's ends: a flange with bolts, ribs and boxes inside
    x0, y0, x1, y1 = REGIONS["cap"]; m, R = (x0 + x1) / 2, (x1 - x0) / 2; my = (y0 + y1) / 2
    c.rectangle((x0, y0, x1, y1), fill=grey); s.rectangle((x0, y0, x1, y1), fill=80); q = R * 0.79; c.ellipse((m - q, my - q, m + q, my + q), fill=(58, 60, 64)); s.ellipse((m - q, my - q, m + q, my + q), fill=55)
    for k in range(48): a = 2 * math.pi * k / 48; rivets([(m + R * .90 * math.cos(a), my + R * .90 * math.sin(a))], 5)
    for k in range(12):
        a = 2 * math.pi * k / 12; p0, p1 = (m + R * .30 * math.cos(a), my + R * .30 * math.sin(a)), (m + q * math.cos(a), my + q * math.sin(a)); c.line((*p0, *p1), fill=(84, 87, 92), width=9); h.line((*p0, *p1), fill=2.5, width=9)
    for k, (a, wide, deep) in enumerate(((.26, 74, 50), (1.3, 92, 40), (2.36, 60, 60), (3.4, 88, 46), (4.45, 66, 56), (5.5, 84, 44))):
        bx, by = m + R * .56 * math.cos(a), my + R * .56 * math.sin(a); r = (bx - wide / 2, by - deep / 2, bx + wide / 2, by + deep / 2); c.rounded_rectangle(r, 6, fill=((150, 128, 70) if k % 3 == 0 else (92, 98, 104)), outline=(30, 31, 33), width=2); h.rounded_rectangle(r, 6, fill=3.0)
        c.line((bx, by, m, my), fill=(140, 60, 40) if k % 2 else (40, 44, 50), width=5); h.line((bx, by, m, my), fill=1.8, width=5)
    c.ellipse((m - R * .24, my - R * .24, m + R * .24, my + R * .24), fill=(104, 107, 112), outline=(36, 37, 40), width=3); h.ellipse((m - R * .24, my - R * .24, m + R * .24, my + R * .24), fill=3.5)
    for k in range(10): a = 2 * math.pi * k / 10; rivets([(m + R * .20 * math.cos(a), my + R * .20 * math.sin(a))], 4)

    # ---- the box's front: a white frame, a dark face, the name, marks at the switches
    x0, y0, x1, y1 = REGIONS["front"]; W, H = x1 - x0, y1 - y0; px = W / 0.30
    c.rectangle((x0, y0, x1, y1), fill=white); s.rectangle((x0, y0, x1, y1), fill=95); fx, fy = 0.031 * px, 0.031 * px
    r = (x0 + fx, y0 + fy, x1 - fx, y1 - fy); c.rounded_rectangle(r, 0.016 * px, fill=dark); s.rounded_rectangle(r, 0.016 * px, fill=60)
    mx = (x0 + x1) / 2; at = lambda y: (y0 + y1) / 2 - y * px
    c.text((mx, at(-0.066)), "AUTOPILOT", font=font(62), fill=(222, 223, 220), anchor="mm")
    c.line((mx - 0.100 * px, at(-0.092), mx + 0.100 * px, at(-0.092)), fill=(96, 99, 104), width=3)
    for x, t in ((-0.062, "NAV"), (0.0, "ENG"), (0.062, "RCS")): c.text((mx + x * px, at(-0.156)), t, font=font(21), fill=(170, 172, 172), anchor="mm")
    for k in range(5):           # (a grille each side of the ball)
        for sx in (-1, 1): r = (mx + sx * 0.1015 * px - 9, at(0.055) - 44 + k * 20, mx + sx * 0.1015 * px + 9, at(0.055) - 34 + k * 20); c.rounded_rectangle(r, 4, fill=black); h.rounded_rectangle(r, 4, fill=-3.0)
    c.text((mx, at(0.152)), "AP-1", font=font(24), fill=(150, 152, 154), anchor="mm")

    # ---- its sides
    x0, y0, x1, y1 = REGIONS["side"]; c.rectangle((x0, y0, x1, y1), fill=white); s.rectangle((x0, y0, x1, y1), fill=95); seam((x0, y0 + 60), (x1, y0 + 60)); rivets([(x, y0 + 82) for x in range(x0 + 20, x1, 40)]); c.rectangle((x0, y1 - 26, x1, y1), fill=grey)

    # ---- the ball: sky above, ground below, lines as on the game's own
    x0, y0, x1, y1 = REGIONS["ball"]; m, my, R = (x0 + x1) / 2, (y0 + y1) / 2, (x1 - x0) / 2; yy, xx = np.mgrid[y0:y1, x0:x1]; v = (my - yy) / R; u = (xx - m) / R; z = np.sqrt(np.clip(1 - u * u - v * v, 0, 1))
    lean = math.radians(-12); v2, z2 = v * math.cos(lean) + z * math.sin(lean), -v * math.sin(lean) + z * math.cos(lean); roll = math.radians(9); u3, v3 = u * math.cos(roll) + v2 * math.sin(roll), -u * math.sin(roll) + v2 * math.cos(roll)
    pitch, head = np.degrees(np.arcsin(np.clip(v3, -1, 1))), np.degrees(np.arctan2(u3, z2)); sky = np.stack([40 + 30 * (1 - np.clip(pitch, 0, 90) / 90), 104 + 60 * (1 - np.clip(pitch, 0, 90) / 90), 176 + 40 * (1 - np.clip(pitch, 0, 90) / 90)], -1); land = np.stack([150 - .7 * np.clip(-pitch, 0, 90), 92 - .5 * np.clip(-pitch, 0, 90), 40 - .2 * np.clip(-pitch, 0, 90)], -1)
    img = np.where((pitch > 0)[..., None], sky, land)
    def lines(a, step, wide): d = np.abs((a + step / 2) % step - step / 2); return np.clip(1.2 - d / wide, 0, 1)
    mark = np.maximum(lines(pitch, 15, .75) * .55, lines(head, 30, .75 / np.maximum(.2, np.cos(np.radians(pitch)))) * .55); mark = np.maximum(mark, np.clip(1.4 - np.abs(pitch) / 1.1, 0, 1)); img = img * (1 - mark[..., None]) + 238 * mark[..., None]
    img *= (0.72 + 0.28 * np.clip(z, 0, 1))[..., None]; colour.paste(Image.fromarray(np.clip(img, 0, 255).astype(np.uint8)), (x0, y0)); s.rectangle((x0, y0, x1, y1), fill=235)
    way = [(m - 82, my), (m - 34, my), (m - 17, my + 17), (m, my), (m + 17, my + 17), (m + 34, my), (m + 82, my)]
    for wide, tint in ((15, (40, 30, 20)), (9, (252, 192, 44))):
        for p, q in zip(way, way[1:]): c.line((*p, *q), fill=tint, width=wide)
        for x, y in way: c.ellipse((x - wide / 2, y - wide / 2, x + wide / 2, y + wide / 2), fill=tint)

    # ---- bare metal, the light's glass, a bolt's head
    x0, y0, x1, y1 = REGIONS["metal"]; brushed = np.asarray(Image.fromarray(rng.normal(size=(y1 - y0, 24)).astype(np.float32)).resize((x1 - x0, y1 - y0), Image.BICUBIC)) * 7 + 134; colour.paste(Image.fromarray(np.clip(np.stack([brushed, brushed + 2, brushed + 5], -1), 0, 255).astype(np.uint8)), (x0, y0)); s.rectangle((x0, y0, x1, y1), fill=200)
    x0, y0, x1, y1 = REGIONS["lamp"]; c.rectangle((x0, y0, x1, y1), fill=(196, 204, 204)); s.rectangle((x0, y0, x1, y1), fill=220)
    x0, y0, x1, y1 = REGIONS["bolt"]; m, my = (x0 + x1) / 2, (y0 + y1) / 2; c.rectangle((x0, y0, x1, y1), fill=(146, 149, 152)); s.rectangle((x0, y0, x1, y1), fill=190); c.regular_polygon((m, my, 22), 6, fill=(38, 39, 42)); h.regular_polygon((m, my, 22), 6, fill=-3)

    # ---- worn: blotches, dirt in the corners, chips at the edges, scratches; the ball, its glass and the light stay clean
    a = np.asarray(colour).astype(np.float32); g = np.asarray(shine).astype(np.float32); hh = np.asarray(height).copy(); keep = np.ones((SIZE, SIZE), np.float32)
    for name in ("ball", "lamp"): x0, y0, x1, y1 = REGIONS[name]; keep[y0:y1, x0:x1] = 0
    blot = noise(SIZE, SIZE, 170, True) * .5 + noise(SIZE, SIZE, 60, True) * .3 + noise(SIZE, SIZE, 14, True) * .2; a *= (1 + .055 * blot * keep)[..., None]; g *= 1 + .22 * blot * keep
    low = soft(hh, 5) - hh; dirt = np.clip(low, 0, 2) / 2; a *= (1 - .38 * dirt * keep)[..., None]
    grain = rng.normal(size=(SIZE, SIZE)).astype(np.float32); a += (grain * 1.6 * keep)[..., None]
    marks = Image.new("L", (SIZE, SIZE), 0); d = ImageDraw.Draw(marks)
    for _ in range(300): x, y = rng.uniform(0, SIZE, 2); l, t = rng.exponential(26) + 5, rng.normal(0, .5) + (math.pi / 2 if rng.random() < .3 else 0); d.line((x, y, x + l * math.cos(t), y + l * math.sin(t)), fill=int(rng.uniform(14, 52)), width=1)
    m_ = np.asarray(marks.filter(ImageFilter.GaussianBlur(.5))).astype(np.float32) / 255 * keep; a = a * (1 - m_[..., None]) + 172 * m_[..., None]; g += 90 * m_
    out = np.concatenate([np.clip(a, 0, 255), np.clip(g, 0, 255)[..., None]], -1).astype(np.uint8)
    hh = soft(hh, .9) + noise(SIZE, SIZE, 9, True) * .10 * keep; dx = np.roll(hh, -1, 1) - np.roll(hh, 1, 1); dy = np.roll(hh, -1, 0) - np.roll(hh, 1, 0); nx, ny, nz = -dx * .5, dy * .5, np.ones_like(dx); size = np.sqrt(nx * nx + ny * ny + 1); bump = np.stack([nx / size, ny / size, nz / size], -1) * .5 + .5
    glow = np.zeros((SIZE, SIZE, 3), np.uint8); x0, y0, x1, y1 = REGIONS["lamp"]; glow[y0 - 6:y1 + 6, x0 - 6:x1 + 6] = 255
    return Image.fromarray(out, "RGBA"), Image.fromarray(np.clip(bump * 255, 0, 255).astype(np.uint8), "RGB"), Image.fromarray(glow, "RGB")


# ---------------------------------------------------------------- the settings

COMMON = """
	MODULE
	{
		name = ModuleAutopilot
	}
	MODULE
	{
		name = ModuleCommand
		minimumCrew = 0
		requiresTelemetry = False
		hasHibernation = True
		hibernationMultiplier = 0.004
		RESOURCE
		{
			name = ElectricCharge
			rate = 0.03
		}
	}
	MODULE
	{
		name = ModuleSAS
		SASServiceLevel = 3
	}
	MODULE
	{
		name = ModuleDataTransmitter
		antennaType = INTERNAL
		packetInterval = 1.0
		packetSize = 2
		packetResourceCost = 12.0
		requiredResource = ElectricCharge
		antennaPower = 5000
		optimumRange = 2500
		packetFloor = .1
		packetCeiling = 5
	}
"""


def part(name, title, about, nodes, mass, cost, charge, rules, bulk, torque, extra, order):
    wheel = "" if not torque else "\tMODULE\n\t{\n\t\tname = ModuleReactionWheel\n\t\tPitchTorque = %g\n\t\tYawTorque = %g\n\t\tRollTorque = %g\n\t\tRESOURCE\n\t\t{\n\t\t\tname = ElectricCharge\n\t\t\trate = %g\n\t\t}\n\t}\n" % (torque, torque, torque, torque * .06)
    return ("PART\n{\n\tname = %s\n\tmodule = Part\n\tauthor = Ishiaki\n\tMODEL\n\t{\n\t\tmodel = Autopilot/Parts/%s\n\t}\n\trescaleFactor = 1\n%s\tTechRequired = flightControl\n\tentryCost = %d\n\tcost = %d\n\tcategory = Pods\n\tsubcategory = 0\n\ttitle = %s\n\tmanufacturer = STEADLER Engineering Corps\n"
            "\tdescription = %s\n\tattachRules = %s\n\tmass = %g\n\tdragModelType = default\n\tmaximum_drag = 0.2\n\tminimum_drag = 0.15\n\tangularDrag = 1\n\tcrashTolerance = 12\n\tmaxTemp = 1600\n\tvesselType = Probe\n\tbulkheadProfiles = %s\n\ttags = autopilot auto pilot fly navigate guidance computer probe land dock orbit moon planet\n"
            % (name, name, "".join("\t%s\n" % n for n in nodes), cost * 4, cost, title, about, rules, mass, bulk)) + COMMON + wheel + extra + "\tRESOURCE\n\t{\n\t\tname = ElectricCharge\n\t\tamount = %g\n\t\tmaxAmount = %g\n\t}\n}\n" % (charge, charge)


ABOUT = "Flies your rocket to any world, orbit, craft or landing spot you pick."


# ---------------------------------------------------------------- a look at them, without the game

def draw(parts, picture, bump, glow, lampcolour, file, view, w=900, h=900, zoom=1.0, middle=(0, 0, 0)):
    """A plain drawing of the shapes with the picture on them, lit from one side: enough to judge shape and paint by."""
    tex = np.asarray(picture).astype(np.float32) / 255; nor = np.asarray(bump).astype(np.float32) / 255 * 2 - 1; yaw, tilt = map(math.radians, view); ss = 2; w, h = w * ss, h * ss
    ry = np.array([[math.cos(yaw), 0, math.sin(yaw)], [0, 1, 0], [-math.sin(yaw), 0, math.cos(yaw)]]); rx = np.array([[1, 0, 0], [0, math.cos(tilt), -math.sin(tilt)], [0, math.sin(tilt), math.cos(tilt)]]); m = rx @ ry
    img = np.full((h, w, 3), (.20, .22, .25), np.float32); deep = np.full((h, w), -1e9, np.float32); sun = np.array([-.45, .6, .66]); sun /= np.linalg.norm(sun); half = sun + np.array([0, 0, 1.0]); half /= np.linalg.norm(half); k = h * zoom
    for s, lit in parts:
        nn, tt = tangents(s); v = (np.array(s.v) - np.array(middle)) @ m.T; n = nn @ m.T; tan = tt[:, :3] @ m.T; hand = tt[:, 3]; uv = np.array(s.t); X, Y = w / 2 + v[:, 0] * k, h / 2 - v[:, 1] * k
        for a, b, c in s.f:
            area = (X[b] - X[a]) * (Y[c] - Y[a]) - (X[c] - X[a]) * (Y[b] - Y[a])
            if area >= -1e-9: continue
            x0, x1, y0, y1 = max(0, int(min(X[a], X[b], X[c]))), min(w - 1, int(max(X[a], X[b], X[c])) + 1), max(0, int(min(Y[a], Y[b], Y[c]))), min(h - 1, int(max(Y[a], Y[b], Y[c])) + 1)
            if x1 < x0 or y1 < y0: continue
            gx, gy = np.meshgrid(np.arange(x0, x1 + 1) + .5, np.arange(y0, y1 + 1) + .5); wb = ((gx - X[a]) * (Y[c] - Y[a]) - (X[c] - X[a]) * (gy - Y[a])) / area; wc = ((X[b] - X[a]) * (gy - Y[a]) - (gx - X[a]) * (Y[b] - Y[a])) / area; wa = 1 - wb - wc; ok = (wa >= -1e-4) & (wb >= -1e-4) & (wc >= -1e-4)
            if not ok.any(): continue
            z = wa * v[a, 2] + wb * v[b, 2] + wc * v[c, 2]; ok &= z > deep[y0:y1 + 1, x0:x1 + 1]
            if not ok.any(): continue
            W = np.stack([wa[ok], wb[ok], wc[ok]], -1); t = W @ uv[[a, b, c]]; N = W @ n[[a, b, c]]; T = W @ tan[[a, b, c]]; N /= np.linalg.norm(N, axis=1)[:, None]; B = np.cross(N, T) * hand[a]; ix, iy = np.clip((t[:, 0] * SIZE).astype(int), 0, SIZE - 1), np.clip(((1 - t[:, 1]) * SIZE).astype(int), 0, SIZE - 1); q = nor[iy, ix]; N = N * q[:, 2:3] + T * q[:, 0:1] + B * q[:, 1:2]; N /= np.linalg.norm(N, axis=1)[:, None]
            col = tex[iy, ix]; d = np.clip(N @ sun, 0, 1); sp = np.clip(N @ half, 0, 1) ** 45 * col[:, 3] * .55; out = col[:, :3] ** 2.2 * (.16 + .95 * d)[:, None] + sp[:, None]
            if lit is not None: out = out * .5 + np.array(lit)
            img[y0:y1 + 1, x0:x1 + 1][ok] = np.clip(out, 0, 4) ** (1 / 2.2); deep[y0:y1 + 1, x0:x1 + 1][ok] = z[ok]
    Image.fromarray((np.clip(img, 0, 1) * 255).astype(np.uint8)).resize((w // ss, h // ss), Image.LANCZOS).save(file)


def main():
    words = dict(a.split("=", 1) for a in sys.argv[1:] if "=" in a); os.makedirs(OUT, exist_ok=True); picture, bump, glow = paint()
    def save(name, data):
        p = os.path.join(OUT, name)
        with open(p + ".tmp", "wb") as f: f.write(data)
        os.replace(p + ".tmp", p)
    for name, im in (("autopilot.png", picture), ("autopilotNRM.png", bump), ("autopilotGlow.png", glow)): im.save(os.path.join(OUT, name), optimize=True)
    body, lamp, (W, H, D) = box(); save("autopilotBox.mu", model("autopilotBox", body, lamp, ("box", (W, H, D), (0, 0, D / 2))))
    cargo = "\tMODULE\n\t{\n\t\tname = ModuleCargoPart\n\t\tpackedVolume = 25\n\t}\n"
    # (the game turns the z of a node's way round: this one goes into the box's back, its face looks out)
    save("autopilotBox.cfg", part("autopilotBox", "Autopilot", ABOUT, ["node_attach = 0.0, 0.0, 0.0, 0.0, 0.0, 1.0"], .02, 1200, 20, "0,1,0,0,0", "srf", 0, "\tPhysicsSignificance = 1\n" + cargo, 0).encode())
    rings = []
    for name, title, size, high, tiles, prof, k, mass, cost, charge, torque in (("autopilotRing1", "Autopilot Ring (1.25 m)", 1.25, .20, 1, "size1", 1, .08, 1600, 60, 1.5), ("autopilotRing2", "Autopilot Ring (2.5 m)", 2.5, .24, 2, "size2", 2, .22, 2600, 200, 8), ("autopilotRing3", "Autopilot Ring (3.75 m)", 3.75, .28, 3, "size3", 3, .45, 4200, 450, 22)):
        b, l, (R, hh) = ring(size, high, tiles); rings.append((b, l, size)); save(name + ".mu", model(name, b, l, ("hull", (R, hh))))
        save(name + ".cfg", part(name, title, ABOUT, ["node_stack_top = 0.0, %g, 0.0, 0.0, 1.0, 0.0, %d" % (high / 2, k), "node_stack_bottom = 0.0, %g, 0.0, 0.0, -1.0, 0.0, %d" % (-high / 2, k)], mass, cost, charge, "1,0,1,1,0", prof, torque, "", k).encode())
    print("box: %d corners, %d triangles; rings:" % (len(body.v), len(body.f)), [(len(b.v), len(b.f)) for b, _, _ in rings], "; pictures %d KB" % sum(os.path.getsize(os.path.join(OUT, n)) // 1024 for n in os.listdir(OUT) if n.endswith(".png")))
    if "look" in words:
        at = words["look"]; os.makedirs(at, exist_ok=True); green = (.05, .75, .18); draw([(body, None), (lamp, green)], picture, bump, glow, green, os.path.join(at, "box.png"), (-28, 16), zoom=1.9, middle=(0, 0, .05)); b, l, size = rings[0]; draw([(b, None), (l, green)], picture, bump, glow, green, os.path.join(at, "ring.png"), (-24, 24), 1100, 700, zoom=1.05); picture.convert("RGB").save(os.path.join(at, "paint.png"))


main()
