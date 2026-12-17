"""NuansaKits ⇄ Blender helpers for Roblox character animation.

Usage inside Blender (Python console, or bpy through the Blender MCP):

    import sys; sys.path.append(r"<workspace>/.nuansakits/blender")
    import nk_roblox as nk
    arm = nk.build_rig(r"<workspace>/.nuansakits/rigs/r15.json")   # armature + proxy body
    # ... animate the bones in Pose Mode (quaternion rotation) ...
    nk.export_animation(arm, r"<workspace>/animations/wave.rbxanim.json", name="Wave", loop=True)

How it lines up with Roblox
- One bone per Roblox body part. Each bone's rest frame is the joint frame (Part0.CFrame * C0),
  converted from Roblox axes to Blender axes, so a bone's local pose (matrix_basis) is exactly the
  joint's Motor6D.Transform. No retargeting maths when exporting.
- Roblox → Blender axes: (x, y, z) → (-x, z, y). The character faces -Y in Blender, up is +Z.
- 1 Blender unit = 1 stud.
"""

import json
import math

import bpy
from mathutils import Matrix, Quaternion

# Roblox world axes → Blender world axes (a proper rotation, det = +1).
R2B = Matrix(((-1, 0, 0, 0), (0, 0, 1, 0), (0, 1, 0, 0), (0, 0, 0, 1)))
B2R = R2B.inverted()


def cframe(c):
    """Roblox CFrame:GetComponents() list → 4x4 Matrix (Roblox axes)."""
    x, y, z, r00, r01, r02, r10, r11, r12, r20, r21, r22 = c
    return Matrix(((r00, r01, r02, x), (r10, r11, r12, y), (r20, r21, r22, z), (0, 0, 0, 1)))


def _ortho(m):
    loc = m.to_translation()
    rot = m.to_3x3().normalized().to_4x4()
    rot.translation = loc
    return rot


def load_rig(path):
    with open(path, "r", encoding="utf-8") as f:
        return json.load(f)


def rest_frames(rig):
    """World (Roblox axes) rest CFrames of every part and every joint, with Transform = identity."""
    parts = {p["name"]: p for p in rig["parts"]}
    root = rig.get("root", "HumanoidRootPart")
    world = {root: Matrix.Identity(4)}
    joint_world = {}
    pending = list(rig["joints"])
    while pending:
        progressed = False
        for j in list(pending):
            if j["part0"] in world:
                jw = world[j["part0"]] @ cframe(j["c0"])
                joint_world[j["part1"]] = jw
                world[j["part1"]] = jw @ cframe(j["c1"]).inverted()
                pending.remove(j)
                progressed = True
        if not progressed:
            break  # disconnected parts are skipped
    return parts, world, joint_world


def build_rig(path, name=None, with_body=True):
    """Create an armature matching the rig JSON. Returns the armature object."""
    rig = load_rig(path)
    parts, world, joint_world = rest_frames(rig)
    root = rig.get("root", "HumanoidRootPart")
    name = name or f"NK_{rig['name']}"

    data = bpy.data.armatures.new(name)
    arm = bpy.data.objects.new(name, data)
    bpy.context.scene.collection.objects.link(arm)
    bpy.context.view_layer.objects.active = arm
    arm.select_set(True)
    bpy.ops.object.mode_set(mode="EDIT")

    bones = {}
    rb = data.edit_bones.new(root)
    rb.head = (0, 0, 0)
    rb.tail = (0, 0, 0.5)
    bones[root] = rb
    parent_of = {j["part1"]: j["part0"] for j in rig["joints"]}
    for part, jw in joint_world.items():
        b = data.edit_bones.new(part)
        b.length = 0.35
        b.matrix = _ortho(R2B @ jw)
        bones[part] = b
    for part, b in bones.items():
        p = parent_of.get(part)
        if p in bones:
            b.parent = bones[p]
            b.use_connect = False
    bpy.ops.object.mode_set(mode="POSE")
    for pb in arm.pose.bones:
        pb.rotation_mode = "QUATERNION"
    data["nk_rig"] = rig["name"]

    if with_body:
        _proxy_body(arm, rig, parts, world, root)
    bpy.ops.object.mode_set(mode="OBJECT")
    return arm


def _proxy_body(arm, rig, parts, world, root):
    """Box per part, parented to its bone, so the animator sees the real proportions."""
    for pname, p in parts.items():
        if pname == root or p.get("transparency", 0) >= 1 or pname not in world:
            continue
        sx, sy, sz = p["size"]
        bpy.ops.mesh.primitive_cube_add(size=1)
        ob = bpy.context.active_object
        ob.name = f"{rig['name']}_{pname}"
        # The object's local axes are the part's own Roblox axes, so size maps 1:1.
        r, g, b = p.get("color", (0.8, 0.8, 0.8))
        mat = bpy.data.materials.new(ob.name)
        mat.diffuse_color = (r, g, b, 1)
        ob.data.materials.append(mat)
        ob.parent = arm
        ob.parent_type = "BONE"
        ob.parent_bone = pname
        ob.matrix_world = _ortho(R2B @ world[pname]) @ Matrix.Diagonal((sx, sy, sz, 1))


def _fcurves(action):
    """F-curves of an action on Blender 4.x (action.fcurves) and 4.4+/5.x layered actions."""
    if hasattr(action, "fcurves"):
        return list(action.fcurves)
    out = []
    for layer in getattr(action, "layers", []):
        for strip in layer.strips:
            for bag in getattr(strip, "channelbags", []):
                out.extend(bag.fcurves)
    return out


def _keyframe_times(arm, action):
    frames = set()
    for fc in _fcurves(action):
        for kp in fc.keyframe_points:
            frames.add(round(kp.co.x))
    return sorted(frames)


def export_animation(arm, out_path, name=None, loop=True, priority="Action", every=None, easing="Cubic"):
    """Write the armature's action as NuansaKits .rbxanim.json (Roblox joint space).

    every: sample every N frames instead of only at keyframes (use for baked/complex motion).
    """
    scene = bpy.context.scene
    action = arm.animation_data.action if arm.animation_data else None
    if action is None:
        raise RuntimeError("Armature has no action to export")
    fps = scene.render.fps / scene.render.fps_base
    if every:
        start, end = (int(v) for v in action.frame_range)
        frames = list(range(start, end + 1, every))
        if frames[-1] != end:
            frames.append(end)
    else:
        frames = _keyframe_times(arm, action)
    start = frames[0]
    root = next((b.name for b in arm.data.bones if b.parent is None), "HumanoidRootPart")

    keyframes = []
    for f in frames:
        scene.frame_set(f)
        poses = {}
        for pb in arm.pose.bones:
            if pb.name == root:
                continue
            m = pb.matrix_basis
            q = m.to_quaternion()
            t = m.to_translation()
            entry = {"q": [round(q.x, 5), round(q.y, 5), round(q.z, 5), round(q.w, 5)]}
            if t.length > 1e-4:
                entry["p"] = [round(t.x, 4), round(t.y, 4), round(t.z, 4)]
            if easing != "Cubic":
                entry["easing"] = easing
            poses[pb.name] = entry
        keyframes.append({"time": round((f - start) / fps, 4), "poses": poses})

    doc = {
        "format": "nuansakits.rbxanim/1",
        "name": name or action.name,
        "rig": arm.data.get("nk_rig", "R15"),
        "loop": bool(loop),
        "priority": priority,
        "length": keyframes[-1]["time"],
        "keyframes": keyframes,
    }
    with open(out_path, "w", encoding="utf-8") as fh:
        json.dump(doc, fh, indent=1)
    return doc


# ── avatars exported from Studio (rig + real geometry) ──────────────────────


def _material(name, rgb, texture_file=None):
    mat = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    r, g, b = rgb
    mat.diffuse_color = (r, g, b, 1)
    mat.use_nodes = True
    nt = mat.node_tree
    bsdf = nt.nodes.get("Principled BSDF")
    if bsdf:
        bsdf.inputs["Base Color"].default_value = (r, g, b, 1)
        bsdf.inputs["Roughness"].default_value = 0.6
        if texture_file:
            try:
                img = bpy.data.images.load(texture_file, check_existing=True)
                tex = nt.nodes.new("ShaderNodeTexImage")
                tex.image = img
                nt.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
                nt.links.new(tex.outputs["Alpha"], bsdf.inputs["Alpha"])
            except RuntimeError:
                pass
    return mat


def _mesh_from_data(name, verts, idx, uvs, flip_v=True):
    me = bpy.data.meshes.new(name)
    vs = [(verts[i], verts[i + 1], verts[i + 2]) for i in range(0, len(verts), 3)]
    fs = [(idx[i], idx[i + 1], idx[i + 2]) for i in range(0, len(idx), 3)]
    me.from_pydata(vs, [], fs)
    if uvs:
        layer = me.uv_layers.new(name="UVMap")
        for poly in me.polygons:
            for li in poly.loop_indices:
                vi = me.loops[li].vertex_index
                v = uvs[vi * 2 + 1]
                layer.data[li].uv = (uvs[vi * 2], 1 - v if flip_v else v)  # EditableMesh V is top-down; OBJ is not
    me.validate()
    me.update()
    return me


def _cylinder_y(name, radius, height, segments=24):
    """Classic R6 head stand-in: a cylinder along the part's Y axis."""
    vs, fs = [], []
    for ring_y in (-height / 2, height / 2):
        for i in range(segments):
            a = 2 * math.pi * i / segments
            vs.append((radius * math.cos(a), ring_y, radius * math.sin(a)))
    for i in range(segments):
        j = (i + 1) % segments
        fs.append((i, j, segments + j, segments + i))
    fs.append(tuple(reversed(range(segments))))
    fs.append(tuple(range(segments, 2 * segments)))
    me = bpy.data.meshes.new(name)
    me.from_pydata(vs, [], fs)
    me.update()
    return me


def _box(name, sx, sy, sz):
    hx, hy, hz = sx / 2, sy / 2, sz / 2
    vs = [(x, y, z) for x in (-hx, hx) for y in (-hy, hy) for z in (-hz, hz)]
    fs = [(0, 1, 3, 2), (4, 6, 7, 5), (0, 4, 5, 1), (2, 3, 7, 6), (0, 2, 6, 4), (1, 5, 7, 3)]
    me = bpy.data.meshes.new(name)
    me.from_pydata(vs, [], fs)
    me.update()
    return me


def build_avatar(path, name=None):
    """Armature from the rig plus one rigid mesh per Roblox part, parented to its bone.

    Real geometry where the export has it; same-size stand-ins where Studio refused the mesh.
    """
    rig = load_rig(path)
    parts, world, _ = rest_frames(rig)
    arm = build_rig(path, name=name, with_body=False)
    coll = bpy.context.scene.collection
    for k, it in enumerate(rig.get("meshes") or []):
        bone = it["bone"]
        if bone not in world or it.get("hidden"):
            continue
        sx, sy, sz = it["size"]
        label = f"{it['name']}_{k}" if it.get("accessory") else it["name"]
        if it.get("verts") and not it.get("denied"):
            me = _mesh_from_data(label, it["verts"], it["idx"], it.get("uvs"), flip_v=it.get("uvOrigin") != "bottom")
            ob = bpy.data.objects.new(label, me)
        else:
            if it.get("special") == "Head" or (it.get("denied") and it["name"] == "Head"):
                me = _cylinder_y(label, min(sx, sz) * 0.62, sy * 1.2)
            else:
                me = _box(label, sx, sy, sz)
            ob = bpy.data.objects.new(label, me)
            if it.get("denied"):
                bev = ob.modifiers.new("Round", "BEVEL")
                bev.width = min(sx, sy, sz) * 0.25
                bev.segments = 3
                ob["nk_proxy"] = True
        tex = it.get("textureFile")
        mat_name = f"NK_tex_{tex.replace(chr(92), '/').split('/')[-1]}" if tex else f"NK_{label}"
        ob.data.materials.append(_material(mat_name, it.get("color", (0.8, 0.8, 0.8)), tex))
        coll.objects.link(ob)
        world_m = _ortho(R2B @ world[bone] @ cframe(it["cf"]))
        ob.parent = arm
        ob.parent_type = "BONE"
        ob.parent_bone = bone
        ob.matrix_world = world_m
        for poly in ob.data.polygons:
            poly.use_smooth = bool(it.get("verts"))
    arm["nk_avatar"] = rig.get("name", "Avatar")
    return arm


def build_avatar_file(rig_json, blend_out, glb_out):
    """Headless entry point used by NuansaKits: build, save .blend, export .glb."""
    bpy.ops.wm.read_factory_settings(use_empty=True)
    build_avatar(rig_json)
    bpy.ops.wm.save_as_mainfile(filepath=blend_out)
    bpy.ops.export_scene.gltf(filepath=glb_out, export_format="GLB", export_apply=True)


def roblox_rotation(axis, degrees):
    """Quaternion for a rotation about a Roblox joint axis ('X','Y','Z'), for scripting poses."""
    v = {"X": (1, 0, 0), "Y": (0, 1, 0), "Z": (0, 0, 1)}[axis.upper()]
    return Quaternion(v, math.radians(degrees))
