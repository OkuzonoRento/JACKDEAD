"""病院の作り替えの案（検査台1つ・手術の演出・自販機のショップ）を、確認用の画像にする。ゲームには使わない。

実行:
  blender --factory-startup --disable-autoexec -b --python Docs/MapPrototype/Hospital/mock_scan_shop.py
          -- <出力フォルダ> <未使用> <Chips_v2/scripts の場所> <モニターの画像> <文字のフォント>

部屋と部品は build_hospital.py（案C の地下の闇手術室）の前半を使う。
"""
import os, sys

_dir = os.path.dirname(os.path.abspath(__file__))
_source = open(os.path.join(_dir, "build_hospital.py"), encoding="utf-8").read()
_head = _source.split("STYLES = (")[0]
exec(compile(_head, os.path.join(_dir, "build_hospital.py"), "exec"), globals())


def beam_material(name, color, alpha, strength=2.0):
    """向こうが透けて見える光"""
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    nodes, links = m.node_tree.nodes, m.node_tree.links
    nodes.clear()
    output = nodes.new('ShaderNodeOutputMaterial')
    mix = nodes.new('ShaderNodeMixShader')
    clear = nodes.new('ShaderNodeBsdfTransparent')
    emit = nodes.new('ShaderNodeEmission')
    emit.inputs['Color'].default_value = (*color, 1)
    emit.inputs['Strength'].default_value = strength
    mix.inputs['Fac'].default_value = alpha
    links.new(clear.outputs['BSDF'], mix.inputs[1])
    links.new(emit.outputs['Emission'], mix.inputs[2])
    links.new(mix.outputs['Shader'], output.inputs['Surface'])
    m.surface_render_method = 'BLENDED'
    MATS[name] = m
    MAT_ORDER.append(name)
    return m


SEE_THROUGH = []
for n_, c_, a_, s_ in (("Beam", (0.15, 1.0, 0.45), 0.16, 1.6), ("Holo", (0.15, 1.0, 0.5), 0.5, 2.0), ("Flash", (1.0, 0.95, 0.8), 0.35, 3.0)):
    beam_material(n_, c_, a_, s_)
    SEE_THROUGH.append(n_)
glow_material("Ring", (0.2, 1.0, 0.5), 6.0)
glow_material("Spark", (1.0, 0.75, 0.2), 9.0)
glow_material("Amber", (1.0, 0.7, 0.15), 3.0)
glow_material("Window", (0.55, 0.85, 0.9), 0.32)
glow_material("Button", (1.0, 0.08, 0.05), 2.5)
glow_material("White", (0.9, 0.95, 0.92), 0.9)


def poly(mesh, pts, mat):
    """色見本の名前なら家具用テクスチャを、それ以外は、その材質を貼る"""
    if mat in textures.PALETTE:
        mesh.skin(pts, mat)
    else:
        mesh.face(pts, [(0.5, 0.5)] * len(pts), mat)


def cylinder(mesh, x, y, z0, z1, r, mat, n=16, cap=True):
    low = [(x + r * math.cos(2 * math.pi * i / n), y + r * math.sin(2 * math.pi * i / n), z0) for i in range(n)]
    high = [(p[0], p[1], z1) for p in low]
    for i in range(n):
        j = (i + 1) % n
        poly(mesh, [low[i], low[j], high[j], high[i]], mat)
    if cap:
        poly(mesh, high, mat)


def ring(mesh, x, y, z, r0, r1, mat="Ring", n=28, thick=0.05):
    for i in range(n):
        a, b = 2 * math.pi * i / n, 2 * math.pi * (i + 1) / n
        pts = [(x + r0 * math.cos(a), y + r0 * math.sin(a), z), (x + r1 * math.cos(a), y + r1 * math.sin(a), z),
               (x + r1 * math.cos(b), y + r1 * math.sin(b), z), (x + r0 * math.cos(b), y + r0 * math.sin(b), z)]
        poly(mesh, pts, mat)
        poly(mesh, pts[::-1], mat)
        side = [(x + r1 * math.cos(a), y + r1 * math.sin(a), z - thick), (x + r1 * math.cos(b), y + r1 * math.sin(b), z - thick),
                (x + r1 * math.cos(b), y + r1 * math.sin(b), z), (x + r1 * math.cos(a), y + r1 * math.sin(a), z)]
        poly(mesh, side, mat)

# 立っている人の形（左右の位置, 高さ, 幅, 厚み, 丈, 色, 名前）
BODY = [(-0.2, 0.45, 0.28, 0.3, 0.9, "BlueCloth", "rleg"), (0.2, 0.45, 0.28, 0.3, 0.9, "BlueCloth", "lleg"),
        (0.0, 1.3, 0.78, 0.42, 0.8, "Rust", "torso"), (-0.52, 1.32, 0.2, 0.26, 0.76, "Rust", "rarm"),
        (0.52, 1.32, 0.2, 0.26, 0.76, "Rust", "larm"), (0.0, 1.98, 0.5, 0.46, 0.52, "PaleCloth", "head")]


def person(r, x, y, z, lying=False, missing=(), ghost=(), ghost_to=1.0):
    """missing の部位は描かない。ghost の部位は緑の光で描く（下から ghost_to の割合まで）"""
    for dx, dz, w, d, h, color, name in BODY:
        if name in missing:
            continue
        is_ghost = name in ghost
        low, high = dz - h / 2, dz + h / 2
        if is_ghost:
            high = low + h * ghost_to
        mid, size = (low + high) / 2, high - low
        center = (x + dx, y - 1.2 + mid, z + d / 2) if lying else (x + dx, y, z + mid)
        dims = (w, size, d) if lying else (w, d, size)
        if is_ghost:
            r.deco.box_flat(center, dims, "Holo")
        else:
            r.deco.box(center, dims, color)
        if name == "head" and not is_ghost:
            for s in (-0.12, 0.12):
                eye = (x + s, y - 1.2 + dz + 0.04, z + d + 0.01) if lying else (x + s, y - d / 2 - 0.01, z + dz + 0.04)
                r.deco.box_flat(eye, (0.09, 0.02, 0.07) if not lying else (0.09, 0.07, 0.02), "Spark")


def box_flat(self, center, size, mat):
    hx, hy, hz = (s / 2 for s in size)
    p = [Vector((x, y, z)) + Vector(center) for x, y, z in ((-hx, -hy, -hz), (hx, -hy, -hz), (hx, hy, -hz), (-hx, hy, -hz),
                                                              (-hx, -hy, hz), (hx, -hy, hz), (hx, hy, hz), (-hx, hy, hz))]
    for f in BOX_FACES:
        self.face([p[i] for i in f], [(0.5, 0.5)] * 4, mat)


Mesh.box_flat = box_flat


def arm_segment(r, a, b, thick, mat):
    a, b = Vector(a), Vector(b)
    d = b - a
    side = d.cross(Vector((0, 1, 0)))
    if side.length < 1e-3:
        side = Vector((1, 0, 0))
    side.normalize()
    up = d.cross(side).normalized()
    side *= thick / 2
    up *= thick / 2
    p = [a - side - up, a + side - up, a + side + up, a - side + up, b - side - up, b + side - up, b + side + up, b - side + up]
    for f in ((0, 1, 5, 4), (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7), (4, 5, 6, 7), (0, 3, 2, 1)):
        r.deco.skin([p[i] for i in f], mat)


def sparks(r, center, n, spread, seed=3):
    rng_ = random.Random(seed)
    for _ in range(n):
        p = (center[0] + rng_.gauss(0, spread), center[1] + rng_.gauss(0, spread), center[2] + rng_.gauss(0, spread * 0.7))
        r.deco.box_flat(p, (rng_.uniform(0.03, 0.09), 0.025, 0.025), "Spark")


def den_shell():
    """案C の部屋（手術台の無い、がらんどう）"""
    r = type("Den", (Ward,), {"ceil_mat": "DenCeiling", "frame_mat": "Rust"})("H", floor="DenFloor", wall="DenWall", seed=23)
    for z, t, m, off in ((4.9, 0.26, "Rust", 9.55), (4.4, 0.16, "Metal", 9.5), (3.95, 0.1, "OldGold", 9.62)):
        pipe(r, (-off, off), (off, off), z, t, m)
        pipe(r, (-off, -off), (-off, off), z, t, m)
        pipe(r, (off, -off), (off, off), z, t, m)
    for x, y in ((-9.4, -6.8), (9.4, -6.8), (-9.4, 6.4), (9.4, 6.4)):
        r.deco.box((x, y, 3.2), (0.3, 0.3, 0.5), "RedCloth")
        disc(r.deco, x, y, 2.93, 0.2, "RedGlow")
        lights.append(((x * 0.93, y, 2.9), (1.0, 0.1, 0.04), 75))
    for x, y in ((-5.0, -5.0), (4.0, -6.0), (-6.0, 4.0), (5.0, 3.0)):
        r.deco.box((x, y, 5.1), (0.05, 0.05, 1.8), "BlackLacquer")
        r.deco.prism((x, y, 4.15), 0.34, 0.26, "Rust", n=6, r_top=0.1)
        disc(r.deco, x, y, 4.0, 0.2, "LampGlow")
        lights.append(((x, y, 3.8), (1.0, 0.72, 0.42), 105))
    cabinet_row(r, 9.35, [-7.8, -5.4], "Rust", "shelf")
    r.crates(-8.4, -2.0, 12)
    r.drag(-2.0, -2.0, 62, 6)
    r.decay(3, 0, 1)
    return r


CX, CY = 0.0, 2.0   # 検査台の位置


def station_stand(r, scan=None):
    """立って乗る丸い検査台（アモングアスの医務室ふう）。scan は光の輪の高さ"""
    cylinder(r.deco, CX, CY, 0.0, 0.14, 1.55, "Metal")
    cylinder(r.deco, CX, CY, 0.14, 0.24, 1.2, "BlackLacquer")
    ring(r.deco, CX, CY, 0.25, 1.02, 1.14)
    cylinder(r.deco, CX, CY, 4.35, 4.7, 1.35, "Metal")
    ring(r.deco, CX, CY, 4.33, 0.95, 1.12, "Ring" if scan is not None else "Metal")
    r.deco.box((CX, CY + 1.45, 2.4), (0.3, 0.22, 4.4), "Rust")
    r.deco.box((CX, CY, 5.35), (0.3, 0.3, 1.3), "BlackLacquer")
    lights.append(((CX, CY - 1.4, 3.6), (0.75, 0.9, 0.85), 130))
    if scan is not None:
        for k, z in enumerate((scan, scan - 0.22, scan + 0.22)):
            ring(r.deco, CX, CY, max(0.3, z), 0.9, 0.98 if k == 0 else 0.94, thick=0.05 if k == 0 else 0.02)
        cylinder(r.deco, CX, CY, 0.26, max(0.35, scan), 0.94, "Beam", cap=False)
        lights.append(((CX, CY - 0.9, scan), (0.15, 1.0, 0.45), 70))


def station_lie(r, scan=None):
    """寝て乗る手術台と、体の上を通るアーチ。scan はアーチの位置（-1.3〜1.3）"""
    operating_table(r, CX, CY, "Rust", "Metal", "BlackLacquer", stain=False)
    pos = scan if scan is not None else 1.75
    n = 14
    pts = [(CX + 1.15 * math.cos(math.pi * i / n), CY + pos, 1.0 + 1.35 * math.sin(math.pi * i / n)) for i in range(n + 1)]
    for a, b in zip(pts, pts[1:]):
        arm_segment(r, a, b, 0.24, "Metal")
        if scan is not None:
            inner = [(CX + (p[0] - CX) * 0.88, p[1] - 0.02, 1.0 + (p[2] - 1.0) * 0.88) for p in (a, b)]
            arm_segment_glow(r, inner[0], inner[1], 0.07)
    for s in (-1.15, 1.15):
        r.deco.box((CX + s, CY + pos, 0.55), (0.22, 0.3, 0.95), "Rust")
        r.deco.box((CX + s, CY, 0.05), (0.14, 3.2, 0.1), "Metal")
    if scan is not None:
        quad = [(CX - 0.95, CY + pos, 1.08), (CX + 0.95, CY + pos, 1.08), (CX + 0.95, CY + pos, 2.05), (CX - 0.95, CY + pos, 2.05)]
        r.deco.face(quad, [(0.5, 0.5)] * 4, "Beam")
        r.deco.face(quad[::-1], [(0.5, 0.5)] * 4, "Beam")
        lights.append(((CX, CY + pos - 0.3, 1.7), (0.15, 1.0, 0.45), 55))
    surgical_lamp(r, CX, CY, "BlackLacquer", "LampGlow", (1.0, 0.85, 0.62), 150)


def arm_segment_glow(r, a, b, thick):
    a, b = Vector(a), Vector(b)
    r.deco.box_flat((a + b) / 2, (abs(b.x - a.x) + thick, thick, abs(b.z - a.z) + thick), "Ring")


def side_monitor(r):
    monitor(r, CX + 2.75, CY + 0.5)


def robot_arms(r, target, reach):
    """天井から降りてくる手術の腕。reach は 0（上で待つ）〜1（体に届く）"""
    t = Vector(target)
    for k, (sx, sy) in enumerate(((-1.7, 0.5), (1.6, -0.2), (-0.3, 1.2))):
        base = Vector((CX + sx, CY + sy, 5.8))
        rest = Vector((CX + sx * 1.05, CY + sy, 3.7))
        tip = rest.lerp(t + Vector((sx * 0.12, sy * 0.12, 0.1)), reach)
        elbow = (base + tip) / 2 + Vector((sx * 0.55, sy * 0.3, 0.35))
        arm_segment(r, base, elbow, 0.2, "Metal")
        arm_segment(r, elbow, tip, 0.13, "Rust")
        r.deco.lump((elbow.x, elbow.y, elbow.z), 0.16, 0.16, 0.16, "OldGold")
        arm_segment(r, tip, tip + (t - tip).normalized() * 0.32, 0.04, "PaleCloth")


ITEMS = [("回復キット", 300), ("鎮静剤", 250), ("エナドリ", 120), ("懐中電灯", 200), ("おとり人形", 150), ("スタンガン", 450)]


def goods(r, name, x, y, z):
    """自販機の窓の中の品物（簡単な形）"""
    if name == "回復キット":
        r.deco.box((x, y, z), (0.2, 0.6, 0.42), "PaleCloth")
        r.deco.box_flat((x - 0.11, y, z), (0.02, 0.3, 0.09), "Button")
        r.deco.box_flat((x - 0.11, y, z), (0.02, 0.09, 0.3), "Button")
    elif name == "鎮静剤":
        arm_segment(r, (x, y - 0.28, z - 0.18), (x, y + 0.2, z + 0.16), 0.13, "PaleCloth")
        arm_segment(r, (x, y + 0.2, z + 0.16), (x, y + 0.34, z + 0.26), 0.03, "Metal")
        arm_segment(r, (x, y - 0.36, z - 0.24), (x, y - 0.28, z - 0.18), 0.2, "BlueCloth")
    elif name == "エナドリ":
        for s in (-0.17, 0.17):
            r.deco.prism((x, y + s, z), 0.12, 0.5, "NeonCyan", n=6)
    elif name == "懐中電灯":
        arm_segment(r, (x, y - 0.3, z - 0.1), (x, y + 0.14, z + 0.05), 0.16, "OldGold")
        arm_segment(r, (x, y + 0.14, z + 0.05), (x, y + 0.32, z + 0.11), 0.27, "Metal")
    elif name == "おとり人形":
        r.deco.box((x, y, z - 0.1), (0.24, 0.34, 0.3), "Cardboard")
        r.deco.box((x, y, z + 0.18), (0.26, 0.28, 0.24), "Cardboard")
        for s in (-0.13, 0.13):
            r.deco.box((x, y + s, z + 0.34), (0.1, 0.1, 0.1), "Cardboard")
    else:
        r.deco.box((x, y, z + 0.04), (0.18, 0.46, 0.2), "BlackLacquer")
        r.deco.box((x, y + 0.12, z - 0.18), (0.14, 0.14, 0.26), "BlackLacquer")
        for s in (-0.12, 0.12):
            r.deco.box_flat((x, y - 0.28, z + 0.04 + s * 0.5), (0.05, 0.1, 0.03), "Spark")


def vending_machine(r, y, name, price, x=8.75):
    r.solid.box((x, y, 1.45), (1.1, 1.75, 2.9), "Rust")
    r.deco.box((x - 0.03, y, 3.0), (1.04, 1.55, 0.22), "Metal")
    face = x - 0.57
    r.deco.box_flat((face, y, 1.78), (0.03, 1.36, 1.18), "Window")
    for dy in (-0.72, 0.72):
        r.deco.box((face - 0.05, y + dy, 1.78), (0.1, 0.1, 1.34), "OldGold")
    for dz in (1.13, 2.43):
        r.deco.box((face - 0.05, y, dz), (0.1, 1.54, 0.1), "OldGold")
    r.deco.box((face - 0.01, y, 2.74), (0.05, 1.42, 0.42), "BlackLacquer")
    goods(r, name, face - 0.2, y, 1.68)
    r.deco.box((face - 0.22, y, 1.28), (0.3, 0.8, 0.07), "Metal")
    r.deco.box((face - 0.02, y + 0.38, 0.62), (0.06, 0.55, 0.38), "BlackLacquer")
    r.deco.box_flat((face - 0.06, y - 0.42, 0.78), (0.06, 0.26, 0.26), "Button")
    texts.append((name, (face - 0.06, y, 2.84), 0.24, "Amber", -90))
    texts.append((f"${price:,}", (face - 0.06, y, 2.62), 0.24, "SignGreen", -90))
    lights.append(((x - 1.1, y, 1.9), (0.6, 0.85, 0.9), 22))


def shop(r):
    for i, (name, price) in enumerate(ITEMS):
        vending_machine(r, 6.2 - i * 2.05, name, price)
    texts.append(("SHOP", (9.0, 1.05, 3.62), 0.8, "Button", -90))
    lights.append(((7.6, 1.0, 4.4), (1.0, 0.25, 0.15), 40))


# ───────────────────────── 描画 ─────────────────────────

scene.render.engine = 'BLENDER_EEVEE'
scene.view_settings.view_transform = 'Standard'
scene.world = scene.world or bpy.data.worlds.new("w")
scene.world.use_nodes = True
background = scene.world.node_tree.nodes.get('Background')
background.inputs['Color'].default_value = (0.004, 0.004, 0.006, 1)
cam = bpy.data.cameras.new("cam")
cam_obj = bpy.data.objects.new("cam", cam)
scene.collection.objects.link(cam_obj)
scene.camera = cam_obj
font = bpy.data.fonts.load(font_path)


def render(name, build, eye, target, lens, res=(720, 540)):
    lights.clear()
    texts.clear()
    monitors.clear()
    room = den_shell()
    build(room)
    for key, m in MATS.items():
        m.use_backface_culling = key not in SEE_THROUGH
    made = []
    for part, label in ((room.solid, name), (room.deco, name + "_Deco")):
        o = bpy.data.objects.new(label, part.make(label))
        scene.collection.objects.link(o)
        made.append(o)
    for i, (pos, color, power) in enumerate(lights):
        data = bpy.data.lights.new(f"L{i}", 'POINT')
        data.color, data.energy, data.shadow_soft_size = color, power, 0.2
        o = bpy.data.objects.new(f"L{i}", data)
        o.location = pos
        scene.collection.objects.link(o)
        made.append(o)
    for i, item in enumerate(texts):
        body, pos, size, mat = item[:4]
        curve = bpy.data.curves.new(f"T{i}", 'FONT')
        curve.body, curve.font, curve.size = body, font, size
        curve.align_x, curve.align_y = 'CENTER', 'CENTER'
        curve.materials.append(MATS[mat])
        o = bpy.data.objects.new(f"T{i}", curve)
        o.location = pos
        o.rotation_euler = (math.radians(90), 0, math.radians(item[4] if len(item) > 4 else 0))
        scene.collection.objects.link(o)
        made.append(o)
    cam.lens = lens
    cam_obj.location = eye
    cam_obj.rotation_euler = (Vector(target) - Vector(eye)).to_track_quat('-Z', 'Y').to_euler()
    scene.render.resolution_x, scene.render.resolution_y = res
    scene.render.filepath = os.path.join(out_dir, name + ".png")
    bpy.ops.render.render(write_still=True)
    for o in made:
        bpy.data.objects.remove(o)
    print("SHOT", name)


STAND_EYE, STAND_AIM = (-2.6, -3.6, 2.7), (0.6, 2.2, 1.6)
LIE_EYE, LIE_AIM = (-3.4, -2.4, 3.5), (0.45, 2.1, 1.25)
LOST = ("rarm",)


def layout(r):
    station_stand(r, None)
    side_monitor(r)
    shop(r)


render("layout", layout, (-1.0, -9.35, 2.9), (1.6, 3.0, 1.5), 19, (1280, 720))

for name, scan in (("A1", None), ("A2", 0.8), ("A3", 1.95)):
    def build(r, scan=scan):
        station_stand(r, scan)
        side_monitor(r)
        person(r, CX, CY, 0.26, missing=LOST)
    render(name, build, STAND_EYE, STAND_AIM, 30)

for name, scan in (("B1", None), ("B2", -0.75), ("B3", 0.45)):
    def build(r, scan=scan):
        station_lie(r, scan)
        side_monitor(r)
        person(r, CX, CY, 1.12, lying=True, missing=LOST)
    render(name, build, LIE_EYE, LIE_AIM, 30)

# 手術の演出 1：腕が降りてくる（立つ台の上で）
for name, reach, done in (("R11", 0.35, False), ("R12", 1.0, False), ("R13", 0.12, True)):
    def build(r, reach=reach, done=done):
        station_stand(r, None)
        side_monitor(r)
        person(r, CX, CY, 0.26, missing=() if done else LOST)
        shoulder = (CX - 0.52, CY - 0.1, 0.26 + 1.55)
        robot_arms(r, shoulder, reach)
        if reach >= 0.9:
            sparks(r, (shoulder[0], shoulder[1] - 0.25, shoulder[2]), 46, 0.22)
            r.deco.box((CX - 0.7, CY - 0.5, 0.262), (0.5, 0.4, 0.004), "RedCloth", rz=30)
            lights.append(((shoulder[0] - 0.2, shoulder[1] - 0.6, shoulder[2]), (1.0, 0.65, 0.2), 90))
    render(name, build, STAND_EYE, STAND_AIM, 34)

# 手術の演出 2：緑の光が、下から部位を組み立てる
for name, amount in (("R21", 0.3), ("R22", 0.8), ("R23", None)):
    def build(r, amount=amount):
        station_stand(r, None if amount is None else 0.95 + 0.76 * amount)
        side_monitor(r)
        if amount is None:
            person(r, CX, CY, 0.26)
        else:
            person(r, CX, CY, 0.26, ghost=LOST, ghost_to=amount)
            sparks_green = random.Random(int(amount * 100))
            for _ in range(60):
                r.deco.box_flat((CX - 0.52 + sparks_green.gauss(0, 0.3), CY + sparks_green.gauss(0, 0.2),
                                 1.2 + sparks_green.uniform(0, 1.0)), (0.035, 0.035, 0.035), "Ring")
    render(name, build, STAND_EYE, STAND_AIM, 34)

# 手術の演出 3：自分の目線（寝ていて、手術灯を見上げる）。まぶたは、あとで重ねる
for name, reach in (("R31", 0.15), ("R32", 0.8), ("R33", 0.0)):
    def build(r, reach=reach):
        operating_table(r, CX, CY, "Rust", "Metal", "BlackLacquer", stain=False)
        surgical_lamp(r, CX, CY + 0.1, "BlackLacquer", "LampGlow", (1.0, 0.85, 0.62), 190)
        if reach > 0:
            robot_arms(r, (CX - 0.3, CY - 0.25, 2.0), reach)
        if reach > 0.5:
            sparks(r, (CX - 0.3, CY - 0.25, 2.15), 30, 0.18, 9)
    render(name, build, (CX, CY - 0.85, 1.35), (CX - 0.05, CY + 0.2, 3.7), 17)

render("shop", lambda r: shop(r), (2.4, -1.6, 2.35), (8.8, 1.3, 1.75), 24, (1280, 720))
print("DONE")
