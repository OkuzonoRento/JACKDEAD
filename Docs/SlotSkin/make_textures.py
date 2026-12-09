"""スロット台のテクスチャを作って Assets/Textures/Slot に書き出す。
  blender -b -P Docs/SlotSkin/make_textures.py
・汚れた金属に、破れたステッカーとマーカーの落書き（2026-12-05、ユーザーの写真のイメージ。絵と文字はすべて自作）
・倍率の札は台ごとに数字と色が変わるので、無地の下地（rate.png）だけを作り、数字は Unity 側で置く
・書き出したあと、Unity のメニュー JackDead/Slot/台の見た目を貼り直す は不要（同じ名前の画像が差し替わる）
"""
import os
import bpy
import numpy as np

PX = 192  # 台の 1 単位あたりの画素
W, H, D = int(2 * PX), int(3.34 * PX), int(2 * PX)
rng = np.random.default_rng(7)



FONT = {
    'J': "..###|...#.|...#.|...#.|...#.|#..#.|.##..", 'A': ".###.|#...#|#...#|#####|#...#|#...#|#...#",
    'C': ".####|#....|#....|#....|#....|#....|.####", 'K': "#...#|#..#.|#.#..|##...|#.#..|#..#.|#...#",
    'D': "####.|#...#|#...#|#...#|#...#|#...#|####.", 'E': "#####|#....|#....|####.|#....|#....|#####",
    'P': "####.|#...#|#...#|####.|#....|#....|#....", 'O': ".###.|#...#|#...#|#...#|#...#|#...#|.###.",
    'T': "#####|..#..|..#..|..#..|..#..|..#..|..#..", '7': "#####|....#|...#.|..#..|..#..|.#...|.#...",
    'L': "#....|#....|#....|#....|#....|#....|#####", 'U': "#...#|#...#|#...#|#...#|#...#|#...#|.###.",
    'Y': "#...#|#...#|.#.#.|..#..|..#..|..#..|..#..", ' ': ".....|.....|.....|.....|.....|.....|.....",
}


def col(c):
    return np.array(c, dtype=np.float32) / 255.0


class Canvas:
    """左下が原点の画像"""

    def __init__(self, w, h, color):
        self.w, self.h = w, h
        self.a = np.zeros((h, w, 3), np.float32) + col(color)
        self.y, self.x = np.mgrid[0:h, 0:w]

    def fill(self, mask, color, alpha=1.0):
        self.a[mask] = self.a[mask] * (1 - alpha) + col(color) * alpha

    def rect(self, x0, y0, x1, y1, color, alpha=1.0):
        self.fill((self.x >= x0) & (self.x < x1) & (self.y >= y0) & (self.y < y1), color, alpha)

    def frame(self, x0, y0, x1, y1, t, light, dark):
        self.rect(x0, y1 - t, x1, y1, light)
        self.rect(x0, y0, x0 + t, y1, light)
        self.rect(x0, y0, x1, y0 + t, dark)
        self.rect(x1 - t, y0, x1, y1, dark)

    def circle(self, cx, cy, r, color, alpha=1.0):
        self.fill((self.x + .5 - cx) ** 2 + (self.y + .5 - cy) ** 2 <= r * r, color, alpha)

    def noise(self, amount, block=2):
        n = rng.random((self.h // block + 1, self.w // block + 1)) - .5
        n = np.repeat(np.repeat(n, block, 0), block, 1)[:self.h, :self.w]
        self.a = np.clip(self.a + n[..., None] * amount, 0, 1)

    def spots(self, count, color, rmin, rmax, alpha=0.8, low=False):
        for _ in range(count):
            cx = rng.random() * self.w
            cy = (rng.random() ** (2.2 if low else 1)) * self.h
            r = rmin + rng.random() * (rmax - rmin)
            for _ in range(5):
                self.circle(cx + rng.normal(0, r), cy + rng.normal(0, r), r * rng.random(), color, alpha)

    def rivet(self, cx, cy, base, light, dark, r=2.6):
        self.circle(cx + .8, cy - .8, r, dark)
        self.circle(cx, cy, r, base)
        self.circle(cx - .8, cy + .8, r * .4, light)

    def text(self, s, cx, cy, scale, color, shadow=None):
        width = len(s) * 6 * scale - scale
        if shadow:
            self._text(s, cx - width // 2 + scale // 2 + 1, cy - scale // 2 - 1, scale, shadow)
        self._text(s, cx - width // 2, cy, scale, color)

    def _text(self, s, x, cy, scale, color):
        for ch in s:
            for row, line in enumerate(FONT[ch].split('|')):
                for i, dot in enumerate(line):
                    if dot == '#':
                        top = cy + 7 * scale // 2 - row * scale
                        self.rect(x + i * scale, top - scale, x + (i + 1) * scale, top, color)
            x += 6 * scale


GLYPHS = {
    'A': ".###.|#...#|#...#|#####|#...#|#...#|#...#", 'B': "####.|#...#|#...#|####.|#...#|#...#|####.",
    'C': ".####|#....|#....|#....|#....|#....|.####", 'D': "####.|#...#|#...#|#...#|#...#|#...#|####.",
    'E': "#####|#....|#....|####.|#....|#....|#####", 'F': "#####|#....|#....|####.|#....|#....|#....",
    'G': ".####|#....|#....|#.###|#...#|#...#|.###.", 'H': "#...#|#...#|#...#|#####|#...#|#...#|#...#",
    'I': "#####|..#..|..#..|..#..|..#..|..#..|#####", 'J': "..###|...#.|...#.|...#.|...#.|#..#.|.##..",
    'K': "#...#|#..#.|#.#..|##...|#.#..|#..#.|#...#", 'L': "#....|#....|#....|#....|#....|#....|#####",
    'M': "#...#|##.##|#.#.#|#.#.#|#...#|#...#|#...#", 'N': "#...#|##..#|#.#.#|#..##|#...#|#...#|#...#",
    'O': ".###.|#...#|#...#|#...#|#...#|#...#|.###.", 'P': "####.|#...#|#...#|####.|#....|#....|#....",
    'R': "####.|#...#|#...#|####.|#.#..|#..#.|#...#", 'S': ".####|#....|#....|.###.|....#|....#|####.",
    'T': "#####|..#..|..#..|..#..|..#..|..#..|..#..", 'U': "#...#|#...#|#...#|#...#|#...#|#...#|.###.",
    'V': "#...#|#...#|#...#|#...#|#...#|.#.#.|..#..", 'W': "#...#|#...#|#...#|#.#.#|#.#.#|##.##|#...#",
    'X': "#...#|#...#|.#.#.|..#..|.#.#.|#...#|#...#", 'Y': "#...#|#...#|.#.#.|..#..|..#..|..#..|..#..",
    '7': "#####|....#|...#.|..#..|..#..|.#...|.#...", '!': "..#..|..#..|..#..|..#..|..#..|.....|..#..",
    '?': ".###.|#...#|....#|...#.|..#..|.....|..#..", '$': "..#..|.####|#.#..|.###.|..#.#|####.|..#..",
    ' ': ".....|.....|.....|.....|.....|.....|.....",
}


FONT.update(GLYPHS)


FONT.update({
    '0': ".###.|#...#|#..##|#.#.#|##..#|#...#|.###.", '1': "..#..|.##..|..#..|..#..|..#..|..#..|.###.",
    '3': "####.|....#|....#|.###.|....#|....#|####.",
    '2': ".###.|#...#|....#|...#.|..#..|.#...|#####", '5': "#####|#....|####.|....#|....#|#...#|.###.",
    '×': ".....|.....|#...#|.#.#.|..#..|.#.#.|#...#", '.': ".....|.....|.....|.....|.....|.##..|.##..",
})


INK, WHITE = (24, 20, 28), (250, 248, 240)


PAPER, OFF = (226, 220, 204), (206, 198, 176)


def bits(text):
    rows = [''.join(FONT[ch].split('|')[r] + '.' for ch in text)[:-1] for r in range(7)]
    return np.array([[ch == '#' for ch in row] for row in rows])


def text_mask(u, v, text, width, height, cy=0.0, cx=0.0):
    b = bits(text)
    i = np.floor(((u - cx) / width + .5) * b.shape[1]).astype(int)
    j = np.floor((.5 - (v - cy) / height) * b.shape[0]).astype(int)
    ok = (i >= 0) & (i < b.shape[1]) & (j >= 0) & (j < b.shape[0])
    out = np.zeros(u.shape, bool)
    out[ok] = b[j[ok], i[ok]]
    return out


def disk(u, v, cx, cy, r):
    return (u - cx) ** 2 + (v - cy) ** 2 <= r * r


def box(u, v, cx, cy, hw, hh):
    return (np.abs(u - cx) <= hw) & (np.abs(v - cy) <= hh)


def burst(u, v, points, inner):
    a = np.arctan2(v, u)
    r = np.sqrt(u * u + v * v)
    k = np.abs((a * points / (2 * np.pi)) % 1 - .5) * 2
    return r <= inner + (1 - inner) * k


def poly(u, v, pts):
    inside = np.zeros(u.shape, bool)
    n = len(pts)
    for k in range(n):
        x0, y0 = pts[k]
        x1, y1 = pts[(k + 1) % n]
        cross = (y0 > v) != (y1 > v)
        with np.errstate(divide='ignore', invalid='ignore'):
            xi = x0 + (v - y0) * (x1 - x0) / (y1 - y0 + 1e-9)
        inside ^= cross & (u < xi)
    return inside


STROKES = {
    'A': [[(0, 0), (.45, 1), (1, 0)], [(.2, .38), (.82, .4)]], 'B': [[(0, 0), (.05, 1), (.8, .85), (.1, .52), (.95, .28), (0, 0)]],
    'C': [[(1, .85), (.5, 1), (.05, .55), (.35, 0), (1, .15)]], 'D': [[(0, 0), (.08, 1), (.9, .7), (.85, .25), (0, 0)]],
    'E': [[(1, 1), (.05, .95), (0, 0), (1, .05)], [(.05, .5), (.8, .52)]], 'F': [[(1, 1), (.05, .95), (0, 0)], [(.05, .5), (.8, .52)]],
    'G': [[(1, .85), (.5, 1), (.05, .55), (.35, 0), (.95, .1), (.95, .45), (.55, .45)]],
    'H': [[(0, 1), (0, 0)], [(1, 1), (.95, 0)], [(0, .48), (1, .55)]], 'I': [[(.5, 1), (.45, 0)]],
    'K': [[(0, 1), (0, 0)], [(.95, 1), (.05, .45), (1, 0)]], 'L': [[(.1, 1), (0, 0), (.95, .05)]],
    'N': [[(0, 0), (.05, 1), (.95, 0), (1, 1)]], 'O': [[(.5, 1), (.05, .6), (.3, 0), (.9, .3), (.8, .9), (.4, .98)]],
    'P': [[(0, 0), (.05, 1), (.95, .85), (.85, .55), (.05, .48)]], 'R': [[(0, 0), (.05, 1), (.95, .8), (.1, .5), (1, 0)]],
    'S': [[(.95, .9), (.35, 1), (.1, .7), (.85, .35), (.65, 0), (0, .1)]], 'T': [[(0, .95), (1, 1)], [(.52, .98), (.45, 0)]],
    'U': [[(0, 1), (.08, .15), (.55, 0), (.95, .25), (1, 1)]], 'Y': [[(0, 1), (.5, .52), (1, 1)], [(.5, .52), (.42, 0)]],
    'M': [[(0, 0), (.1, 1), (.5, .4), (.9, 1), (1, 0)]], 'W': [[(0, 1), (.22, 0), (.5, .65), (.78, 0), (1, 1)]],
    '7': [[(0, .95), (1, 1), (.35, 0)], [(.3, .5), (.85, .55)]], '$': [[(.9, .85), (.4, .92), (.15, .68), (.8, .35), (.55, .08), (.05, .18)], [(.55, 1.1), (.42, -.1)]],
    '?': [[(.05, .75), (.5, 1), (.95, .75), (.5, .45), (.48, .28)], [(.48, .06), (.5, 0)]], '!': [[(.55, 1), (.48, .3)], [(.46, .05), (.46, 0)]],
    '2': [[(.05, .8), (.5, 1), (.95, .75), (0, 0), (1, .05)]],
    '8': [[(.5, .52), (.1, .8), (.5, 1), (.88, .78), (.15, .22), (.5, 0), (.9, .25), (.5, .52)]],
}


def smooth(pts, steps=10):
    """点をなめらかにつなぐ"""
    p = [pts[0]] + pts + [pts[-1]]
    out = []
    for i in range(1, len(p) - 2):
        a, b, c, d = (np.array(q, float) for q in p[i - 1:i + 3])
        for t in np.linspace(0, 1, steps, endpoint=False):
            linear = b + (c - b) * t
            curve = .5 * (2 * b + (c - a) * t + (2 * a - 5 * b + 4 * c - d) * t * t + (3 * b - a - 3 * c + d) * t ** 3)
            out.append(linear * .45 + curve * .55)
    out.append(np.array(pts[-1], float))
    return out


def brush(c, pts, width, color, alpha=.95, drip=0.0):
    for a, b in zip(pts[:-1], pts[1:]):
        n = int(np.linalg.norm(b - a) / max(1, width * .3)) + 1
        for t in np.linspace(0, 1, n):
            x, y = a + (b - a) * t
            r = width / 2 * rng.uniform(.85, 1.12)
            x0, x1, y0, y1 = int(max(0, x - r - 1)), int(min(c.w, x + r + 2)), int(max(0, y - r - 1)), int(min(c.h, y + r + 2))
            if x1 <= x0 or y1 <= y0:
                continue
            yy, xs = np.mgrid[y0:y1, x0:x1]
            m = (xs + .5 - x) ** 2 + (yy + .5 - y) ** 2 <= r * r
            region = c.a[y0:y1, x0:x1]
            region[m] = region[m] * (1 - alpha) + col(color) * alpha
        if rng.random() < drip:
            x, y = b
            length = rng.uniform(10, 40)
            brush(c, [np.array((x, y)), np.array((x + rng.uniform(-1, 1), y - length))], max(2, width * .3), color, alpha)


def write(c, word, x, y, size, width, color, angle=0.0, lean=.18, drip=0.0, alpha=.95):
    ca, sa = np.cos(angle), np.sin(angle)
    cursor = 0.0
    for ch in word:
        if ch == ' ':
            cursor += size * .5
            continue
        w = size * (.28 if ch in 'I!' else .66)
        grow = rng.uniform(.85, 1.2)
        for line in STROKES[ch]:
            pts = []
            for px, py in line:
                lx = cursor + px * w + py * size * lean + rng.normal(0, size * .035)
                ly = py * size * grow + rng.normal(0, size * .035)
                pts.append((x + lx * ca - ly * sa, y + lx * sa + ly * ca))
            brush(c, smooth(pts), width, color, alpha, drip)
        cursor += w + size * .12


def tag(c, x, y, w, h, width, color, loops=9, alpha=.95):
    """読めない、崩した署名のような落書き"""
    pts = []
    for i in range(loops):
        t = i / (loops - 1)
        pts.append((x + w * t + rng.normal(0, w * .09), y + (h if i % 2 else 0) + rng.normal(0, h * .16)))
    brush(c, smooth(pts), width, color, alpha)
    brush(c, smooth([(x - w * .05, y + h * .15), (x + w * .5, y - h * .12), (x + w * 1.1, y + h * .05)]), width * .8, color, alpha)


def metal(w, h):
    c = Canvas(w, h, (126, 124, 116))
    c.noise(.05, 1)
    for block, amount in ((48, .16), (17, .10), (5, .07)):
        c.noise(amount, block)
    for _ in range(int(w * h / 5200)):  # 垂れた汚れ
        x, y, length = rng.integers(0, w), rng.integers(h // 5, h), rng.integers(20, 130)
        c.rect(x, y - length, x + rng.integers(1, 4), y, (58, 50, 40), rng.uniform(.12, .35))
    for _ in range(int(w * h / 2600)):  # ひっかき傷
        x, y = rng.integers(0, w), rng.integers(0, h)
        a, length = rng.uniform(-.5, .5), rng.uniform(5, 34)
        brush(c, [np.array((x, y), float), np.array((x + np.cos(a) * length, y + np.sin(a) * length))], 1.2, (190, 188, 180), .45)
    c.spots(int(w * h / 3400), (94, 62, 40), 1, 6, .4, low=True)
    c.spots(int(w * h / 9000), (44, 38, 32), 1, 4, .55)
    return c


def sticker(c, cx, cy, hw, hh, angle, paint, shape=None, peel=0.0, age=.12, shadow=True):
    """paint(u, v, put) で中身を描く。u, v は -1〜1（横 hw、縦 hh）"""
    reach = int(np.hypot(hw, hh) * 1.2) + 4
    x0, x1 = max(0, int(cx) - reach), min(c.w, int(cx) + reach)
    y0, y1 = max(0, int(cy) - reach), min(c.h, int(cy) + reach)
    if x1 <= x0 or y1 <= y0:
        return
    yy, xs = np.mgrid[y0:y1, x0:x1].astype(np.float32)
    dx, dy = xs + .5 - cx, yy + .5 - cy
    ca, sa = np.cos(angle), np.sin(angle)
    u, v = (dx * ca + dy * sa) / hw, (-dx * sa + dy * ca) / hh
    shape = shape or (lambda u, v: (np.abs(u) <= 1) & (np.abs(v) <= 1))
    base = shape(u, v)
    if peel:
        for _ in range(int(rng.integers(2, 5))):  # ふちが破れている
            side = rng.choice((-1, 1))
            if rng.random() < .5:
                base &= ~disk(u, v, side, rng.uniform(-1, 1), rng.uniform(.1, peel))
            else:
                base &= ~disk(u, v, rng.uniform(-1, 1), side, rng.uniform(.1, peel))
    region = c.a[y0:y1, x0:x1]
    if shadow:
        region[shape(u - .03, v + .05) & ~base] *= .72
    region[base] = col(PAPER)

    def put(mask, color):
        region[mask & base] = col(color)

    paint(u, v, put)
    grime = rng.random((u.shape[0] // 3 + 1, u.shape[1] // 3 + 1))
    grime = np.repeat(np.repeat(grime, 3, 0), 3, 1)[:u.shape[0], :u.shape[1]]
    region[base] = region[base] * (1 - age) + col((120, 100, 70)) * age
    region[base & (grime < .07)] *= .8


def words(u, v, put, text, cy, width, height, color):
    put(text_mask(u, v, text, width, height, cy), color)


def hello(c, x, y, size, angle, scrawl, ink=INK, band=(44, 80, 170), **kw):
    def paint(u, v, put):
        put(v > .28, band)
        words(u, v, put, 'HELLO', .7, .95, .34, WHITE)
        words(u, v, put, 'MY NAME IS', .42, 1.0, .16, WHITE)
        put(v < -.82, band)

    sticker(c, x, y, size, size * .68, angle, paint, **kw)
    write(c, scrawl, x - size * .72, y - size * .42, size * .5, size * .075, ink, angle)


def circle_sticker(c, x, y, r, angle, bg, fg, text, ring=None, **kw):
    def paint(u, v, put):
        put(disk(u, v, 0, 0, 1), bg)
        if ring:
            put(disk(u, v, 0, 0, .86) & ~disk(u, v, 0, 0, .76), ring)
        words(u, v, put, text, 0, min(1.4, .34 * len(text)), .46, fg)

    sticker(c, x, y, r, r, angle, paint, shape=lambda u, v: disk(u, v, 0, 0, 1), **kw)


def block(c, x, y, hw, hh, angle, bg, lines, **kw):
    def paint(u, v, put):
        put(np.ones(u.shape, bool), bg)
        for text, cy, width, height, color in lines:
            words(u, v, put, text, cy, width, height, color)

    sticker(c, x, y, hw, hh, angle, paint, **kw)


def mail(c, x, y, size, angle, **kw):  # 宅配の伝票ふう（実在の会社の物ではない）
    def paint(u, v, put):
        put(v > .5, (196, 52, 46))
        put((v <= .5) & (v > .32), (40, 62, 130))
        words(u, v, put, 'URGENT', .74, 1.2, .3, WHITE)
        for k in range(4):
            put(box(u, v, -.25 + .12 * (k % 2), .08 - k * .24, .62, .035), (150, 146, 136))

    sticker(c, x, y, size, size * .62, angle, paint, **kw)


def caution(c, x, y, size, angle):
    def paint(u, v, put):
        put(v > .05, (214, 178, 44))
        words(u, v, put, 'CAUTION', .55, 1.5, .34, INK)
        for k in range(5):
            put(box(u, v, 0, -.14 - k * .18, .86 - .1 * (k % 3), .03), (96, 92, 84))

    sticker(c, x, y, size, size * .62, angle, paint, peel=.35, age=.3)


def portrait(c, x, y, size, angle):  # れんが地の人の顔の、白黒の貼り紙
    def paint(u, v, put):
        row = np.floor((v + 1) * 9).astype(int)
        put(((v + 1) * 9 % 1 < .22) | (((u + 1) * 5 + (row % 2) * .5) % 1 < .1), (60, 58, 56))
        put(disk(u, v * 1.3, 0, .28, .66), INK)
        put(disk(u, v * 1.25, 0, .16, .46), OFF)
        put(poly(u, v, ((-.8, -1), (-.5, -.55), (-.14, -.4), (.14, -.4), (.5, -.55), (.8, -1))), OFF)
        for s in (-1, 1):
            put(disk(u, v * 2, s * .19, .46, .1), INK)
            put(box(u, v, s * .19, .34, .13, .022), INK)
            put(poly(u, v, ((0, -.04), (s * .27, -.03), (s * .36, -.16), (s * .1, -.12))), INK)
        put(box(u, v, 0, .1, .02, .12), INK)
        put(box(u, v, 0, -.2, .1, .02), INK)
        put(v < -.8, PAPER)
        words(u, v, put, 'WANTED', -.9, 1.3, .15, INK)

    sticker(c, x, y, size * .74, size, angle, paint, peel=.18)


def tape_roll(c, x, y, r):
    c.circle(x + 4, y - 4, r, (60, 56, 48), .55)
    c.circle(x, y, r, (208, 200, 176))
    c.circle(x, y, r * .62, (150, 142, 118))
    c.circle(x, y, r * .5, (84, 78, 66))


def tape(c, x, y, w, h, angle):
    ca, sa = np.cos(angle), np.sin(angle)
    u = (c.x - x) * ca + (c.y - y) * sa
    v = -(c.x - x) * sa + (c.y - y) * ca
    c.fill((np.abs(u) < w) & (np.abs(v) < h), (200, 186, 140), .55)


def build():
    rng.bit_generator.state = np.random.default_rng(11).bit_generator.state
    f = metal(W, H)
    s = metal(D, H)
    t = metal(W, D)
    X = lambda v: (v + 1) * PX
    Z = lambda v: v * PX

    # 正面の下
    portrait(f, X(.5), Z(.55), PX * .42, -.05)
    block(f, X(-.55), Z(1.17), 62, 34, .08, (26, 24, 28), [('TRUST', .4, 1.5, .4, WHITE), ('THE 7', -.4, 1.5, .4, WHITE)], peel=.15)
    mail(f, X(.5), Z(1.14), 62, -.07, peel=.3)
    caution(f, X(-.56), Z(.28), 66, .04)
    write(f, 'NO', X(-.9), Z(.56), 44, 6.5, (20, 18, 22), .09, drip=.12)
    tag(f, X(-.45), Z(.18), 105, 34, 5, (232, 228, 218), 10)
    # 操作盤の斜面
    hello(f, X(.55), Z(1.5), 50, .12, 'ACE', peel=.2)
    circle_sticker(f, X(-.86), Z(1.52), 26, .3, (24, 22, 26), WHITE, '777', ring=WHITE)
    tag(f, X(-.1), Z(1.43), 80, 24, 3.5, (18, 16, 20), 8)
    write(f, '$$', X(-.18), Z(2.04), 30, 4, (236, 196, 40), .1)
    # 窓の上下の帯
    write(f, 'RUN', X(-.62), Z(3.17), 25, 4.5, (20, 18, 22), .05)
    circle_sticker(f, X(.78), Z(3.27), 22, -.2, (200, 60, 40), WHITE, 'HOT', age=.3)
    tape(f, X(.1), Z(2.23), 40, 9, .08)
    tag(f, X(-.95), Z(2.6), 22, 60, 3, (232, 228, 218), 7)

    # 横
    hello(s, D * .34, Z(2.85), 66, -.1, 'DEBT', peel=.15)
    circle_sticker(s, D * .77, Z(2.5), 48, .1, (190, 40, 34), (240, 236, 224), 'LUCKY', ring=(240, 236, 224))
    block(s, D * .3, Z(2.28), 54, 54, .14, (222, 108, 30), [('PAY', .42, 1.3, .46, WHITE), ('OR DIE', -.3, 1.8, .36, WHITE)], peel=.2)
    tape_roll(s, D * .62, Z(3.1), 27)
    write(s, '77', D * .12, Z(1.68), 74, 12, (232, 190, 36), .06, drip=.1)
    write(s, 'ANGRY', D * .36, Z(1.64), 52, 11, (18, 16, 20), .02, drip=.08)
    write(s, 'PAY ME', D * .2, Z(1.06), 40, 3.5, (234, 232, 224), -1.25, alpha=.85)
    portrait(s, D * .72, Z(.85), PX * .36, .07)
    circle_sticker(s, D * .17, Z(.55), 38, -.3, (20, 18, 22), (240, 236, 224), '13', age=.2)
    block(s, D * .55, Z(1.35), 60, 24, -.1, PAPER, [('OUT OF ORDER', 0, 1.8, .62, (180, 34, 30))], peel=.35)
    tag(s, D * .08, Z(.24), 150, 46, 7, (18, 16, 20), 11)
    mail(s, D * .7, Z(2.0), 52, -.12, peel=.4)

    # 上
    hello(t, W * .3, D * .62, 62, .4, 'KEN', band=(190, 40, 34))
    tag(t, W * .42, D * .22, 150, 52, 7, (18, 16, 20), 10)
    circle_sticker(t, W * .78, D * .72, 34, 0, (40, 110, 80), WHITE, 'GG')
    tape_roll(t, W * .76, D * .3, 26)

    return dict(front=f, side=s, top=t)



def rate_plate():
    """倍率の札の下地（白と黒だけ。Unity 側で色を掛ける）。横 : 縦 = 1.08 : 0.76"""
    w, h = 270, 190
    c = Canvas(w, h, (255, 255, 255))

    def paint(u, v, put):
        put((np.abs(u) > .93) | (np.abs(v) > .9), INK)
        put(v > .46, INK)
        words(u, v, put, 'RATE', .7, 1.0, .3, (255, 255, 255))

    sticker(c, w / 2, h / 2, w / 2, h / 2, 0.0, lambda u, v, put: (put(np.ones(u.shape, bool), (255, 255, 255)), paint(u, v, put)), age=.0, shadow=False)
    return c


def save(name, canvas, folder):
    img = bpy.data.images.new(name, canvas.w, canvas.h, alpha=True)
    rgba = np.ones((canvas.h, canvas.w, 4), np.float32)
    rgba[..., :3] = canvas.a
    img.pixels.foreach_set(rgba.ravel())
    img.filepath_raw = os.path.join(folder, name + '.png')
    img.file_format = 'PNG'
    img.save()


folder = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..', 'Assets', 'Textures', 'Slot'))
os.makedirs(folder, exist_ok=True)
for name, canvas in build().items():
    save(name, canvas, folder)
save('rate', rate_plate(), folder)
print('DONE', folder)
