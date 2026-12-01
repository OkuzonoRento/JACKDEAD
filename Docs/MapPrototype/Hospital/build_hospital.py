"""病院マップ（1部屋 20m 四方・出入口はトラック側の1つ）の案を作り、確認用の画像を描く。

実行（どの .blend も開かない・保存しない）:
  blender --factory-startup --disable-autoexec -b --python Docs/MapPrototype/Hospital/build_hospital.py
          -- <出力フォルダ> <未使用> <Chips_v2/scripts の場所> <モニターの画像> <文字のフォント> [export]

最後に export を付けると、画像ではなく Unity 用の FBX・テクスチャ・hospital.json を出力する
（出力フォルダは Assets/Models/Map/Hospital。Unity 側は Assets/Editor/HospitalMapImporter が読み込む）。
部屋の土台と家具の部品は、旅館マップの Chips_v2/scripts/core.py と textures.py を使う。
"""
import os, sys

args = sys.argv[sys.argv.index("--") + 1:]
screen_png, font_path = args[3], args[4]
EXPORT = len(args) > 5 and args[5] == "export"
sys.argv = sys.argv[:sys.argv.index("--") + 1] + args[:3]
sys.dont_write_bytecode = True
_here = os.path.dirname(os.path.abspath(__file__))
_core = os.path.join(args[2], "core.py")
exec(compile(open(_core, encoding="utf-8").read(), _core, "exec"), globals())

import numpy as np

S = 0.1 if EXPORT else 1.0  # 画像は実寸（1 = 1m）で、Unity 用は旅館マップと同じ 1/10 で作る
for o in list(scene.objects):
    bpy.data.objects.remove(o)


# ───────────────────────── 材質 ─────────────────────────

def image_material(name, arr):
    h, w = arr.shape[:2]
    im = bpy.data.images.new(name, w, h, alpha=False)
    rgba = np.ones((h, w, 4), dtype=np.float32)
    rgba[..., :3] = np.clip(arr, 0, 1)
    im.pixels.foreach_set(rgba.ravel())
    im.filepath_raw = os.path.join(out_dir, "textures", name + ".png")
    im.file_format = 'PNG'
    im.save()
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    nodes = m.node_tree.nodes
    bsdf = next(n for n in nodes if n.type == 'BSDF_PRINCIPLED')
    bsdf.inputs['Roughness'].default_value = 0.9
    tex = nodes.new('ShaderNodeTexImage')
    tex.image = im
    tex.interpolation = 'Closest'
    m.node_tree.links.new(tex.outputs['Color'], bsdf.inputs['Base Color'])
    MATS[name] = m
    MAT_ORDER.append(name)
    return m


def glow_material(name, color, strength, image=None):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    nodes, links = m.node_tree.nodes, m.node_tree.links
    nodes.clear()
    output = nodes.new('ShaderNodeOutputMaterial')
    emit = nodes.new('ShaderNodeEmission')
    emit.inputs['Strength'].default_value = strength
    emit.inputs['Color'].default_value = (*color, 1)
    if image:
        tex = nodes.new('ShaderNodeTexImage')
        tex.image = bpy.data.images.load(image)
        links.new(tex.outputs['Color'], emit.inputs['Color'])
    links.new(emit.outputs['Emission'], output.inputs['Surface'])
    MATS[name] = m
    MAT_ORDER.append(name)
    return m


T_ = textures
rgb = lambda r, g, b: np.array((r, g, b), dtype=np.float32)


def or_floor():
    img = T_.fill(512, 512, "Paper", 0.04, 3) * rgb(0.86, 0.98, 0.98)
    for i in range(8):
        for j in range(8):
            if (i + j) % 2:
                img[j * 64:j * 64 + 64, i * 64:i * 64 + 64] *= rgb(0.55, 0.72, 0.66)
    for k in range(8):
        T_.rect(img, k * 64, 0, 3, 512, rgb(0.22, 0.25, 0.23))
        T_.rect(img, 0, k * 64, 512, 3, rgb(0.22, 0.25, 0.23))
    for _ in range(8):
        T_.crack(img, T_.rng.integers(20, 490), T_.rng.integers(20, 490), T_.rng.integers(10, 24), rgb(0.2, 0.2, 0.18))
    T_.stains(img, 9, rgb(0.22, 0.04, 0.02), (8, 34), 0.75)
    T_.stains(img, 7, rgb(0.2, 0.17, 0.1), (20, 55), 0.4)
    return img


def or_wall():
    img = T_.fill(512, 512, "Plaster", 0.05, 3) * rgb(0.8, 1.12, 1.12)
    tiles = T_.fill(192, 512, "Paper", 0.04, 3) * rgb(0.9, 1.0, 1.0)
    for x in range(0, 512, 32):
        T_.rect(tiles, x, 0, 2, 192, rgb(0.3, 0.33, 0.3))
    for y in range(0, 192, 32):
        T_.rect(tiles, 0, y, 512, 2, rgb(0.3, 0.33, 0.3))
    for _ in range(8):
        T_.rect(tiles, T_.rng.integers(0, 15) * 32 + 2, T_.rng.integers(0, 6) * 32 + 2, 30, 30, rgb(0.22, 0.25, 0.22))
    img[:192] = tiles
    T_.rect(img, 0, 190, 512, 14, rgb(0.12, 0.34, 0.28))
    for _ in range(18):
        x, ln = T_.rng.integers(20, 490), T_.rng.integers(60, 260)
        for k in range(ln):
            T_.rect(img, x + T_.rng.integers(-1, 2), 511 - k, T_.rng.integers(3, 9), 1, rgb(0.25, 0.18, 0.08), 0.4 * (1 - k / ln))
    T_.stains(img, 8, rgb(0.18, 0.14, 0.07), (15, 50), 0.45)
    T_.blob(img, 380, 120, 30, 20, rgb(0.25, 0.03, 0.02), 0.9)
    img *= np.linspace(1.0, 0.72, 512, dtype=np.float32)[:, None, None]
    return img


def or_ceiling():
    img = T_.fill(512, 512, "Plaster", 0.05, 4) * rgb(0.75, 0.9, 0.9)
    for k in range(0, 512, 128):
        T_.rect(img, k, 0, 5, 512, rgb(0.14, 0.16, 0.15))
        T_.rect(img, 0, k, 512, 5, rgb(0.14, 0.16, 0.15))
    T_.stains(img, 8, rgb(0.14, 0.1, 0.05), (20, 60), 0.5)
    return img


def den_floor():
    img = T_.fill(512, 512, "Stone", 0.12, 4) * 0.8
    for _ in range(10):
        T_.crack(img, T_.rng.integers(20, 490), T_.rng.integers(20, 490), T_.rng.integers(10, 28), rgb(0.08, 0.08, 0.08))
    T_.rect(img, 190, 190, 130, 130, rgb(0.1, 0.1, 0.11))
    for x in range(198, 318, 18):
        T_.rect(img, x, 198, 8, 114, rgb(0.01, 0.01, 0.01))
    T_.stains(img, 8, rgb(0.2, 0.03, 0.02), (10, 45), 0.7)
    T_.stains(img, 8, rgb(0.12, 0.09, 0.05), (20, 60), 0.5)
    return img


def den_wall():
    img = T_.fill(512, 512, "Metal", 0.07, 3) * rgb(0.72, 0.78, 0.8)
    wave = 1 + 0.32 * np.sin(np.arange(512, dtype=np.float32) / 512 * 6.283 * 14)
    img *= wave[None, :, None]
    T_.stains(img, 16, rgb(0.36, 0.13, 0.04), (10, 48), 0.65)
    for y in (6, 150, 330, 492):
        T_.rect(img, 0, y, 512, 14, rgb(0.13, 0.14, 0.15))
        for x in range(10, 512, 40):
            T_.rect(img, x, y + 5, 4, 4, rgb(0.5, 0.52, 0.5))
    for x in range(-40, 560, 44):
        for k in range(58):
            T_.rect(img, x + k, 20 + k, 22, 1, rgb(0.75, 0.55, 0.05))
    T_.rect(img, 0, 78, 512, 6, rgb(0.05, 0.05, 0.05))
    img *= np.linspace(1.0, 0.7, 512, dtype=np.float32)[:, None, None]
    return img


def den_ceiling():
    img = T_.fill(512, 512, "Metal", 0.08, 4) * 0.45
    for k in range(0, 512, 128):
        T_.rect(img, k, 0, 20, 512, rgb(0.05, 0.05, 0.05))
        T_.rect(img, 0, k, 512, 8, rgb(0.1, 0.1, 0.1))
    return img


image_material("OrFloor", or_floor())
image_material("OrWall", or_wall())
image_material("OrCeiling", or_ceiling())
image_material("DenFloor", den_floor())
image_material("DenWall", den_wall())
image_material("DenCeiling", den_ceiling())
glow_material("Screen", (1, 1, 1), 1.25, screen_png)
glow_material("LampGlow", (1.0, 0.93, 0.76), 5.0)
glow_material("ColdGlow", (0.75, 0.95, 1.0), 5.0)
glow_material("RedGlow", (1.0, 0.06, 0.03), 5.0)
glow_material("SignRed", (1.0, 0.08, 0.05), 3.0)
glow_material("SignGreen", (0.15, 1.0, 0.55), 3.0)


# ───────────────────────── 部屋と部品 ─────────────────────────

CHIPS["H"] = (set(ALL), [(0, -1)])


class Ward(Room):
    ceil_mat = "Ceiling"
    frame_mat = "DarkWood"

    def build_ceiling(self):
        for i0, j0, i1, j1 in merge_tiles(self.tiles | self.pit_tiles):
            pts = [(-10 + i * TS, -10 + j * TS, H) for i, j in ((i0, j0), (i0, j1), (i1, j1), (i1, j0))]
            self.solid.face(pts, [((p[0] + 10) / C, (p[1] + 10) / C) for p in pts], self.ceil_mat)

    def door(self, edge, d, along):
        w = DOOR_W / 2
        self.wall_span(edge, d, along, -C / 2, -w)
        self.wall_span(edge, d, along, w, C / 2)
        self.wall_span(edge, d, along, -w, w, DOOR_H, H)
        depth = 0.45

        def block(mesh, offset, z, length, height, thick):
            x = edge[0] + along[0] * offset - d[0] * thick / 2
            y = edge[1] + along[1] * offset - d[1] * thick / 2
            size = (length, thick, height) if along[0] else (thick, length, height)
            mesh.box((x, y, z), size, self.frame_mat)

        for s in (-1, 1):
            block(self.solid, s * (w + 0.15), DOOR_H / 2, 0.3, DOOR_H, depth)
        block(self.solid, 0, DOOR_H + 0.17, DOOR_W + 0.9, 0.34, depth + 0.04)


lights = []   # (位置, 色, 強さ)
texts = []    # (文字, 位置, 大きさ, 材質)
monitors = [] # モニターの画面の中心（Blender の m）
stations = [] # 検査台の中心と半径
machines = [] # 自販機の窓の中の品物の位置（左から順）


def disc(mesh, x, y, z, r, mat, n=8):
    """下を向いた光る面"""
    pts = [(x + r * math.cos(-2 * math.pi * i / n), y + r * math.sin(-2 * math.pi * i / n), z) for i in range(n)]
    mesh.face(pts, [(0.5, 0.5)] * n, mat)


def operating_table(r, x, y, base, top, cloth, stain=True):
    r.solid.box((x, y, 0.45), (0.55, 0.9, 0.9), base)
    r.deco.box((x, y, 0.06), (1.1, 1.6, 0.12), base)
    r.solid.box((x, y, 0.98), (1.35, 2.7, 0.16), top)
    r.deco.box((x, y - 0.15, 1.09), (1.25, 2.0, 0.05), cloth)
    r.deco.box((x, y + 1.05, 1.15), (0.8, 0.42, 0.18), "Paper")
    if stain:
        r.deco.box((x + 0.18, y - 0.4, 1.125), (0.55, 0.7, 0.012), "RedCloth", rz=24)
        r.deco.box((x - 0.5, y - 1.0, 0.013), (0.9, 1.2, 0.006), "Stain", rz=40)


def monitor(r, x, y):
    """B案の画面を映した、手術台の横のモニター（部屋の入口を向く）"""
    r.deco.box((x, y, 0.06), (0.9, 0.7, 0.12), "Metal")
    r.solid.box((x, y + 0.05, 0.85), (0.14, 0.14, 1.6), "Metal")
    r.solid.box((x, y, 2.05), (1.72, 0.16, 1.22), "BlackLacquer")
    w, z0, z1 = 0.79, 1.51, 2.59
    pts = [(x - w, y - 0.09, z0), (x + w, y - 0.09, z0), (x + w, y - 0.09, z1), (x - w, y - 0.09, z1)]
    u0, u1, v0, v1 = 310 / 1920, 1610 / 1920, 1 - 990 / 1080, 1 - 110 / 1080
    monitors.append((x, y - 0.09, (z0 + z1) / 2))
    if not EXPORT:  # ゲームでは、画面の部品を Unity で重ねる
        r.deco.face(pts, [(u0, v0), (u1, v0), (u1, v1), (u0, v1)], "Screen")
    lights.append(((x, y - 0.9, 2.0), (0.2, 1.0, 0.55), 18))


def surgical_lamp(r, x, y, body, glow, color, power):
    r.deco.box((x, y, 5.0), (0.14, 0.14, 2.0), body)
    r.deco.prism((x, y, 3.88), 0.95, 0.3, body, n=6, r_top=0.4)
    disc(r.deco, x, y, 3.72, 0.78, glow)
    for k in range(3):
        a = k * 2.094 + 0.5
        disc(r.deco, x + 0.42 * math.cos(a), y + 0.42 * math.sin(a), 3.71, 0.2, "ColdGlow")
    lights.append(((x, y, 3.4), color, power))


def hanging_cloth(r, x, y0, y1, mat, z0=0.35, z1=3.0, torn=False):
    """上の棒から垂らした仕切りの布（奥行き方向）"""
    r.deco.box((x, (y0 + y1) / 2, z1 + 0.05), (0.08, y1 - y0 + 0.2, 0.08), "Metal")
    n = 7
    step = (y1 - y0) / n
    for k in range(n):
        a, b = y0 + k * step, y0 + (k + 1) * step
        xa, xb = x + (0.14 if k % 2 else -0.14), x + (-0.14 if k % 2 else 0.14)
        low = z0 + (r.rng.uniform(0.0, 0.9) if torn else 0.0)
        r.deco.quad([(xa, a, low), (xb, b, low), (xb, b, z1), (xa, a, z1)], mat, both=True)
    for end in (y0, y1):
        r.solid.box((x, end, (z1 + 0.1) / 2), (0.1, 0.1, z1 + 0.1), "Metal")


def cabinet_row(r, y, xs, frame, front):
    for x in xs:
        r.solid.box((x, y, 1.25), (2.2, 0.55, 2.5), frame, faces={"front": front})


def bench(r, x, y, rz, mat):
    r.part(r.solid, x, y, rz, 0, 0, 0.55, (3.0, 0.7, 0.14), mat)
    for s in (-1.3, 1.3):
        r.part(r.solid, x, y, rz, s, 0, 0.24, (0.14, 0.6, 0.48), "Metal")


def iv_stand(r, x, y):
    r.deco.box((x, y, 0.03), (0.6, 0.6, 0.06), "Metal")
    r.deco.box((x, y, 1.1), (0.06, 0.06, 2.2), "Metal")
    r.deco.box((x + 0.18, y, 2.15), (0.44, 0.05, 0.05), "Metal")
    r.deco.box((x + 0.36, y, 1.82), (0.24, 0.12, 0.5), "RedCloth")


def pipe(r, a, b, z, thick, mat):
    cx, cy = (a[0] + b[0]) / 2, (a[1] + b[1]) / 2
    r.deco.box((cx, cy, z), (abs(b[0] - a[0]) + thick, abs(b[1] - a[1]) + thick, thick), mat)


BEDS = [-6.2, 0.0, 6.2]


def style_inn():
    """案A：旅館の離れの闇医院（今のマップと同じ和風）"""
    r = type("Inn", (Ward,), {})("H", floor="Plank", wall="Plaster", seed=7)
    for x in BEDS:
        r.stage(x, 4.4, 4.6, 6.2)
        operating_table(r, x - 0.7, 4.4, "DarkWood", "Plank2", "PaleCloth")
        monitor(r, x + 1.25, 4.9)
        r.lantern(x - 0.7, 4.4, 3.6)
        lights.append(((x - 0.7, 4.0, 3.0), (1.0, 0.62, 0.3), 150))
        r.pot(x + 2.1, 2.2)
    for x in (-3.15, 3.15):
        r.byobu(x, 3.6, 90, 5)
        r.partition(x, 7.6, 90, 3.0)
    cabinet_row(r, 9.35, [-7.8, -5.4, 5.4, 7.8], "DarkWood", "shelf")
    r.counter(6.4, -3.6, 90, 4.2, 1.1)
    r.shelf(9.35, -3.6, -90, 3.4, 2.6)
    r.lantern(6.4, -3.6, 3.3, "RedCloth")
    lights.append(((5.4, -3.6, 2.8), (1.0, 0.35, 0.18), 110))
    for y in (-2.4, -5.6):
        bench(r, -7.6, y, 90, "Plank")
    r.noren(0, -9.4, 0)
    r.noren(0, 9.0, 0, "Curtain")
    for x, y in ((-6.5, -7.5), (2.6, -6.8)):
        r.lantern(x, y, 3.6)
        lights.append(((x, y, 3.1), (1.0, 0.7, 0.4), 95))
    r.cushion(-8.6, -4.0)
    r.tray(6.4, -2.4)
    r.drag(-2.0, -2.0, 62, 6)
    r.decay(3, 0, 2)
    texts.append(("闇医院", (0.0, 9.55, 5.15), 1.35, "SignRed"))
    lights.append(((0, 8.2, 4.0), (1.0, 0.2, 0.1), 60))
    lights.append(((0, -4.0, 4.6), (1.0, 0.75, 0.5), 140))
    return r


def style_surgery():
    """案B：昭和の古い手術室（タイルと手術灯）"""
    r = type("Surgery", (Ward,), {"ceil_mat": "OrCeiling", "frame_mat": "Metal"})("H", floor="OrFloor", wall="OrWall", seed=11)
    for x in BEDS:
        operating_table(r, x - 0.7, 4.2, "Metal", "Stone", "PaleCloth")
        monitor(r, x + 1.3, 4.7)
        surgical_lamp(r, x - 0.7, 4.0, "Metal", "LampGlow", (0.86, 0.97, 0.95), 165)
        iv_stand(r, x - 2.0, 5.4)
        r.solid.box((x - 2.05, 3.1, 0.5), (0.8, 0.6, 1.0), "Metal", faces={"top": "tray"})  # モニターの前は空けておく
    for x in (-3.15, 3.15):
        hanging_cloth(r, x, 1.8, 7.8, "TileWall", torn=True)
    cabinet_row(r, 9.35, [-7.8, -5.4, 5.4, 7.8], "Metal", "shelf")
    r.counter(6.4, -3.6, 90, 4.2, 1.1, "Stone", "TileWall")
    r.shelf(9.35, -3.6, -90, 3.4, 2.6)
    for y in (-2.4, -5.6):
        bench(r, -7.6, y, 90, "BlueCloth")
    for x, y in ((-6.0, -4.5), (0.0, -5.0), (6.0, -6.5), (0.0, 8.4)):
        r.deco.box((x, y, 5.9), (2.4, 0.5, 0.14), "Metal")
        pts = [(x - 1.1, y - 0.18, 5.8), (x - 1.1, y + 0.18, 5.8), (x + 1.1, y + 0.18, 5.8), (x + 1.1, y - 0.18, 5.8)]
        r.deco.face(pts, [(0.5, 0.5)] * 4, "ColdGlow")
        lights.append(((x, y, 5.0), (0.65, 0.92, 0.88), 120))
    r.drag(-2.0, -2.0, 62, 7)
    r.decay(3, 0, 1)
    texts.append(("手術室", (0.0, 9.55, 5.15), 1.2, "SignRed"))
    lights.append(((0, 8.2, 4.1), (1.0, 0.15, 0.08), 45))
    return r


def prism_n(mesh, x, y, z0, z1, radius, mat, n=16, bottom=False):
    """角の多い柱（旅館の部品の prism は6角まで）"""
    low = [(x + radius * math.cos(2 * math.pi * i / n), y + radius * math.sin(2 * math.pi * i / n), z0) for i in range(n)]
    high = [(p[0], p[1], z1) for p in low]
    for i in range(n):
        j = (i + 1) % n
        mesh.skin([low[i], low[j], high[j], high[i]], mat)
    mesh.skin(high, mat)
    if bottom:
        mesh.skin(low[::-1], mat)


def scan_station(r, x, y):
    """中央の検査台（丸い台と、真上の機械）。光の輪と光の柱は、Unity で重ねて動かす"""
    prism_n(r.solid, x, y, 0.0, 0.14, 1.55, "Metal")
    prism_n(r.solid, x, y, 0.14, 0.24, 1.2, "BlackLacquer")
    prism_n(r.deco, x, y, 4.35, 4.7, 1.35, "Metal", bottom=True)
    r.deco.box((x, y, 5.35), (0.3, 0.3, 1.3), "BlackLacquer")
    stations.append((x, y, 1.2))
    lights.append(((x, y - 1.4, 3.6), (0.75, 0.9, 0.85), 130))


def vending_case(r, y, x=8.75):
    """壁ぎわの自販機（部屋の中央を向く）。品物・名前と値段・ボタンは Unity で置く"""
    r.solid.box((x, y, 1.45), (1.1, 1.75, 2.9), "Rust")
    r.deco.box((x - 0.03, y, 3.0), (1.04, 1.55, 0.22), "Metal")
    face = x - 0.57
    r.deco.box((face, y, 1.78), (0.03, 1.36, 1.18), "Stone")
    for dy in (-0.72, 0.72):
        r.deco.box((face - 0.05, y + dy, 1.78), (0.1, 0.1, 1.34), "OldGold")
    for dz in (1.13, 2.43):
        r.deco.box((face - 0.05, y, dz), (0.1, 1.54, 0.1), "OldGold")
    r.deco.box((face - 0.01, y, 2.74), (0.05, 1.42, 0.42), "BlackLacquer")
    r.deco.box((face - 0.2, y, 1.24), (0.34, 0.8, 0.07), "Metal")
    r.deco.box((face - 0.02, y + 0.38, 0.62), (0.06, 0.55, 0.38), "BlackLacquer")
    machines.append((face, y, 1.6))
    lights.append(((x - 1.1, y, 1.9), (0.6, 0.85, 0.9), 22))


def style_den():
    """案C：地下の闇手術室（トラックと同じ鉄と配管）。中央に検査台1つ、右の壁に自販機のショップ"""
    r = type("Den", (Ward,), {"ceil_mat": "DenCeiling", "frame_mat": "Rust"})("H", floor="DenFloor", wall="DenWall", seed=23)
    scan_station(r, 0.0, 2.0)
    monitor(r, 2.75, 2.5)
    for i in range(7):  # 回復キット・鎮静剤・エナドリ・ラジオ・スタンガン・二連ショットガン・散弾（Unity の並びと同じ順）
        vending_case(r, 6.4 - i * 2.05)
    cabinet_row(r, 9.35, [-7.8, -5.4], "Rust", "shelf")
    r.crates(-8.4, -0.4, 12)
    r.barrel(-8.5, 6.6)
    r.barrel(-7.4, 7.9)
    iv_stand(r, -3.6, 4.4)
    for y in (-2.4, -5.6):
        bench(r, -7.6, y, 90, "Rust")
    for z, th, m, off in ((4.9, 0.26, "Rust", 9.55), (4.4, 0.16, "Metal", 9.5), (3.95, 0.1, "OldGold", 9.62)):
        pipe(r, (-off, off), (off, off), z, th, m)
        pipe(r, (-off, -off), (-off, off), z, th, m)
        pipe(r, (off, -off), (off, off), z, th, m)
    for x in (-8.9, -4.6, 4.6, 8.9):
        r.deco.box((x, 9.6, 2.5), (0.2, 0.2, 5.0), "Rust")
    for x, y in ((-9.4, -6.8), (9.4, -8.4), (-9.4, 6.4), (9.4, 8.4)):
        r.deco.box((x, y, 3.2), (0.3, 0.3, 0.5), "RedCloth")
        disc(r.deco, x, y, 2.93, 0.2, "RedGlow")
        lights.append(((x * 0.93, y, 2.9), (1.0, 0.1, 0.04), 75))
    for x, y in ((-5.0, -5.0), (4.0, -6.0), (-5.0, 4.0), (4.6, 4.6)):
        r.deco.box((x, y, 5.1), (0.05, 0.05, 1.8), "BlackLacquer")
        r.deco.prism((x, y, 4.15), 0.34, 0.26, "Rust", n=6, r_top=0.1)
        disc(r.deco, x, y, 4.0, 0.2, "LampGlow")
        lights.append(((x, y, 3.8), (1.0, 0.72, 0.42), 105))
    r.drag(-2.0, -4.0, 62, 6)
    r.decay(3, 0, 1)
    texts.append(("手術", (0.0, 9.35, 3.0), 1.5, "SignGreen"))
    texts.append(("SHOP", (9.0, 0.25, 3.62), 0.8, "SignRed", -90))
    lights.append(((0, 8.0, 3.0), (0.2, 1.0, 0.55), 45))
    lights.append(((7.6, 0.25, 4.4), (1.0, 0.25, 0.15), 40))
    return r

STYLES = (("A", "旅館の闇医院", style_inn), ("B", "昭和の古い手術室", style_surgery), ("C", "地下の闇手術室", style_den))
SIGN_COLORS = {"SignRed": (1.0, 0.16, 0.1), "SignGreen": (0.25, 1.0, 0.6)}

if EXPORT:
    import json
    os.makedirs(os.path.join(out_dir, "fbx"), exist_ok=True)
    rooms = []
    for key, title, build in STYLES[2:]:  # ゲームで使うのは案Cだけ（A・B は検査台と自販機がない古い案）
        lights.clear()
        texts.clear()
        monitors.clear()
        stations.clear()
        machines.clear()
        room = build()
        name = "Hospital_" + key
        root = bpy.data.objects.new(name, room.solid.make(name))
        child = bpy.data.objects.new(name + "_Deco", room.deco.make(name + "_Deco"))
        scene.collection.objects.link(root)
        scene.collection.objects.link(child)
        child.parent = root
        for o in scene.objects:
            o.select_set(False)
        root.select_set(True)
        child.select_set(True)
        bpy.context.view_layer.objects.active = root
        bpy.ops.export_scene.fbx(filepath=os.path.join(out_dir, "fbx", name + ".fbx"), use_selection=True, object_types={'MESH'},
                                 axis_up='Z', axis_forward='-X', use_space_transform=False, apply_scale_options='FBX_SCALE_ALL',
                                 path_mode='RELATIVE')
        rooms.append({
            "name": name, "title": title,
            "lights": [{"x": p[0], "y": p[1], "z": p[2], "r": c[0], "g": c[1], "b": c[2], "power": w} for p, c, w in lights],
            "monitors": [{"x": p[0], "y": p[1], "z": p[2]} for p in monitors],
            "signs": [{"text": t[0], "x": t[1][0], "y": t[1][1], "z": t[1][2], "size": t[2], "turn": t[4] if len(t) > 4 else 0,
                       "r": SIGN_COLORS[t[3]][0], "g": SIGN_COLORS[t[3]][1], "b": SIGN_COLORS[t[3]][2]} for t in texts],
            "stations": [{"x": p[0], "y": p[1], "radius": p[2]} for p in stations],
            "machines": [{"x": p[0], "y": p[1], "z": p[2]} for p in machines],
        })
        print(f"ROOM {name} lights={len(lights)} monitors={len(monitors)}")
        bpy.data.objects.remove(child)
        bpy.data.objects.remove(root)
    with open(os.path.join(out_dir, "hospital.json"), "w", encoding="utf-8") as file:
        json.dump({"rooms": rooms}, file, ensure_ascii=False, indent=1)
    # core.py が書き出す旅館のテクスチャは、旅館マップの物を使うので消す
    folder = os.path.join(out_dir, "textures")
    for item in os.listdir(folder):
        if item.startswith("Ryokan_") and item.endswith(".png"):
            os.remove(os.path.join(folder, item))
    print("DONE")
    sys.exit(0)

# ───────────────────────── 描画 ─────────────────────────

scene.render.engine = 'BLENDER_EEVEE'
scene.view_settings.view_transform = 'Standard'
scene.world = scene.world or bpy.data.worlds.new("w")
scene.world.use_nodes = True
background = scene.world.node_tree.nodes.get('Background')
background.inputs['Color'].default_value = (0.004, 0.004, 0.006, 1)
background.inputs['Strength'].default_value = 1.0
cam = bpy.data.cameras.new("cam")
cam_obj = bpy.data.objects.new("cam", cam)
scene.collection.objects.link(cam_obj)
scene.camera = cam_obj
font = bpy.data.fonts.load(font_path)


def shot(path, eye, target, lens, res):
    cam.lens = lens
    cam_obj.location = eye
    cam_obj.rotation_euler = (Vector(target) - Vector(eye)).to_track_quat('-Z', 'Y').to_euler()
    scene.render.resolution_x, scene.render.resolution_y = res
    scene.render.filepath = path
    bpy.ops.render.render(write_still=True)


for key, _title, build in STYLES:
    lights.clear()
    texts.clear()
    monitors.clear()
    stations.clear()
    machines.clear()
    room = build()
    for m in MATS.values():
        m.use_backface_culling = True
    made = []
    for part, name in ((room.solid, key), (room.deco, key + "_Deco")):
        o = bpy.data.objects.new(name, part.make(name))
        scene.collection.objects.link(o)
        made.append(o)
    for i, (pos, color, power) in enumerate(lights):
        data = bpy.data.lights.new(f"L{i}", 'POINT')
        data.color = color
        data.energy = power
        data.shadow_soft_size = 0.2
        o = bpy.data.objects.new(f"L{i}", data)
        o.location = pos
        scene.collection.objects.link(o)
        made.append(o)
    for i, item in enumerate(texts):
        body, pos, size, mat = item[:4]
        curve = bpy.data.curves.new(f"T{i}", 'FONT')
        curve.body = body
        curve.font = font
        curve.size = size
        curve.align_x = 'CENTER'
        curve.align_y = 'CENTER'
        curve.materials.append(MATS[mat])
        o = bpy.data.objects.new(f"T{i}", curve)
        o.location = pos
        o.rotation_euler = (math.radians(90), 0, math.radians(item[4] if len(item) > 4 else 0))
        scene.collection.objects.link(o)
        made.append(o)

    tris = sum(len(p.vertices) - 2 for o in made[:2] for p in o.data.polygons)
    print(f"STYLE {key} tris={tris} lights={len(lights)}")
    shot(os.path.join(out_dir, key + "_eye.png"), (0.0, -9.35, 2.5), (0.0, 3.0, 1.55), 19, (1280, 720))
    shot(os.path.join(out_dir, key + "_top.png"), (0.0, -17.5, 22.0), (0.0, 0.2, 0.0), 36, (800, 720))
    for o in made:
        bpy.data.objects.remove(o)
print("DONE")
