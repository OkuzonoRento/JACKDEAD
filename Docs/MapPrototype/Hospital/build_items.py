"""病院のショップで売る装備のモデルとアイコンを作る。

実行（.blend は開かない・保存しない）:
  blender --factory-startup --disable-autoexec -b --python Docs/MapPrototype/Hospital/build_items.py -- Assets/Models/Equipment

出力: fbx/Equip_<id>.fbx（大きさは実寸 m）、icons/Icon_<id>.png（128×128・背景は透明）、equipment.json（材質の色と品物の値）。
Unity 側は Assets/Editor/EquipmentImporter が読み込む。スタンガンは、スクラップのモデルとアイコンを使う（ここでは作らない）。
"""
import bpy, sys, os, json, math
from mathutils import Vector, Quaternion

out = os.path.abspath(sys.argv[sys.argv.index("--") + 1])
for folder in ("fbx", "icons"):
    os.makedirs(os.path.join(out, folder), exist_ok=True)
scene = bpy.context.scene
for o in list(scene.objects):
    bpy.data.objects.remove(o)

# 名前: (色 sRGB, 光る強さ)
COLORS = {
    "EqWhite": ((0.86, 0.87, 0.84), 0.0), "EqRed": ((0.82, 0.08, 0.07), 0.0), "EqMetal": ((0.55, 0.58, 0.6), 0.0),
    "EqDark": ((0.09, 0.09, 0.1), 0.0), "EqCyan": ((0.08, 0.72, 0.8), 0.0), "EqYellow": ((0.96, 0.82, 0.12), 0.0),
    "EqGreen": ((0.2, 0.85, 0.45), 0.35), "EqWood": ((0.38, 0.2, 0.1), 0.0), "EqCream": ((0.78, 0.68, 0.46), 0.0),
    "EqAmber": ((1.0, 0.62, 0.1), 1.6), "EqGun": ((0.2, 0.21, 0.25), 0.0), "EqGold": ((0.95, 0.72, 0.2), 0.0),
    "EqGrip": ((0.45, 0.22, 0.1), 0.0),
}
materials = {}
for name, (color, glow) in COLORS.items():
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    bsdf = next(n for n in m.node_tree.nodes if n.type == 'BSDF_PRINCIPLED')
    linear = tuple(c ** 2.2 for c in color)
    bsdf.inputs['Base Color'].default_value = (*linear, 1)
    bsdf.inputs['Roughness'].default_value = 0.75
    if glow:
        bsdf.inputs['Emission Color'].default_value = (*linear, 1)
        bsdf.inputs['Emission Strength'].default_value = glow
    materials[name] = m


class Mesh:
    def __init__(self):
        self.verts, self.faces, self.mats = [], [], []

    def face(self, pts, mat):
        n = len(self.verts)
        self.verts += [Vector(p) for p in pts]
        self.faces.append(list(range(n, n + len(pts))))
        self.mats.append(mat)

    def box(self, center, size, mat):
        c, (hx, hy, hz) = Vector(center), (s / 2 for s in size)
        p = [c + Vector((x, y, z)) for x, y, z in ((-hx, -hy, -hz), (hx, -hy, -hz), (hx, hy, -hz), (-hx, hy, -hz),
                                                     (-hx, -hy, hz), (hx, -hy, hz), (hx, hy, hz), (-hx, hy, hz))]
        for f in ((0, 3, 2, 1), (4, 5, 6, 7), (0, 1, 5, 4), (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7)):
            self.face([p[i] for i in f], mat)

    def tube(self, a, b, radius, mat, n=10):
        """a から b への円柱（両端はふさぐ）"""
        a, b = Vector(a), Vector(b)
        d = (b - a).normalized()
        side = d.orthogonal().normalized()
        up = d.cross(side)
        ring = lambda p: [p + side * math.cos(2 * math.pi * i / n) * radius + up * math.sin(2 * math.pi * i / n) * radius for i in range(n)]
        low, high = ring(a), ring(b)
        for i in range(n):
            j = (i + 1) % n
            self.face([low[i], low[j], high[j], high[i]], mat)
        self.face(high, mat)
        self.face(low[::-1], mat)

    def make(self, name):
        me = bpy.data.meshes.new(name)
        me.from_pydata(self.verts, [], self.faces)
        used = list(dict.fromkeys(self.mats))
        for m in used:
            me.materials.append(materials[m])
        for poly, m in zip(me.polygons, self.mats):
            poly.material_index = used.index(m)
        me.update()
        return me


# 品物はどれも、床に置いた姿（下の面が z=0、正面は -Y）
def medkit(m):
    m.box((0, 0, 0.075), (0.36, 0.26, 0.15), "EqWhite")
    m.box((0, 0, 0.152), (0.2, 0.07, 0.008), "EqRed")
    m.box((0, 0, 0.153), (0.07, 0.2, 0.008), "EqRed")
    m.box((0, -0.133, 0.075), (0.12, 0.008, 0.04), "EqRed")
    m.box((0, -0.133, 0.075), (0.04, 0.008, 0.12), "EqRed")
    for s in (-0.07, 0.07):
        m.box((s, 0.145, 0.075), (0.03, 0.04, 0.03), "EqDark")
    m.box((0, 0.17, 0.075), (0.17, 0.02, 0.03), "EqDark")
    for s in (-0.185, 0.185):
        m.box((s, 0, 0.075), (0.012, 0.27, 0.16), "EqMetal")


def sedative(m):
    z = 0.055
    m.tube((-0.1, 0, z), (0.1, 0, z), 0.045, "EqWhite")
    m.tube((-0.085, 0, z), (0.035, 0, z), 0.049, "EqGreen")
    m.tube((0.1, 0, z), (0.125, 0, z), 0.026, "EqMetal")
    m.tube((0.125, 0, z), (0.215, 0, z), 0.006, "EqMetal", 6)
    m.tube((-0.16, 0, z), (-0.1, 0, z), 0.016, "EqMetal")
    m.tube((-0.18, 0, z), (-0.16, 0, z), 0.052, "EqDark")
    m.tube((-0.105, 0, z), (-0.09, 0, z), 0.056, "EqDark")


def energy_drink(m):
    m.tube((0, 0, 0.008), (0, 0, 0.19), 0.062, "EqCyan", 12)
    for z0, z1 in ((0.0, 0.012), (0.186, 0.2)):
        m.tube((0, 0, z0), (0, 0, z1), 0.056, "EqMetal", 12)
    m.tube((0, 0, 0.03), (0, 0, 0.055), 0.0635, "EqDark", 12)
    # 稲妻
    for dx, z, w in ((0.014, 0.155, 0.032), (0.0, 0.13, 0.03), (-0.002, 0.113, 0.055), (-0.012, 0.092, 0.03), (-0.02, 0.072, 0.02)):
        m.box((dx, -0.063, z), (w, 0.008, 0.024), "EqYellow")


def radio(m):
    m.box((0, 0, 0.11), (0.34, 0.12, 0.22), "EqWood")
    m.box((-0.075, -0.062, 0.1), (0.15, 0.008, 0.16), "EqDark")
    for k in range(5):
        m.box((-0.075, -0.068, 0.045 + k * 0.028), (0.13, 0.006, 0.008), "EqMetal")
    m.box((0.085, -0.062, 0.145), (0.13, 0.008, 0.06), "EqAmber")
    m.box((0.062, -0.067, 0.145), (0.006, 0.006, 0.05), "EqRed")
    for x in (0.05, 0.125):
        m.tube((x, -0.06, 0.06), (x, -0.085, 0.06), 0.026, "EqCream")
    for x in (-0.12, 0.12):
        m.box((x, 0, 0.235), (0.02, 0.03, 0.03), "EqDark")
    m.box((0, 0, 0.255), (0.27, 0.03, 0.016), "EqDark")
    m.tube((0.14, 0.03, 0.22), (0.25, 0.03, 0.46), 0.006, "EqMetal", 6)
    m.tube((0.25, 0.03, 0.46), (0.256, 0.03, 0.475), 0.012, "EqRed", 6)


# 単発のショットガン：銃口が前（-Y）。本体と、折れる銃身（蝶番が原点）を分けて作る。形は横（XZ）で描いて、厚み（Y）を付けてから向きを変える
HINGE = (0.075, 0.0, 0.012)  # 蝶番の位置（横向きで描くときの座標）
LIFT = 0.145                 # 下の端を床に合わせる高さ


def turned(p, origin=(0.0, 0.0, 0.0)):
    """横向き（+X が銃口、Y が厚み）の点を、品物の向き（-Y が銃口）へ。origin は部品の原点（横向きの座標）"""
    x, y, z = (p[i] - origin[i] for i in range(3))
    return Vector((y, -x, z))


class Side:
    """横向きの座標で形を足す"""
    def __init__(self, mesh, origin):
        self.mesh, self.origin = mesh, origin

    def face(self, pts, mat):
        self.mesh.face([turned(p, self.origin) for p in pts], mat)

    def slab(self, pts, y0, y1, mat):
        a = [(x, y0, z) for x, z in pts]
        b = [(x, y1, z) for x, z in pts]
        self.face(a, mat)
        self.face(b[::-1], mat)
        for i in range(len(pts)):
            j = (i + 1) % len(pts)
            self.face([a[i], b[i], b[j], a[j]], mat)

    def box(self, c, s, mat):
        self.slab([(c[0] - s[0] / 2, c[2] - s[2] / 2), (c[0] + s[0] / 2, c[2] - s[2] / 2),
                   (c[0] + s[0] / 2, c[2] + s[2] / 2), (c[0] - s[0] / 2, c[2] + s[2] / 2)], c[1] - s[1] / 2, c[1] + s[1] / 2, mat)

    def tube(self, a, b, radius, mat, n=12):
        self.mesh.tube(turned(a, self.origin), turned(b, self.origin), radius, mat, n)


def shotgun(m):
    s = Side(m, (0.0, 0.0, -LIFT))
    # 機関部と、うしろの撃鉄（1つ）
    s.slab([(-0.14, 0.0), (0.075, 0.0), (0.075, 0.082), (-0.1, 0.09), (-0.14, 0.06)], -0.03, 0.03, "EqMetal")
    s.slab([(-0.088, 0.082), (-0.07, 0.082), (-0.104, 0.124), (-0.12, 0.116)], -0.008, 0.008, "EqMetal")
    # 銃床
    s.slab([(-0.5, -0.13), (-0.4, -0.145), (-0.22, -0.045), (-0.13, 0.002), (-0.13, 0.065), (-0.22, 0.04), (-0.5, 0.015)], -0.027, 0.027, "EqGrip")
    s.slab([(-0.53, -0.132), (-0.5, -0.13), (-0.5, 0.015), (-0.53, 0.018)], -0.029, 0.029, "EqDark")
    # 用心がねと引き金
    for c, size in (((-0.045, 0, -0.053), (0.11, 0.012, 0.008)), ((0.01, 0, -0.026), (0.008, 0.012, 0.055)), ((-0.1, 0, -0.026), (0.008, 0.012, 0.055))):
        s.box(c, size, "EqGun")
    s.slab([(-0.049, -0.041), (-0.037, -0.041), (-0.041, 0.002), (-0.055, 0.002)], -0.004, 0.004, "EqMetal")


def shotgun_barrels(m):
    s = Side(m, HINGE)
    s.tube((0.077, 0, 0.058), (0.55, 0, 0.058), 0.025, "EqGun", 14)
    s.tube((0.55, 0, 0.058), (0.553, 0, 0.058), 0.016, "EqDark", 12)
    s.tube((0.0755, 0, 0.058), (0.077, 0, 0.058), 0.016, "EqGold", 12)  # 込めた弾の底（折ると見える）
    s.box((0.54, 0, 0.087), (0.012, 0.008, 0.012), "EqGold")
    for x in (0.2, 0.46):
        s.box((x, 0, 0.058), (0.022, 0.058, 0.056), "EqMetal")
    s.slab([(0.077, 0.0), (0.3, 0.016), (0.31, 0.042), (0.077, 0.042)], -0.027, 0.027, "EqGrip")


def ammo(m):
    """散弾1発（立てて置く）"""
    m.tube((0, 0, 0.0), (0, 0, 0.008), 0.031, "EqGold", 14)   # ふち
    m.tube((0, 0, 0.008), (0, 0, 0.036), 0.027, "EqGold", 14)
    m.tube((0, 0, 0.036), (0, 0, 0.112), 0.026, "EqRed", 14)
    m.tube((0, 0, 0.112), (0, 0, 0.12), 0.019, "EqRed", 14)

# 本体とは別に動かす部品: 品物の id -> (部品名, 原点（横向きの座標）, 作り方)
PARTS = {"Shotgun": [("Barrels", HINGE, shotgun_barrels)]}
# 弾の数の上限（銃は装填できる数、箱は入っている数）
CAPACITY = {"Shotgun": 1, "Ammo": 1}
ICON_ROLL = {"Shotgun": 38, "Ammo": 30}  # アイコンの中で傾ける角度（長い物は斜めにして、大きく写す）

ITEMS = [  # id, 名前, レベル1の値段, 重さ(kg), 種類(ItemKind), 効き目, アイコンを撮る向き
    ("Medkit", "回復キット", 300, 1.2, 1, 50, medkit, (0.55, -1.0, 1.0)),
    ("Sedative", "鎮静剤", 250, 0.2, 2, 40, sedative, (0.25, -1.0, 0.75)),
    ("EnergyDrink", "エナジードリンク", 120, 0.35, 3, 0.5, energy_drink, (0.35, -1.0, 0.45)),
    ("Radio", "ラジオ", 150, 1.5, 4, 0, radio, (0.5, -1.0, 0.6)),
    ("Shotgun", "ショットガン", 800, 3.0, 6, 0, shotgun, (1.0, -0.22, 0.3)),
    ("Ammo", "散弾", 60, 0.1, 7, 0, ammo, (0.35, -1.0, 0.45)),
]

scene.render.engine = 'BLENDER_EEVEE'
scene.render.film_transparent = True
scene.render.resolution_x = scene.render.resolution_y = 128
scene.view_settings.view_transform = 'Standard'
scene.world = scene.world or bpy.data.worlds.new("w")
scene.world.use_nodes = True
background = scene.world.node_tree.nodes.get('Background')
background.inputs['Color'].default_value = (0.45, 0.47, 0.5, 1)
camera_data = bpy.data.cameras.new("cam")
camera_data.type = 'ORTHO'
camera = bpy.data.objects.new("cam", camera_data)
scene.collection.objects.link(camera)
scene.camera = camera
sun_data = bpy.data.lights.new("sun", 'SUN')
sun_data.energy = 2.4
sun = bpy.data.objects.new("sun", sun_data)
sun.rotation_euler = (math.radians(40), math.radians(25), 0)
scene.collection.objects.link(sun)

result = []
for key, title, price, weight, kind, power, build, direction in ITEMS:
    mesh = Mesh()
    build(mesh)
    name = "Equip_" + key
    obj = bpy.data.objects.new(name, mesh.make(name))
    scene.collection.objects.link(obj)
    parts = []
    for part_name, origin, part_build in PARTS.get(key, []):
        part_mesh = Mesh()
        part_build(part_mesh)
        part = bpy.data.objects.new(part_name, part_mesh.make(part_name))
        scene.collection.objects.link(part)
        part.parent = obj
        part.location = turned(origin, (0.0, 0.0, -LIFT))
        parts.append(part)

    # アイコン：全体が入る大きさに合わせて撮る
    bpy.context.view_layer.update()
    corners = [o.matrix_world @ Vector(c) for o in [obj] + parts for c in o.bound_box]
    center = sum(corners, Vector()) / 8
    d = Vector(direction).normalized()
    camera.location = center + d * 3
    camera.rotation_euler = ((-d).to_track_quat('-Z', 'Y') @ Quaternion((0, 0, 1), math.radians(ICON_ROLL.get(key, 0)))).to_euler()
    bpy.context.view_layer.update()
    view = camera.matrix_world.inverted()
    seen = [view @ c for c in corners]
    camera_data.ortho_scale = max(max(p.x for p in seen) - min(p.x for p in seen),
                                  max(p.y for p in seen) - min(p.y for p in seen)) * 1.06
    scene.render.filepath = os.path.join(out, "icons", "Icon_" + key + ".png")
    bpy.ops.render.render(write_still=True)

    for o in scene.objects:
        o.select_set(False)
    obj.select_set(True)
    for part in parts:
        part.select_set(True)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.export_scene.fbx(filepath=os.path.join(out, "fbx", name + ".fbx"), use_selection=True, object_types={'MESH'},
                             axis_forward='-Z', axis_up='Y', apply_scale_options='FBX_SCALE_ALL', bake_space_transform=True)
    result.append({"id": key, "displayName": title, "price": price, "weight": weight, "kind": kind, "power": power,
                   "capacity": CAPACITY.get(key, 0)})
    for part in parts:
        bpy.data.objects.remove(part)
    bpy.data.objects.remove(obj)
    print("ITEM", key)

with open(os.path.join(out, "equipment.json"), "w", encoding="utf-8") as file:
    json.dump({"items": result, "materials": [{"name": n, "r": c[0], "g": c[1], "b": c[2], "glow": g} for n, (c, g) in COLORS.items()]},
              file, ensure_ascii=False, indent=1)
print("DONE")
