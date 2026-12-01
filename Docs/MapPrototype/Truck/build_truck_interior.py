"""トラックの車内と後ろの入口（E-3 案：波板の荷台、運転席の小窓、配管たっぷり）を作って Assets/Models/Truck.blend に保存する。
ローポリで作り、波板・床の滑り止め・鋲・ロッカーの扉などの細かい凹凸は、ノーマルマップで表す。

実行（元の Truck.blend の控えを開いて作り直す。何度実行しても同じ結果）:
  blender --background --factory-startup --disable-autoexec Docs/MapPrototype/Truck/backup/Truck_original.blend
          --python Docs/MapPrototype/Truck/build_truck_interior.py -- <プロジェクトの場所> [確認画像の出力先]

注意: Truck.blend を Blender で手直ししたあとにこれを実行すると、手直しは消える。
・オブジェクトは TruckMesh（見た目）、Lever（出発レバー。原点がつまみの中心）、TruckCollision（当たり判定）。名前は変えない
・テクスチャは Assets/Models/TruckEntrance/textures/TruckE_*.png（ノーマルマップは *_n.png）。
  Unity 側の取り込みは Assets/Editor/TruckEntranceImporter
・座標は「トラックのプレハブの中の位置（m）」: X はトラックの奥が +（後ろの入口が 0）、Y が上、Z は入口から見て左が +
"""
import bpy, sys, os, math, glob
import numpy as np
from mathutils import Vector

args = sys.argv[sys.argv.index("--") + 1:]
project = args[0]
preview_dir = args[1] if len(args) > 1 else None
blend_path = os.path.join(project, "Assets", "Models", "Truck.blend")
texture_dir = os.path.join(project, "Assets", "Models", "TruckEntrance", "textures")
rng = np.random.default_rng(11)

# 大きさ（m）
FLOOR = 0.13            # 床の上面（元のトラックと同じ高さ。入口の坂の当たり判定と合う）
W = 2.57                # 内側の幅の半分
H = 4.3                 # 天井
CH_Y, CH_Z = 3.8, 2.07  # 天井の角を斜めに落とす位置
END = 10.0              # 奥の壁
KNOB = Vector((9.52, 2.16, -1.71))        # 出発レバーのつまみ（Lever の原点）。Unity の TruckEntranceImporter と同じ
LEVER_BASE = Vector((9.9, 1.68, -1.71))   # 出発レバーの回る軸。同上
LAMPS = (2.6, 5.2, 7.95)                  # 金網つきの電球の位置（Unity 側の明かりと同じ）


# ═════════ テクスチャ（画素の行は下から上） ═════════
def noise(h, w, cell, amp):
    gh, gw = max(1, h // cell), max(1, w // cell)
    g = rng.random((gh, gw)).astype(np.float32)
    ys, xs = np.arange(h) / cell, np.arange(w) / cell
    y0, x0 = np.floor(ys).astype(int) % gh, np.floor(xs).astype(int) % gw
    y1, x1 = (y0 + 1) % gh, (x0 + 1) % gw
    fy, fx = (ys % 1)[:, None], (xs % 1)[None, :]
    v = (g[y0][:, x0] * (1 - fy) * (1 - fx) + g[y0][:, x1] * (1 - fy) * fx +
         g[y1][:, x0] * fy * (1 - fx) + g[y1][:, x1] * fy * fx)
    return (1.0 + (v - 0.5) * 2 * amp).astype(np.float32)[..., None]


def rgb(r, g, b):
    return np.array([r, g, b], dtype=np.float32) / 255.0


def solid(w, h, c, a=0.08, b=0.10):
    return np.clip(rgb(*c) * noise(h, w, 2, a) * noise(h, w, max(4, w // 12), b), 0, 1).astype(np.float32)


def rect(img, x, y, w, h, c, alpha=1.0):
    H_, W_ = img.shape[:2]
    x0, y0, x1, y1 = max(0, int(x)), max(0, int(y)), min(W_, int(x + w)), min(H_, int(y + h))
    if x1 > x0 and y1 > y0:
        img[y0:y1, x0:x1] = img[y0:y1, x0:x1] * (1 - alpha) + rgb(*c) * alpha


def grid(h, w):
    yy, xx = np.mgrid[0:h, 0:w]
    return xx.astype(np.float32), yy.astype(np.float32)


def paint(img, mask, c, alpha=1.0):
    img[mask] = img[mask] * (1 - alpha) + rgb(*c) * alpha


def blobs(img, n, c, rmin, rmax, alpha, low=False):
    h, w = img.shape[:2]
    xx, yy = grid(h, w)
    rough = noise(h, w, 4, 0.55)[..., 0]
    for _ in range(n):
        x = rng.integers(0, w)
        y = int(abs(rng.normal(0, h * 0.22))) % h if low else rng.integers(0, h)
        rx, ry = rng.uniform(rmin, rmax), rng.uniform(rmin, rmax) * 0.7
        paint(img, (((xx - x) / rx) ** 2 + ((yy - y) / ry) ** 2) * rough < 0.8, c, alpha)


def scratches(img, n, c, alpha):
    h, w = img.shape[:2]
    for _ in range(n):
        rect(img, rng.integers(0, max(1, w - 8)), rng.integers(0, max(1, h - 1)), rng.integers(5, max(6, w // 6)), 1, c, alpha)


def drips(img, n, c, alpha):
    h, w = img.shape[:2]
    for _ in range(n):
        x, y, ln = rng.integers(2, w - 4), rng.integers(h // 3, h), rng.integers(h // 10, h // 3)
        for k in range(ln):
            rect(img, x + rng.integers(-1, 2), y - k, rng.integers(1, 4), 1, c, alpha * (1 - k / ln))


# ───── 高さ（m）の道具。高さからノーマルマップを作る ─────
def box_height(h, xx, yy, x0, y0, x1, y1, z, bevel=3.0):
    """四角い出っ張り（z が負ならへこみ）。ふちは bevel 画素の斜面"""
    d = np.minimum(np.minimum(xx - x0, x1 - xx), np.minimum(yy - y0, y1 - yy))
    return h + np.clip(d / bevel, 0, 1) * z


def dome(h, xx, yy, x, y, r, z):
    """丸い出っ張り（鋲）"""
    return h + np.sqrt(np.clip(1 - ((xx - x) ** 2 + (yy - y) ** 2) / (r * r), 0, 1)) * z


def normals(height, size_u, size_v, strength=1.0):
    """高さ（m）と、画像1枚の実際の大きさ（m）から、Unity 向け（緑が上）のノーマルマップを作る。端はつながる"""
    h, w = height.shape
    dx = (np.roll(height, -1, 1) - np.roll(height, 1, 1)) / (2 * size_u / w) * strength
    dy = (np.roll(height, -1, 0) - np.roll(height, 1, 0)) / (2 * size_v / h) * strength
    n = np.stack([-dx, -dy, np.ones_like(dx)], axis=-1)
    n /= np.linalg.norm(n, axis=-1, keepdims=True)
    return (n * 0.5 + 0.5).astype(np.float32)


def shade(img, height, depth):
    """へこんだ所を少し暗く、出た所を少し明るくする（光が当たらない向きでも凹凸が分かるように）"""
    t = np.clip(height / depth, -1, 1)[..., None]
    return np.clip(img * (1 + 0.16 * t), 0, 1).astype(np.float32)


def corrugated(color, depth, rust_low):
    """波板（横 2m・縦 2m。縦の筋が 0.4m ごと）と、鋲の列"""
    n = 512
    img = solid(n, n, color, 0.07, 0.09)
    xx, yy = grid(n, n)
    f = (xx % 102.4) / 102.4
    height = np.interp(f, [0, 0.12, 0.46, 0.58, 1.0], [0, 1, 1, 0, 0]).astype(np.float32) * depth
    blobs(img, 30, (104, 62, 40), 5, 34, 0.6, low=rust_low)
    drips(img, 22, (96, 58, 38), 0.5)
    scratches(img, 60, (170, 176, 182), 0.26)
    for y in (10, 266):
        rect(img, 0, y - 6, n, 2, (14, 15, 17), 0.55)
        height = box_height(height, xx, yy, -10, y - 7, n + 10, y - 3, -0.006, 2)
        for k in range(10):
            x = (k + 0.5) * 51.2
            height = dome(height, xx, yy, x, y + 6, 5.5, 0.014)
            paint(img, (xx - x) ** 2 + (yy - y - 6) ** 2 < 20, (140, 146, 152), 0.7)
    return shade(img, height - depth * 0.5, depth), normals(height, 2.0, 2.0)


def tex_floor():
    n = 512
    img = solid(n, n, (62, 66, 71), 0.10, 0.12)
    xx, yy = grid(n, n)
    height = np.zeros((n, n), np.float32)
    for j in range(8):
        for i in range(8):
            cx, cy = i * 64 + 32, j * 64 + 32
            s = 1 if (i + j) % 2 == 0 else -1
            u = ((xx - cx) + s * (yy - cy)) * 0.7071
            v = (-s * (xx - cx) + (yy - cy)) * 0.7071
            d = (u / 24) ** 2 + (v / 6.5) ** 2
            height += np.clip((1 - d) * 2.2, 0, 1) * 0.008
            paint(img, d < 1, (116, 122, 130), 0.75)
    blobs(img, 14, (70, 50, 34), 16, 50, 0.4)
    blobs(img, 8, (22, 22, 24), 14, 40, 0.45)
    scratches(img, 40, (180, 184, 190), 0.22)
    return img, normals(height, 1.5, 1.5)


def tex_paint(base, chips=18, rust=True):
    img = solid(256, 256, base, 0.06, 0.08)
    if rust:
        blobs(img, chips, (108, 64, 38), 3, 14, 0.75)
        drips(img, 8, (84, 50, 32), 0.45)
    blobs(img, chips // 2, (128, 130, 132), 2, 6, 0.7)
    scratches(img, 30, (200, 200, 196), 0.18)
    return img


def tex_frame():
    """後ろの柱と梁: 塗装した鉄板に、0.32m ごとの鋲"""
    img = tex_paint((70, 78, 85), 14)
    xx, yy = grid(256, 256)
    height = np.zeros((256, 256), np.float32)
    for j in range(2):
        for i in range(2):
            x, y = 24 + i * 128, 40 + j * 128
            height = dome(height, xx, yy, x, y, 9, 0.016)
            paint(img, (xx - x) ** 2 + (yy - y) ** 2 < 55, (140, 146, 152), 0.75)
    for y in (0, 128):
        rect(img, 0, y, 256, 3, (16, 18, 20), 0.6)
        height = box_height(height, xx, yy, -10, y - 2, 266, y + 5, -0.006, 2)
    return img, normals(height, 0.64, 0.64)


def tex_rail():
    """荷締め用レール（横 1.12m・縦はレールの幅 0.15m）。横長の穴が4つ"""
    w, h = 256, 36
    img = tex_paint((128, 136, 143), 8)[:h, :w].copy()
    xx, yy = grid(h, w)
    height = np.zeros((h, w), np.float32)
    for k in range(4):
        x0 = k * 64 + 14
        height = box_height(height, xx, yy, x0, 12, x0 + 28, 24, -0.012, 3)
        rect(img, x0 + 1, 13, 26, 10, (12, 13, 15), 0.92)
    for y in (2, 33):
        height = box_height(height, xx, yy, -10, y - 2, w + 10, y + 2, 0.005, 2)
    return img, normals(height, 1.12, 0.15)


def tex_shutter():
    """巻き上げシャッターの板（縦 0.6m に4枚）"""
    img = tex_paint((136, 144, 150), 14)
    yy = grid(256, 256)[1]
    f = (yy % 64) / 64
    height = np.interp(f, [0, 0.12, 0.75, 0.9, 1.0], [0, 0.02, 0.026, 0, 0]).astype(np.float32)
    paint(img, f > 0.9, (30, 32, 34), 0.7)
    return shade(img, height - 0.013, 0.02), normals(height, 0.6, 0.6)


def tex_duct():
    """じゃばらのダクト（長さ方向に 0.64m で4山）"""
    img = tex_paint((134, 140, 146), 8, False)
    yy = grid(256, 256)[1]
    wave = np.abs(np.sin(yy / 64 * math.pi))
    height = wave.astype(np.float32) * 0.03
    return np.clip(img * (0.72 + 0.34 * wave[..., None]), 0, 1).astype(np.float32), normals(height, 0.7, 0.64)


def tex_rubber():
    """タイヤ。溝はノーマルマップで表す"""
    img = solid(256, 256, (22, 22, 24), 0.12, 0.15)
    xx, yy = grid(256, 256)
    groove = ((xx + np.abs(yy - 128) * 0.35) % 32) < 7
    height = np.where(groove, -0.014, 0.0).astype(np.float32)
    height = (height + np.roll(height, 1, 1) + np.roll(height, -1, 1)) / 3
    paint(img, groove, (6, 6, 7), 0.75)
    blobs(img, 10, (60, 50, 40), 4, 16, 0.35)
    return img, normals(height, 0.8, 0.9)


def tex_rim():
    """ホイールの面（直径 0.74m）。輪の段と、ボルトの穴"""
    n = 256
    img = tex_paint((104, 112, 118), 10)
    xx, yy = grid(n, n)
    r = np.sqrt((xx - 127.5) ** 2 + (yy - 127.5) ** 2)
    height = np.interp(r, [0, 28, 34, 66, 74, 108, 114, 128], [0.05, 0.05, 0.012, 0.012, 0.035, 0.035, 0, 0]).astype(np.float32)
    paint(img, r > 116, (40, 44, 48), 0.75)
    paint(img, r < 29, (196, 152, 30), 0.9)
    for i in range(5):
        a = 2 * math.pi * i / 5 + 0.3
        x, y = 127.5 + math.cos(a) * 52, 127.5 + math.sin(a) * 52
        height = dome(height, xx, yy, x, y, 11, 0.022)
        paint(img, (xx - x) ** 2 + (yy - y) ** 2 < 100, (24, 26, 28), 0.9)
    return shade(img, height - 0.02, 0.05), normals(height, 0.74, 0.74, 0.8)


def tex_locker():
    """ロッカーの扉1枚（横 0.67m・縦 2.17m）: 扉のすき間、上の通気口、取っ手、名札"""
    w, h = 128, 416
    img = tex_paint((98, 108, 118), 16)
    img = np.concatenate([img, img], axis=0)[:h, :w].copy()
    xx, yy = grid(h, w)
    height = np.zeros((h, w), np.float32)
    height = box_height(height, xx, yy, 6, 8, w - 6, h - 8, 0.014, 3)
    d = np.minimum(np.minimum(xx - 6, w - 6 - xx), np.minimum(yy - 8, h - 8 - yy))
    paint(img, (d > -3) & (d < 1), (18, 20, 23), 0.85)
    for i in range(5):
        y = 322 + i * 14
        height = box_height(height, xx, yy, 28, y, 100, y + 6, -0.012, 2)
        rect(img, 29, y + 1, 70, 4, (14, 15, 17), 0.9)
    height = box_height(height, xx, yy, 96, 178, 108, 224, 0.03, 4)
    rect(img, 97, 180, 10, 42, (26, 28, 30), 0.9)
    height = box_height(height, xx, yy, 40, 276, 88, 292, 0.008, 2)
    rect(img, 42, 278, 44, 12, (214, 208, 190), 0.9)
    return shade(img, height - 0.007, 0.02), normals(height, 0.67, 2.17)


def tex_keys():
    """端末の手元のキー（横 0.52m・奥行き 0.17m）"""
    w, h = 192, 64
    img = tex_paint((72, 76, 66), 4, False)[:h, :w].copy()
    xx, yy = grid(h, w)
    height = np.zeros((h, w), np.float32)
    for j in range(3):
        for i in range(9):
            x, y = 6 + i * 20.5, 7 + j * 18
            height = box_height(height, xx, yy, x, y, x + 15, y + 13, 0.012, 3)
            rect(img, x + 1, y + 1, 13, 11, (210, 204, 186), 0.92)
    return img, normals(height, 0.52, 0.17)


def tex_endwall():
    """奥の壁（横 5.14m・縦 4.17m）: 鉄板の継ぎ目と鋲。正面から見て左が画像の左"""
    w, h = 640, 520
    img = solid(w, h, (80, 87, 94), 0.07, 0.09)
    xx, yy = grid(h, w)
    height = np.zeros((h, w), np.float32)
    blobs(img, 34, (104, 62, 40), 6, 32, 0.6, low=True)
    drips(img, 20, (96, 58, 38), 0.5)
    scratches(img, 50, (170, 176, 182), 0.24)

    def px(z):
        return (W - z) / (2 * W) * w

    def py(y):
        return (y - FLOOR) / (H - FLOOR) * h

    def seam(x0, y0, x1, y1):
        nonlocal height
        height = box_height(height, xx, yy, x0, y0, x1, y1, -0.008, 2)
        rect(img, x0, y0, x1 - x0, y1 - y0, (14, 16, 18), 0.8)

    def rivet(x, y):
        nonlocal height
        height = dome(height, xx, yy, x, y, 4.5, 0.016)
        paint(img, (xx - x) ** 2 + (yy - y) ** 2 < 13, (146, 152, 158), 0.8)

    seam(0, py(0.8), w, py(0.8) + 4)
    seam(px(2.28), 0, px(2.28) + 3, h)
    seam(px(-0.98), py(0.8), px(-0.98) + 3, h)
    for y in (0.34, 4.14):
        for z in np.arange(-2.4, 2.41, 0.34):
            rivet(px(z), py(y))
    for z0, z1, y0, y1 in ((1.82, -0.97, 2.55, 3.93), (1.98, -1.02, 0.93, 2.57)):
        for x in np.linspace(px(z0), px(z1), 9):
            rivet(x, py(y0))
            rivet(x, py(y1))
    return shade(img, height, 0.02), normals(height, 2 * W, H - FLOOR)


def tex_hazard():
    img = solid(256, 256, (214, 168, 28), 0.07, 0.1)
    xx, yy = grid(256, 256)
    paint(img, ((xx + yy) % 128) < 64, (26, 25, 24), 0.95)
    blobs(img, 16, (90, 62, 36), 4, 18, 0.5)
    scratches(img, 30, (230, 225, 210), 0.2)
    return img


def tex_screen():
    img = solid(256, 128, (13, 10, 7), 0.05, 0.05)
    for y in range(0, 128, 3):
        rect(img, 0, y, 256, 1, (0, 0, 0), 0.35)
    return img


def tex_glass():
    """運転席との間の小窓。黒い板"""
    return solid(64, 64, (5, 6, 7), 0.08, 0.06)


def tex_term():
    img = solid(128, 128, (34, 18, 2), 0.05, 0.06)
    y = 108
    for k in range(9):
        x = 10
        while x < 100 - (k % 3) * 18:
            w = int(rng.integers(5, 18))
            rect(img, x, y, w, 5, (255, 170, 40))
            x += w + 5
        y -= 11
    rect(img, 10, 7, 9, 6, (255, 200, 90))
    for yy_ in range(0, 128, 3):
        rect(img, 0, yy_, 128, 1, (0, 0, 0), 0.3)
    return img


def tex_gauge():
    img = solid(128, 128, (226, 218, 196), 0.04, 0.05)
    xx, yy = grid(128, 128)
    r = np.sqrt((xx - 63.5) ** 2 + (yy - 63.5) ** 2)
    a = np.degrees(np.arctan2(yy - 63.5, xx - 63.5))
    paint(img, (r > 34) & (r < 45) & (a > -35) & (a < 40), (190, 36, 28))
    for k in range(11):
        ang = math.radians(225 - k * 27)
        for s in range(36, 48):
            rect(img, 63.5 + math.cos(ang) * s - 1.5, 63.5 + math.sin(ang) * s - 1.5, 3, 3, (24, 22, 20))
    paint(img, r > 51, (170, 134, 70))       # 真ちゅうの縁
    paint(img, (r > 51) & (r < 54), (60, 46, 26))
    paint(img, r < 6, (30, 26, 22))
    return img


def tex_glow(c, rim):
    img = solid(64, 64, c, 0.04, 0.05)
    for y in range(0, 64, 16):
        rect(img, 0, y, 64, 2, rim, 0.5)
    return img


# 材質名: (テクスチャを作る関数（画像、または (画像, ノーマルマップ)）, UV の1周の長さ(m))
MATERIALS = {
    "Wall": (lambda: corrugated((84, 91, 98), 0.045, True), 2.0),
    "Roof": (lambda: corrugated((58, 63, 69), 0.035, False), 2.0),
    "EndWall": (tex_endwall, 1.0),
    "Floor": (tex_floor, 1.5),
    "Steel": (lambda: tex_paint((128, 136, 143), 12), 1.2),
    "DarkSteel": (lambda: tex_paint((72, 80, 87), 14), 1.2),
    "Frame": (tex_frame, 0.64),
    "Rail": (tex_rail, 1.12),
    "Shutter": (tex_shutter, 0.6),
    "Duct": (tex_duct, 0.64),
    "Dark": (lambda: solid(64, 64, (20, 21, 23), 0.1, 0.12), 0.6),
    "Rubber": (tex_rubber, 0.8),
    "Rim": (tex_rim, 1.0),
    "Rust": (lambda: tex_paint((150, 78, 44), 24), 1.0),
    "Yellow": (lambda: tex_paint((196, 152, 30), 20), 1.0),
    "Green": (lambda: tex_paint((74, 108, 88), 20), 1.0),
    "Copper": (lambda: tex_paint((178, 108, 60), 10), 1.0),
    "Brass": (lambda: tex_paint((168, 134, 70), 6, False), 0.6),
    "Red": (lambda: tex_paint((190, 38, 28), 8, False), 0.6),
    "Strap": (lambda: tex_paint((206, 104, 30), 6, False), 0.5),
    "Locker": (lambda: tex_paint((98, 108, 118), 16), 1.4),
    "LockerDoor": (tex_locker, 1.0),
    "Console": (lambda: tex_paint((94, 100, 84), 14), 1.2),
    "Keys": (tex_keys, 1.0),
    "Hazard": (tex_hazard, 0.5),
    "Screen": (tex_screen, 1.0),
    "Glass": (tex_glass, 1.0),
    "TermScreen": (tex_term, 1.0),
    "Gauge": (tex_gauge, 1.0),
    "Glow": (lambda: tex_glow((255, 218, 160), (180, 130, 80)), 0.3),
    "LampRed": (lambda: tex_glow((255, 56, 40), (140, 10, 6)), 0.2),
    "LampAmber": (lambda: tex_glow((255, 176, 40), (150, 90, 10)), 0.2),
    "LampGreen": (lambda: tex_glow((80, 240, 130), (20, 120, 60)), 0.2),
    "Plate": (lambda: solid(64, 64, (228, 224, 208), 0.04, 0.06), 0.5),
}


# ═════════ 形を作る道具 ═════════
class Mesh:
    def __init__(self):
        self.v, self.f = [], []   # f: (材質, [頂点番号], [uv], なめらかか)

    def add(self, mat, pts, uvs, normal, smooth=False):
        """normal の向きが表になるように、頂点の順をそろえて足す"""
        n = len(self.v)
        self.v += [Vector(p) for p in pts]
        self.face(mat, list(range(n, n + len(pts))), uvs, normal, smooth)

    def face(self, mat, idx, uvs, normal, smooth=False):
        p = [self.v[i] for i in idx]
        total = Vector((0, 0, 0))
        for k in range(1, len(p) - 1):
            total += (p[k] - p[0]).cross(p[k + 1] - p[0])
        if total.dot(Vector(normal)) < 0:
            idx, uvs = idx[::-1], uvs[::-1]
        self.f.append((mat, list(idx), list(uvs), smooth))

    def poly(self, mat, pts, normal, uvs=None):
        """平らな面。uvs を省くと、向いている軸に合わせたくり返しの UV"""
        if uvs is None:
            tile = MATERIALS[mat][1]
            axis = max(range(3), key=lambda k: abs(normal[k]))
            a, b = {0: (2, 1), 1: (0, 2), 2: (0, 1)}[axis]
            uvs = [(p[a] / tile, p[b] / tile) for p in pts]
        self.add(mat, pts, uvs, normal)

    def box(self, mat, x0, x1, y0, y1, z0, z1, skip=()):
        faces = {"-x": [(x0, y0, z0), (x0, y0, z1), (x0, y1, z1), (x0, y1, z0)],
                 "+x": [(x1, y0, z0), (x1, y0, z1), (x1, y1, z1), (x1, y1, z0)],
                 "-y": [(x0, y0, z0), (x1, y0, z0), (x1, y0, z1), (x0, y0, z1)],
                 "+y": [(x0, y1, z0), (x1, y1, z0), (x1, y1, z1), (x0, y1, z1)],
                 "-z": [(x0, y0, z0), (x1, y0, z0), (x1, y1, z0), (x0, y1, z0)],
                 "+z": [(x0, y0, z1), (x1, y0, z1), (x1, y1, z1), (x0, y1, z1)]}
        normals_ = {"-x": (-1, 0, 0), "+x": (1, 0, 0), "-y": (0, -1, 0), "+y": (0, 1, 0), "-z": (0, 0, -1), "+z": (0, 0, 1)}
        for key, pts in faces.items():
            if key not in skip:
                self.poly(mat, pts, normals_[key])

    def prism(self, mat, profile, a, b):
        """profile（(x, y) の並び。凸形）を Z の向きに a から b まで伸ばす"""
        cx = sum(p[0] for p in profile) / len(profile)
        cy = sum(p[1] for p in profile) / len(profile)
        mid = Vector((cx, cy, (a + b) / 2))
        n = len(profile)
        for i in range(n):
            p, q = profile[i], profile[(i + 1) % n]
            pts = [(p[0], p[1], a), (q[0], q[1], a), (q[0], q[1], b), (p[0], p[1], b)]
            out = sum((Vector(v) for v in pts), Vector()) / 4 - mid
            nn = (Vector(pts[1]) - Vector(pts[0])).cross(Vector((0, 0, 1)))
            if nn.dot(out) < 0:
                nn = -nn
            self.poly(mat, pts, tuple(nn.normalized()))
        for t, s in ((a, -1 if a < b else 1), (b, 1 if a < b else -1)):
            self.poly(mat, [(p[0], p[1], t) for p in profile], (0, 0, s))

    def sweep(self, mat, path, radius, sides=6, caps=True):
        """折れ線に沿った管（sides 角形）"""
        pts = [Vector(p) for p in path]
        tile = MATERIALS[mat][1]
        tangents = [(pts[min(i + 1, len(pts) - 1)] - pts[max(i - 1, 0)]).normalized() for i in range(len(pts))]
        up = Vector((0, 1, 0)) if abs(tangents[0].y) < 0.9 else Vector((1, 0, 0))
        side = tangents[0].cross(up).normalized()
        rings, length, lengths = [], 0.0, []
        for i, p in enumerate(pts):
            if i:
                length += (p - pts[i - 1]).length
                side = (side - tangents[i] * side.dot(tangents[i])).normalized()
            other = tangents[i].cross(side).normalized()
            rings.append(len(self.v))
            lengths.append(length)
            for k in range(sides):
                a = 2 * math.pi * (k + 0.5) / sides
                self.v.append(p + side * math.cos(a) * radius + other * math.sin(a) * radius)
        around = max(1, round(2 * math.pi * radius / tile))
        for i in range(len(pts) - 1):
            for k in range(sides):
                k2 = (k + 1) % sides
                idx = [rings[i] + k, rings[i] + k2, rings[i + 1] + k2, rings[i + 1] + k]
                ua, ub = around * k / sides, around * (k + 1) / sides
                va, vb = lengths[i] / tile, lengths[i + 1] / tile
                mid = sum((self.v[j] for j in idx), Vector()) / 4 - (pts[i] + pts[i + 1]) / 2
                self.face(mat, idx, [(ua, va), (ub, va), (ub, vb), (ua, vb)], tuple(mid), True)
        if caps:
            for i, s in ((0, -1), (len(pts) - 1, 1)):
                ring = [self.v[rings[i] + k].copy() for k in range(sides)]
                uv = [(0.5 + 0.4 * math.cos(2 * math.pi * k / sides), 0.5 + 0.4 * math.sin(2 * math.pi * k / sides)) for k in range(sides)]
                self.add(mat, ring, uv, tuple(tangents[i] * s))

    def rod(self, mat, a, b, radius, sides=4):
        self.sweep(mat, [a, b], radius, sides, False)

    def torus(self, mat, center, axis, R, r, seg=10, sides=4):
        c, n = Vector(center), Vector(axis).normalized()
        a = n.orthogonal().normalized()
        b = n.cross(a).normalized()
        start = len(self.v)
        for i in range(seg):
            t = 2 * math.pi * i / seg
            d = a * math.cos(t) + b * math.sin(t)
            for k in range(sides):
                s = 2 * math.pi * k / sides
                self.v.append(c + d * (R + r * math.cos(s)) + n * (r * math.sin(s)))
        tile = MATERIALS[mat][1]
        for i in range(seg):
            for k in range(sides):
                i2, k2 = (i + 1) % seg, (k + 1) % sides
                idx = [start + i * sides + k, start + i2 * sides + k, start + i2 * sides + k2, start + i * sides + k2]
                t = 2 * math.pi * (i + 0.5) / seg
                core = c + (a * math.cos(t) + b * math.sin(t)) * R
                mid = sum((self.v[j] for j in idx), Vector()) / 4 - core
                u0, u1 = i / seg * 2 * math.pi * R / tile, (i + 1) / seg * 2 * math.pi * R / tile
                v0, v1 = k / sides, (k + 1) / sides
                self.face(mat, idx, [(u0, v0), (u1, v0), (u1, v1), (u0, v1)], tuple(mid), True)

    def sphere(self, mat, center, r, seg=8, rings=5, squash=(1, 1, 1)):
        c = Vector(center)
        start = len(self.v)
        for j in range(rings + 1):
            p = math.pi * j / rings - math.pi / 2
            for i in range(seg):
                t = 2 * math.pi * i / seg
                self.v.append(c + Vector((math.cos(p) * math.cos(t) * r * squash[0], math.sin(p) * r * squash[1],
                                          math.cos(p) * math.sin(t) * r * squash[2])))
        for j in range(rings):
            for i in range(seg):
                i2 = (i + 1) % seg
                idx = [start + j * seg + i, start + j * seg + i2, start + (j + 1) * seg + i2, start + (j + 1) * seg + i]
                if j == 0:
                    idx = [idx[0], idx[2], idx[3]]
                elif j == rings - 1:
                    idx = idx[:3]
                mid = sum((self.v[k] for k in idx), Vector()) / len(idx) - c
                uv = [(((i + (1 if k in (1, 2) else 0)) / seg), (j + (1 if k >= 2 else 0)) / rings) for k in range(len(idx))]
                self.face(mat, idx, uv, tuple(mid), True)

    def disc(self, mat, center, normal, r, seg=10):
        """丸い面。UV は画像全体（画像の右は、正面から見た右）"""
        c, n = Vector(center), Vector(normal).normalized()
        right = n.cross(Vector((0, 1, 0))).normalized()   # Unity の座標で、正面から見て右になる向き
        up = right.cross(n).normalized()
        pts, uvs = [], []
        for i in range(seg):
            t = 2 * math.pi * i / seg
            pts.append(c + right * math.cos(t) * r + up * math.sin(t) * r)
            uvs.append((0.5 + 0.5 * math.cos(t), 0.5 + 0.5 * math.sin(t)))
        self.add(mat, pts, uvs, tuple(n))

    def picture(self, mat, x, z0, z1, y0, y1):
        """入口側（-X）を向いた、画像を1枚そのまま貼る面。正面から見て左は +Z"""
        self.add(mat, [(x, y0, z1), (x, y0, z0), (x, y1, z0), (x, y1, z1)], [(0, 0), (1, 0), (1, 1), (0, 1)], (-1, 0, 0))


def smooth_path(points, bend):
    """角を、短い2区間の丸みにする"""
    pts = [Vector(p) for p in points]
    out = [pts[0]]
    for i in range(1, len(pts) - 1):
        a, b, c = pts[i - 1], pts[i], pts[i + 1]
        if (b - a).normalized().dot((c - b).normalized()) > 0.995:
            continue                                   # まっすぐな所には、点を足さない
        r = min(bend, (b - a).length * 0.45, (c - b).length * 0.45)
        p, q = b + (a - b).normalized() * r, b + (c - b).normalized() * r
        out += [p, p.lerp(b, 0.5).lerp(b.lerp(q, 0.5), 0.5), q]
    out.append(pts[-1])
    result = [out[0]]
    for p in out[1:]:
        if (p - result[-1]).length > 1e-4:
            result.append(p)
    return result


def pipe(m, mat, points, radius, flange=1.9, bend=0.22):
    """配管。flange ごとに継ぎ手の輪を付ける。両端は壁や床の中に隠れるので、ふたは付けない"""
    sides = 8 if radius > 0.1 else 6 if radius > 0.05 else 5
    m.sweep(mat, smooth_path(points, max(bend, radius * 2.2)), radius, sides, False)
    if not flange:
        return
    travelled = flange * 0.55
    for i in range(1, len(points)):
        a, b = Vector(points[i - 1]), Vector(points[i])
        ln = (b - a).length
        d = (b - a) / ln
        while travelled < ln - 0.25:
            if travelled > 0.2:
                p = a + d * travelled
                m.sweep("DarkSteel", [p - d * 0.04, p + d * 0.04], radius * 1.3, sides)
            travelled += flange
        travelled -= ln


def valve(m, x, y, z, r, pipe_at):
    """入口側を向いた赤いハンドル。pipe_at の配管から軸が伸びる"""
    m.rod("Steel", pipe_at, (x, y, z), r * 0.16)
    m.torus("Red", (x, y, z), (1, 0, 0), r, r * 0.14)
    for k in range(3):
        a = math.pi * k / 3 + 0.3
        d = Vector((0, math.sin(a), math.cos(a))) * r
        m.rod("Red", Vector((x, y, z)) - d, Vector((x, y, z)) + d, r * 0.07)
    m.sphere("Brass", (x - r * 0.06, y, z), r * 0.2, 6, 4)


def meter(m, x, y, z, r, needle, pipe_at):
    """入口側を向いた圧力計（縁と目盛りは画像）"""
    m.rod("Brass", pipe_at, (x + 0.05, y, z), r * 0.18)
    m.sweep("Brass", [(x + 0.002, y, z), (x + 0.09, y, z)], r, 10, False)
    m.disc("Gauge", (x, y, z), (-1, 0, 0), r * 1.03)
    d = Vector((0, math.sin(needle), -math.cos(needle)))   # 正面から見て右は -Z
    e = Vector((0, d.z, -d.y)) * r * 0.06
    c = Vector((x - 0.006, y, z))
    m.add("Dark", [c - e, c + d * r * 0.7, c + e], [(0, 0), (0.5, 1), (1, 0)], (-1, 0, 0))


# ═════════ 車内 ═════════
vis, col, lever = Mesh(), Mesh(), Mesh()


def shell():
    # 床・壁・角・天井・奥の壁（波板や鋲は、ノーマルマップ）
    vis.poly("Floor", [(0, FLOOR, -W), (END, FLOOR, -W), (END, FLOOR, W), (0, FLOOR, W)], (0, 1, 0))
    for s in (-1, 1):
        vis.poly("Wall", [(0, FLOOR, s * W), (END, FLOOR, s * W), (END, CH_Y, s * W), (0, CH_Y, s * W)], (0, 0, -s))
        vis.poly("Roof", [(0, CH_Y, s * W), (END, CH_Y, s * W), (END, H, s * CH_Z), (0, H, s * CH_Z)], (0, -1, -s))
    vis.poly("Roof", [(0, H, -CH_Z), (END, H, -CH_Z), (END, H, CH_Z), (0, H, CH_Z)], (0, -1, 0))
    end = [(END, FLOOR, -W), (END, FLOOR, W), (END, CH_Y, W), (END, H, CH_Z), (END, H, -CH_Z), (END, CH_Y, -W)]
    vis.poly("EndWall", end, (-1, 0, 0), [((W - p[2]) / (2 * W), (p[1] - FLOOR) / (H - FLOOR)) for p in end])
    # 壁の下の見切り
    for s in (-1, 1):
        vis.box("DarkSteel", 0, END, FLOOR, FLOOR + 0.09, min(s * W, s * (W - 0.06)), max(s * W, s * (W - 0.06)), skip=("-y", "-x", "+x"))
    # 天井の骨組み
    for bx in (1.3, 3.9, 6.5, 9.1):
        pipe(vis, "DarkSteel", [(bx, 2.9, -2.52), (bx, 3.76, -2.52), (bx, 4.25, -2.03), (bx, 4.25, 2.03), (bx, 3.76, 2.52), (bx, 2.9, 2.52)], 0.055, 0, 0.2)
        for s in (-1, 1):
            vis.box("Dark", bx - 0.09, bx + 0.09, 2.82, 2.94, min(s * 2.57, s * 2.45), max(s * 2.57, s * 2.45))
    # 入口のしま模様
    vis.poly("Hazard", [(0.08, FLOOR + 0.003, -2.49), (0.4, FLOOR + 0.003, -2.49), (0.4, FLOOR + 0.003, 2.49), (0.08, FLOOR + 0.003, 2.49)], (0, 1, 0))


def rails():
    """荷締め用のレール（穴はノーマルマップと画像）"""
    for s in (-1, 1):
        end = 7.72 if s > 0 else 9.95
        for y in (1.25, 2.55):
            zi, zw = s * (W - 0.065), s * W
            vis.box("DarkSteel", 0.45, end, y - 0.075, y + 0.075, min(zi, zw), max(zi, zw), skip=("-z" if s > 0 else "+z", "+z" if s > 0 else "-z"))
            u = (end - 0.45) / 1.12
            vis.add("Rail", [(0.45, y - 0.075, zi), (end, y - 0.075, zi), (end, y + 0.075, zi), (0.45, y + 0.075, zi)],
                    [(0, 0), (u, 0), (u, 1), (0, 1)], (0, 0, -s))


def end_wall():
    """奥の壁: 運転席との小窓（黒）、ノルマの画面、出発レバーの台、レベルの札"""
    def frame(mat, x, z0, z1, y0, y1, t):
        vis.box(mat, x, END, y0 - t, y0, z0 - t, z1 + t, skip=("+x",))
        vis.box(mat, x, END, y1, y1 + t, z0 - t, z1 + t, skip=("+x",))
        vis.box(mat, x, END, y0, y1, z0 - t, z0, skip=("+x", "-y", "+y"))
        vis.box(mat, x, END, y0, y1, z1, z1 + t, skip=("+x", "-y", "+y"))

    frame("DarkSteel", 9.9, -0.74, 1.58, 2.74, 3.72, 0.12)
    vis.picture("Glass", END - 0.015, -0.74, 1.58, 2.74, 3.72)
    for k in range(1, 7):
        z = -0.74 + k * 2.32 / 7
        vis.rod("DarkSteel", (9.915, 2.72, z), (9.915, 3.74, z), 0.022)
    # ノルマの画面（文字は Unity 側で置く）
    frame("Steel", 9.9, -0.9, 1.75, 1.12, 2.38, 0.11)
    vis.picture("Screen", END - 0.03, -0.9, 1.75, 1.12, 2.38)
    # 出発レバーの台
    vis.box("DarkSteel", 9.87, END, 0.9, 2.62, -2.3, -1.12, skip=("+x",))
    vis.picture("Hazard", 9.868, -2.27, -1.15, 2.43, 2.59)
    vis.box("Dark", 9.855, 9.87, 1.3, 2.36, -1.8, -1.62, skip=("+x",))
    # レベルの札（数字は Unity 側で置く）
    vis.box("Brass", 9.93, END, 2.74, 3.18, -2.07, -1.35, skip=("+x",))
    vis.picture("Screen", 9.928, -2.03, -1.39, 2.78, 3.14)


def lockers():
    for k in range(3):
        x0 = 7.74 + k * 0.7
        x1 = x0 + 0.67
        vis.box("Locker", x0, x1, FLOOR, 2.3, 1.92, W, skip=("-y", "+z", "-z"))
        # 扉の面（通気口・取っ手・名札は画像とノーマルマップ）。車内の中央側（-Z）を向く
        vis.add("LockerDoor", [(x0, FLOOR, 1.92), (x1, FLOOR, 1.92), (x1, 2.3, 1.92), (x0, 2.3, 1.92)],
                [(0, 0), (1, 0), (1, 1), (0, 1)], (0, 0, -1))
    col.box("Dark", 7.74, 9.81, FLOOR, 2.3, 1.87, W, skip=("+z", "-y"))


def console():
    vis.box("Console", 7.0, 8.25, FLOOR, 0.98, -W, -1.62, skip=("-y", "-z"))
    vis.box("DarkSteel", 6.96, 8.29, 0.98, 1.05, -W, -1.58, skip=("-z",))
    vis.box("Dark", 6.985, 7.0, 0.24, 0.58, -2.4, -1.75, skip=("+x",))
    for i, mat in enumerate(("LampRed", "LampAmber", "LampGreen", "Glow")):
        z = -1.76 - i * 0.19
        vis.sweep("DarkSteel", [(6.975, 0.77, z), (7.0, 0.77, z)], 0.062, 8)
        vis.sphere(mat, (6.972, 0.77, z), 0.045, 6, 4, squash=(0.55, 1, 1))
    # 端末
    vis.box("Console", 7.28, 7.95, 1.05, 1.86, -2.5, -1.74, skip=("-y",))
    vis.box("Dark", 7.262, 7.28, 1.14, 1.78, -2.43, -1.81, skip=("+x",))
    vis.picture("TermScreen", 7.26, -2.4, -1.84, 1.17, 1.75)
    # 手元のキー（1枚の斜めの板。キーは画像とノーマルマップ）
    vis.add("Keys", [(7.08, 1.062, -1.86), (7.08, 1.062, -2.38), (7.26, 1.11, -2.38), (7.26, 1.11, -1.86)],
            [(0, 0), (1, 0), (1, 1), (0, 1)], (-0.25, 0.97, 0))
    pipe(vis, "Dark", [(7.95, 1.4, -2.1), (8.15, 1.4, -2.1), (8.2, 1.05, -2.2)], 0.025, 0)
    col.box("Dark", 6.96, 8.29, FLOOR, 1.05, -W, -1.58, skip=("-z", "-y"))
    col.box("Dark", 7.26, 7.95, 1.05, 1.86, -W, -1.74, skip=("-z", "-y"))


def wheel_arches():
    profile = [(5.3, FLOOR), (5.58, 0.52), (6.42, 0.52), (6.7, FLOOR)]
    for s in (-1, 1):
        vis.prism("Frame", profile, s * 2.1, s * W)
        col.prism("Dark", profile, s * 2.1, s * W)
        vis.rod("Yellow", (5.58, 0.525, s * 2.1), (6.42, 0.525, s * 2.1), 0.022)


def spare_tire():
    cx, cy, cz = 6.0, 1.92, -2.36
    vis.torus("Rubber", (cx, cy, cz), (0, 0, 1), 0.49, 0.16, 16, 8)
    vis.sweep("DarkSteel", [(cx, cy, cz - 0.1), (cx, cy, cz + 0.07)], 0.38, 16, False)
    rim = [(cx + math.cos(2 * math.pi * i / 16) * 0.38, cy + math.sin(2 * math.pi * i / 16) * 0.38, cz + 0.07) for i in range(16)]
    vis.add("Rim", rim, [(0.5 + 0.5 * math.cos(2 * math.pi * i / 16), 0.5 + 0.5 * math.sin(2 * math.pi * i / 16)) for i in range(16)], (0, 0, 1))
    vis.box("Dark", cx - 0.07, cx + 0.07, cy + 0.6, cy + 0.74, -W, cz + 0.05, skip=("-z",))
    col.box("Dark", cx - 0.65, cx + 0.65, cy - 0.65, cy + 0.65, -W, -2.2, skip=("-z",))


def straps():
    z = 2.44
    for x, low in ((5.45, 0.78), (6.15, 1.02)):
        vis.poly("Strap", [(x, 2.55, z), (x + 0.17, 2.55, z), (x + 0.15, low, z - 0.01), (x - 0.02, low, z - 0.01)], (0, 0, -1))
        vis.box("Steel", x - 0.03, x + 0.19, 1.56, 1.8, z - 0.05, z - 0.005, skip=("+z",))
        vis.box("Dark", x + 0.01, x + 0.15, 1.66, 1.7, z - 0.065, z - 0.05, skip=("+z",))
        vis.box("DarkSteel", x + 0.02, x + 0.15, 2.48, 2.62, z - 0.04, z + 0.04)
        vis.torus("Steel", (x + 0.06, low - 0.07, z - 0.01), (0, 0, 1), 0.07, 0.016, 8, 4)


def pipes():
    steel, dark, rust, yellow, green, copper = "Steel", "DarkSteel", "Rust", "Yellow", "Green", "Copper"
    # 奥の壁を囲む配管と、画面の下の配管
    pipe(vis, steel, [(9.85, FLOOR, 2.2), (9.85, 4.04, 2.2), (9.85, 4.08, -2.42), (9.85, 3.35, -2.42), (END, 3.35, -2.42)], 0.075)
    pipe(vis, rust, [(9.89, FLOOR, 1.96), (9.89, 2.55, 1.96), (END, 2.55, 1.96)], 0.045)
    pipe(vis, copper, [(9.85, FLOOR, -2.43), (9.85, 0.68, -2.43), (9.85, 0.68, -0.95), (9.85, 0.55, -0.6), (9.85, 0.55, 1.7), (9.85, 0.55, 1.96), (9.85, FLOOR, 1.96)], 0.062)
    valve(vis, 9.7, 0.68, -0.4, 0.14, (9.85, 0.6, -0.5))
    meter(vis, 9.74, 2.95, 2.0, 0.16, 2.4, (9.89, 2.55, 1.96))
    meter(vis, 9.74, 3.55, -0.99, 0.12, 0.7, (9.85, 4.07, -0.95))
    # 壁の下の配管
    pipe(vis, rust, [(0.5, FLOOR, 2.42), (0.5, 0.42, 2.42), (9.82, 0.42, 2.42), (9.82, FLOOR, 2.42)], 0.078)
    pipe(vis, dark, [(0.5, FLOOR, -2.42), (0.5, 0.42, -2.42), (9.7, 0.42, -2.42), (9.7, FLOOR, -2.42)], 0.078, 2.2)
    pipe(vis, copper, [(0.6, 0.74, W), (0.6, 0.74, 2.45), (9.75, 0.74, 2.45), (9.75, 0.74, W)], 0.043, 1.6)
    pipe(vis, yellow, [(0.6, 0.72, -W), (0.6, 0.72, -2.45), (9.65, 0.72, -2.45), (9.65, 0.72, -W)], 0.04, 2.0)
    # 右の立ち上がり（端末の奥）
    pipe(vis, green, [(8.55, FLOOR, -2.38), (8.55, 3.2, -2.38), (8.18, 3.58, -2.3), (7.6, 3.58, -2.3), (7.6, 3.58, -W)], 0.088)
    valve(vis, 8.33, 1.72, -2.22, 0.23, (8.55, 1.72, -2.38))
    meter(vis, 8.36, 2.46, -2.24, 0.165, -0.9 + math.pi / 2, (8.55, 2.4, -2.38))
    pipe(vis, copper, [(9.15, FLOOR, -2.45), (9.15, 3.5, -2.45), (9.15, 3.5, -W)], 0.054, 1.5)
    pipe(vis, steel, [(9.45, FLOOR, -2.45), (9.45, 3.28, -2.45), (9.45, 3.28, -W)], 0.054, 1.7)
    meter(vis, 9.0, 2.08, -2.26, 0.135, 2.6, (9.15, 2.0, -2.45))
    # 左の立ち上がり
    pipe(vis, yellow, [(7.18, 0.42, 2.36), (7.18, 3.15, 2.36), (7.55, 3.58, 2.28), (8.25, 3.58, 2.28), (8.25, 3.58, W)], 0.092)
    valve(vis, 6.95, 1.75, 2.19, 0.26, (7.18, 1.75, 2.36))
    meter(vis, 6.96, 2.46, 2.2, 0.165, 1.9, (7.18, 2.4, 2.36))
    pipe(vis, rust, [(7.56, 0.42, 2.46), (7.56, 3.28, 2.46), (7.56, 3.28, W)], 0.058, 1.4)
    meter(vis, 7.4, 2.9, 2.26, 0.135, 0.3, (7.56, 2.85, 2.46))
    valve(vis, 7.38, 1.02, 2.26, 0.155, (7.56, 1.02, 2.46))
    # 壁の上の配管
    for s, mat in ((1, steel), (-1, rust)):
        pipe(vis, mat, [(0.3, 3.45, s * 2.39), (9.8, 3.45, s * 2.39), (9.8, 3.45, s * W)], 0.083, 2.3)
    for s, y, mat in ((1, 3.14, dark), (1, 2.9, copper), (-1, 3.1, dark), (-1, 2.88, copper)):
        pipe(vis, mat, [(0.5, y, s * W), (0.5, y, s * 2.455), (9.7 - (y < 3) * 0.12, y, s * 2.455), (9.7 - (y < 3) * 0.12, y, s * W)], 0.043, 2.1 if s > 0 else 2.5)
    # 天井の配管
    pipe(vis, yellow, [(0.2, 4.02, 1.74), (END, 4.02, 1.74)], 0.108, 2.2)
    pipe(vis, dark, [(0.2, 4.07, -1.86), (END, 4.07, -1.86)], 0.083, 2.7)
    pipe(vis, rust, [(0.2, 4.15, 1.36), (END, 4.15, 1.36)], 0.064, 1.9)
    pipe(vis, green, [(0.2, 3.95, 2.15), (9.6, 3.95, 2.15), (9.6, H, 2.0)], 0.068, 2.5)
    pipe(vis, copper, [(0.2, 4.18, -1.55), (END, 4.18, -1.55)], 0.048, 1.7)
    pipe(vis, steel, [(0.2, 4.19, 0.86), (6.1, 4.19, 0.86), (6.1, H, 0.86)], 0.044, 1.9)
    # じゃばらの太いダクト（ひだはノーマルマップ）
    vis.sweep("Duct", [(0.2, 3.99, -1.18), (9.55, 3.99, -1.18)], 0.22, 8, False)
    for x in (1.0, 2.9, 4.8, 6.7, 8.6):
        vis.sweep("Dark", [(x - 0.03, 3.99, -1.18), (x + 0.03, 3.99, -1.18)], 0.245, 8)
    pipe(vis, steel, [(9.5, 3.99, -1.18), (9.62, 3.99, -1.18), (9.62, H, -1.18)], 0.17, 0)
    # 天井を横切る配管
    pipe(vis, rust, [(7.15, 3.36, W), (7.15, 3.6, 2.05), (7.15, 3.6, -2.05), (7.15, 3.36, -W)], 0.083, 2.1)
    pipe(vis, yellow, [(8.82, 3.33, W), (8.82, 3.62, 2.02), (8.82, 3.62, -2.02), (8.82, 3.33, -W)], 0.065, 2.1)
    valve(vis, 6.95, 3.6, -0.46, 0.18, (7.15, 3.6, -0.46))
    # たれたケーブル
    for a, b, c in (((4.35, H, 0.7), (4.6, 3.2, 0.05), (4.9, H, -0.6)),
                    ((5.8, H, -0.5), (6.1, 3.45, 0.2), (6.35, H, 0.75)),
                    ((7.55, H, 1.1), (7.8, 3.3, 0.55), (8.2, H, 0.15))):
        a, b, c = Vector(a), Vector(b), Vector(c)
        vis.sweep("Dark", [a.lerp(b, t / 6).lerp(b.lerp(c, t / 6), t / 6) for t in range(7)], 0.019, 4, False)


def lamps():
    for x in LAMPS:
        vis.box("DarkSteel", x - 0.2, x + 0.2, H - 0.12, H, -0.2, 0.2, skip=("+y",))
        vis.sphere("Glow", (x, H - 0.24, 0), 0.115, 8, 5, squash=(1, 1.15, 1))
        vis.torus("Dark", (x, H - 0.26, 0), (0, 1, 0), 0.165, 0.012, 8, 3)
        for axis in ((1, 0, 0), (0, 0, 1)):
            a = Vector(axis)
            path = [Vector((x, H - 0.12, 0)) + a * math.cos(t) * 0.17 + Vector((0, -math.sin(t) * 0.29, 0)) for t in [math.pi * i / 6 for i in range(7)]]
            vis.sweep("Dark", path, 0.012, 3, False)


def shutter_inside():
    """入口の上の、巻き取ったシャッターの箱（通路の壁の裏側も隠す）"""
    vis.box("DarkSteel", 0, 0.34, 3.76, H, -W, W, skip=("-x", "+x", "+y"))
    vis.poly("Shutter", [(0.34, 3.76, -W), (0.34, 3.76, W), (0.34, H, W), (0.34, H, -W)], (1, 0, 0))
    col.box("Dark", 0, 0.37, 3.76, H, -W, W, skip=("-x",))


def rear_frame():
    """通路側から見える、トラックの後ろ: 柱と尾灯、上の梁、巻き上げたシャッター、渡し板、タイヤ"""
    for s in (-1, 1):
        z0, z1 = sorted((s * 2.58, s * 3.0))
        vis.box("Frame", -0.42, 0.0, 0.0, 3.9, z0, z1, skip=("+x", "-y"))
        col.box("Dark", -0.42, 0.0, 0.0, 3.9, z0, z1, skip=("+x",))
        # 尾灯
        vis.box("Dark", -0.47, -0.42, 0.42, 1.52, *sorted((s * 2.65, s * 2.93)), skip=("+x",))
        for y, mat in ((1.32, "LampRed"), (0.97, "LampRed"), (0.62, "LampAmber")):
            vis.sweep("Steel", [(-0.485, y, s * 2.79), (-0.47, y, s * 2.79)], 0.122, 10)
            vis.sphere(mat, (-0.486, y, s * 2.79), 0.1, 8, 5, squash=(0.45, 1, 1))
        # しま模様のバンパー
        vis.box("Hazard", -0.54, -0.42, 0.02, 0.3, *sorted((s * 2.57, s * 3.05)), skip=("-y", "+x"))
        # 縦の配管
        pipe(vis, "Steel", [(-0.25, 0.0, s * 3.09), (-0.25, 3.55, s * 3.09), (-0.25, 3.8, s * 2.98)], 0.058, 1.6)
        # タイヤと泥よけ
        vis.sweep("Rubber", [(-0.08, 0.3, s * 3.0), (-0.08, 0.3, s * 3.22)], 0.5, 14)
        vis.sweep("DarkSteel", [(-0.08, 0.3, s * 3.22), (-0.08, 0.3, s * 3.235)], 0.22, 10)
        vis.box("DarkSteel", -0.66, 0.0, 0.86, 0.95, *sorted((s * 3.0, s * 3.24)))
    # 上の梁と、両端の灯り
    vis.box("Frame", -0.42, 0.0, 3.9, 4.6, -3.0, 3.0, skip=("+x",))
    for s in (-1, 1):
        vis.sweep("Steel", [(-0.445, 4.25, s * 2.68), (-0.42, 4.25, s * 2.68)], 0.115, 10)
        vis.sphere("LampAmber", (-0.445, 4.25, s * 2.68), 0.09, 8, 5, squash=(0.5, 1, 1))
    # 巻き上げたシャッター（板の段はノーマルマップ）
    vis.box("Shutter", -0.36, -0.02, 3.62, 3.9, -2.58, 2.58, skip=("+x", "+y"))
    vis.box("Hazard", -0.39, -0.02, 3.555, 3.62, -2.58, 2.58, skip=("+x",))
    pipe(vis, "Dark", [(-0.36, 3.56, -0.35), (-0.43, 3.5, -0.35), (-0.43, 3.5, 0.35), (-0.36, 3.56, 0.35)], 0.028, 0, 0.06)
    # 渡し板（見えない坂の当たり判定と同じ形）
    vis.poly("Floor", [(-0.35, 0.006, -2.56), (0.0, FLOOR + 0.002, -2.56), (0.0, FLOOR + 0.002, 2.56), (-0.35, 0.006, 2.56)], (-0.34, 0.94, 0))
    vis.rod("Steel", (-0.345, 0.012, -2.56), (-0.345, 0.012, 2.56), 0.012)
    # ナンバー
    vis.box("Plate", -0.45, -0.42, 1.66, 1.88, -3.0, -2.58, skip=("+x",))


def outer():
    """外側（上から見たときのための、簡単な箱）"""
    for s in (-1, 1):
        vis.poly("DarkSteel", [(0, 0, s * 2.75), (10.3, 0, s * 2.75), (10.3, 4.55, s * 2.75), (0, 4.55, s * 2.75)], (0, 0, s))
        vis.poly("DarkSteel", [(0, 0, s * W), (0, 0, s * 2.75), (0, 4.55, s * 2.75), (0, 4.55, s * W)], (-1, 0, 0))
    vis.poly("DarkSteel", [(0, 4.55, -2.75), (10.3, 4.55, -2.75), (10.3, 4.55, 2.75), (0, 4.55, 2.75)], (0, 1, 0))
    vis.poly("DarkSteel", [(10.3, 0, -2.75), (10.3, 0, 2.75), (10.3, 4.55, 2.75), (10.3, 4.55, -2.75)], (1, 0, 0))


def collision_shell():
    col.poly("Dark", [(0, FLOOR, -W), (END, FLOOR, -W), (END, FLOOR, W), (0, FLOOR, W)], (0, 1, 0))
    for s in (-1, 1):
        col.poly("Dark", [(0, FLOOR, s * W), (END, FLOOR, s * W), (END, CH_Y, s * W), (0, CH_Y, s * W)], (0, 0, -s))
        col.poly("Dark", [(0, CH_Y, s * W), (END, CH_Y, s * W), (END, H, s * CH_Z), (0, H, s * CH_Z)], (0, -1, -s))
    col.poly("Dark", [(0, H, -CH_Z), (END, H, -CH_Z), (END, H, CH_Z), (0, H, CH_Z)], (0, -1, 0))
    col.poly("Dark", [(END, FLOOR, -W), (END, FLOOR, W), (END, CH_Y, W), (END, H, CH_Z), (END, H, -CH_Z), (END, CH_Y, -W)], (-1, 0, 0))
    col.box("Dark", 9.86, END, 0.9, 2.62, -2.3, -1.12, skip=("+x",))


def departure_lever():
    """出発レバー（棒・握り・つまみ・根元の軸）。Unity では LEVER_BASE を軸に下へ引く"""
    lever.sweep("Steel", [LEVER_BASE, KNOB], 0.05, 6, False)
    lever.sweep("Dark", [LEVER_BASE.lerp(KNOB, 0.55), LEVER_BASE.lerp(KNOB, 0.82)], 0.07, 6)
    lever.sphere("Red", KNOB, 0.17, 10, 6)
    z = LEVER_BASE.z
    lever.sweep("Brass", [(LEVER_BASE.x - 0.02, LEVER_BASE.y, z - 0.13), (LEVER_BASE.x - 0.02, LEVER_BASE.y, z + 0.13)], 0.085, 8)


shell()
rails()
end_wall()
lockers()
console()
wheel_arches()
spare_tire()
straps()
pipes()
lamps()
shutter_inside()
rear_frame()
outer()
collision_shell()
departure_lever()


# ═════════ Blender へ ═════════
def save_image(name, arr):
    arr = np.clip(arr, 0, 1).astype(np.float32)
    h, w = arr.shape[:2]
    im = bpy.data.images.new(name, w, h, alpha=False)
    if name.endswith("_n"):
        im.colorspace_settings.name = "Non-Color"
    rgba = np.ones((h, w, 4), dtype=np.float32)
    rgba[..., :3] = arr
    im.pixels.foreach_set(rgba.ravel())
    im.filepath_raw = os.path.join(texture_dir, name + ".png")
    im.file_format = "PNG"
    im.save()
    bpy.data.images.remove(im)


NORMAL_MAPS = set()


def save_textures():
    os.makedirs(texture_dir, exist_ok=True)
    written = set()
    for name, (make, _) in MATERIALS.items():
        result = make()
        image, normal = result if isinstance(result, tuple) else (result, None)
        save_image("TruckE_" + name, image)
        written.add("TruckE_%s.png" % name)
        if normal is not None:
            save_image("TruckE_%s_n" % name, normal)
            written.add("TruckE_%s_n.png" % name)
            NORMAL_MAPS.add(name)
    # 使わなくなったトラックの画像は消す
    for path in glob.glob(os.path.join(texture_dir, "TruckE_*.png")):
        if os.path.basename(path) not in written:
            os.remove(path)
            if os.path.exists(path + ".meta"):
                os.remove(path + ".meta")


def load_image(full):
    im = bpy.data.images.load(os.path.join(texture_dir, full + ".png"), check_existing=True)
    im.filepath = "//TruckEntrance/textures/%s.png" % full
    return im


def material(name):
    full = "TruckE_" + name
    if full in bpy.data.materials:
        return bpy.data.materials[full]
    m = bpy.data.materials.new(full)
    m.use_nodes = True
    nodes, links = m.node_tree.nodes, m.node_tree.links
    bsdf = next(n for n in nodes if n.type == "BSDF_PRINCIPLED")
    if name in NORMAL_MAPS:
        ntex = nodes.new("ShaderNodeTexImage")
        ntex.image = load_image(full + "_n")
        ntex.image.colorspace_settings.name = "Non-Color"
        nmap = nodes.new("ShaderNodeNormalMap")
        links.new(ntex.outputs["Color"], nmap.inputs["Color"])
        links.new(nmap.outputs["Normal"], bsdf.inputs["Normal"])
    tex = nodes.new("ShaderNodeTexImage")
    tex.image = load_image(full)
    links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
    nodes.active = tex
    return m


def to_blender(p):      # プレハブ内の位置(m) → Blender（1 = 10m）
    return Vector((-p[0] / 10, -p[2] / 10, p[1] / 10))


def fill(obj, source, with_materials=True):
    """オブジェクトのメッシュの中身を作り直す（左右が反対になるので、頂点の順を逆にして面の向きを保つ）"""
    bpy.context.view_layer.update()
    inv = obj.matrix_world.inverted()
    me = obj.data
    me.clear_geometry()
    me.materials.clear()
    used = sorted({v for _, idx, _, _ in source.f for v in idx})
    remap = {v: i for i, v in enumerate(used)}
    verts = [inv @ to_blender(source.v[v]) for v in used]
    faces = [[remap[v] for v in idx[::-1]] for _, idx, _, _ in source.f]
    me.from_pydata(verts, [], faces)
    names = []
    for mat, _, _, _ in source.f:
        if mat not in names:
            names.append(mat)
    if with_materials:
        for name in names:
            me.materials.append(material(name))
    layer = me.uv_layers.new(name="UVMap")
    loop = 0
    for poly, (mat, idx, uvs, smooth) in zip(me.polygons, source.f):
        if with_materials:
            poly.material_index = names.index(mat)
        poly.use_smooth = smooth
        for uv in uvs[::-1]:
            layer.uv[loop].vector = uv
            loop += 1
    assert loop == len(me.loops), "面の数が合いません: %s" % obj.name
    me.update()
    me.calc_loop_triangles()
    return len(me.loop_triangles)


save_textures()
truck = bpy.data.objects["TruckMesh"]
handle = bpy.data.objects["Lever"]
handle.location = to_blender(KNOB)
collision = bpy.data.objects.get("TruckCollision")
if collision is None:
    collision = bpy.data.objects.new("TruckCollision", bpy.data.meshes.new("TruckCollision"))
    truck.users_collection[0].objects.link(collision)
collision.parent = truck.parent
collision.matrix_world = truck.matrix_world.copy()
collision.display_type = "WIRE"
collision.hide_render = True

counts = (fill(truck, vis), fill(handle, lever), fill(collision, col, False))
pts = [truck.matrix_world @ v.co for v in truck.data.vertices]
print("BUILD triangles visual/lever/collision", counts, "vertices", len(truck.data.vertices), "materials", len(truck.data.materials))
print("BUILD bounds(m)", [round(f(v), 2) for f, v in ((min, [-p.x * 10 for p in pts]), (max, [-p.x * 10 for p in pts]),
      (min, [p.z * 10 for p in pts]), (max, [p.z * 10 for p in pts]), (min, [-p.y * 10 for p in pts]), (max, [-p.y * 10 for p in pts]))])
bpy.context.preferences.filepaths.save_version = 0     # Truck.blend1 を作らない
bpy.ops.wm.save_as_mainfile(filepath=blend_path, compress=True, relative_remap=False)   # 画像のパスは、保存先から見た形のまま
print("BUILD saved", blend_path)


# ═════════ 確認画像 ═════════
if preview_dir:
    scene = bpy.context.scene
    for im in bpy.data.images:     # 保存先が変わったので、相対パスの画像を読み直す
        if im.filepath:
            im.reload()
    for o in bpy.data.objects:
        o.hide_render = o.name not in ("TruckMesh", "Lever")
    scene.render.engine = "BLENDER_WORKBENCH"
    sh = scene.display.shading
    sh.light = "STUDIO"
    sh.color_type = "TEXTURE"
    sh.show_backface_culling = True
    sh.show_cavity = True
    world = scene.world or bpy.data.worlds.new("w")
    scene.world = world
    world.color = (0.01, 0.01, 0.015)
    scene.view_settings.view_transform = "Standard"
    scene.render.resolution_x, scene.render.resolution_y = 960, 600
    scene.render.image_settings.file_format = "PNG"
    cam = bpy.data.cameras.new("pv_cam")
    cam.clip_start = 0.002
    cam_ob = bpy.data.objects.new("pv_cam", cam)
    scene.collection.objects.link(cam_ob)
    scene.camera = cam_ob
    os.makedirs(preview_dir, exist_ok=True)
    for name, eye, aim, lens in [("1_entrance", (0.6, 1.9, 0.0), (10.0, 2.0, 0.0), 18),
                                 ("2_back", (4.2, 2.0, 0.5), (10.0, 1.9, -0.2), 18),
                                 ("3_side", (3.2, 2.3, 1.4), (7.5, 1.6, -2.2), 17),
                                 ("4_outside", (-6.2, 2.2, 0.8), (0.0, 2.1, 0.0), 24)]:
        cam.lens = lens
        cam_ob.location = to_blender(eye)
        cam_ob.rotation_euler = (to_blender(aim) - to_blender(eye)).to_track_quat("-Z", "Y").to_euler()
        scene.render.filepath = os.path.join(preview_dir, name + ".png")
        bpy.ops.render.render(write_still=True)
    print("BUILD preview done")
