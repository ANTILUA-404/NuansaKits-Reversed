// NuansaKits bridge converter. Runs inside an imported Claude Design page (nk-bridge.html), reads
// the creature through window.__nk (see the hook contract in the claude-design skill) and posts
// what Roblox needs to the NuansaKits window:
//   parts.glb  one mesh per bone, palette texture, studs, rest pose, world space
//   rig.json   bones (name, parent, joint, mesh centre)
//   moves      every move and skill pose sampled as Motor6D transforms
const post = (msg, transfer) => (window.parent !== window ? window.parent : window).postMessage({ source: "nk-bridge", ...msg }, "*", transfer);
const fail = (e) => post({ type: "error", error: String(e?.stack || e) });
window.addEventListener("error", (e) => fail(e.error || e.message));

const nk = await new Promise((resolve) => {
  let waited = 0;
  const t = setInterval(() => {
    if (window.__nk) { clearInterval(t); resolve(window.__nk); }
    else if ((waited += 100) > 30000) { clearInterval(t); fail("This page never exposed window.__nk. Ask the agent to write nk-hook.js."); }
  }, 100);
});

const { THREE } = nk;
// Addons from the same three.js release the page uses (they import "three" through its import map).
const addon = (p) => import(`https://unpkg.com/three@0.${THREE.REVISION}.0/examples/jsm/${p}`);
const { ConvexGeometry } = await addon("geometries/ConvexGeometry.js");
const { GLTFExporter } = await addon("exporters/GLTFExporter.js");
const STUD = nk.metresPerStud ?? 0.28;
const FPS = 30;

async function convert() {
  // Parents before children, whatever order the page listed them in.
  const given = nk.bones.map((b) => ({ ...b }));
  const depth = (b) => { let d = 0; for (let p = b; p?.parent; p = given.find((x) => x.name === p.parent)) d++; return d; };
  const bones = given.map((b) => [depth(b), b]).sort((a, b) => a[0] - b[0]).map(([, b]) => b);
  const byObj = new Map(bones.map((b) => [b.obj, b]));
  const byName = Object.fromEntries(bones.map((b) => [b.name, b]));
  const rest = () => { nk.rest(); nk.model.updateMatrixWorld(true); };
  rest();
  for (const b of bones) {
    b.restQ = b.obj.getWorldQuaternion(new THREE.Quaternion());
    b.restP = b.obj.getWorldPosition(new THREE.Vector3());
  }

  // ---------- meshes, baked per bone ----------
  const out = Object.fromEntries(bones.map((b) => [b.name, { pos: [], nor: [], col: [] }]));
  const owner = (o) => { for (let p = o; p; p = p.parent) if (byObj.has(p)) return byObj.get(p); return null; };
  const v = new THREE.Vector3(), n = new THREE.Vector3(), NM = new THREE.Matrix3();
  const push = (o, p, nn, c) => { o.pos.push(p.x, p.y, p.z); o.nor.push(nn.x, nn.y, nn.z); o.col.push(c.r, c.g, c.b); };

  function bake(geo, matrix, color, useVC, o) {
    const g = geo.index ? geo.toNonIndexed() : geo;
    const P = g.getAttribute("position"), N = g.getAttribute("normal"), VC = useVC ? g.getAttribute("color") : null;
    NM.getNormalMatrix(matrix);
    for (let i = 0; i < P.count; i += 3) {
      const fc = new THREE.Color(0, 0, 0);
      for (let k = 0; k < 3; k++) {
        const c = color.clone();
        if (VC) c.multiply(new THREE.Color(VC.getX(i + k), VC.getY(i + k), VC.getZ(i + k)));
        fc.add(c.multiplyScalar(1 / 3));
      }
      for (let k = 0; k < 3; k++) {
        v.fromBufferAttribute(P, i + k).applyMatrix4(matrix).divideScalar(STUD);
        n.fromBufferAttribute(N, i + k).applyMatrix3(NM).normalize();
        push(o, v, n, fc);
      }
    }
  }
  // Small voxels: plain cubes, faces against a neighbour dropped.
  let culled = 0;
  function cubes(mesh, base, o) {
    const list = [];
    const m = new THREE.Matrix4();
    for (let i = 0; i < mesh.count; i++) {
      mesh.getMatrixAt(i, m);
      const M = m.clone().premultiply(mesh.matrixWorld);
      const col = base.clone();
      if (mesh.instanceColor) col.multiply(mesh.getColorAt(i, new THREE.Color()));
      list.push({ ctr: new THREE.Vector3().setFromMatrixPosition(M), ax: [0, 1, 2].map((k) => new THREE.Vector3().setFromMatrixColumn(M, k)), col });
    }
    const key = (p) => `${Math.round(p.x / 0.004)},${Math.round(p.y / 0.004)},${Math.round(p.z / 0.004)}`;
    const at = new Set(list.map((x) => key(x.ctr)));
    for (const { ctr, ax, col } of list)
      for (let k = 0; k < 3; k++)
        for (const s of [1, -1]) {
          if (at.has(key(ctr.clone().addScaledVector(ax[k], s)))) { culled++; continue; }
          const nrm = ax[k].clone().normalize().multiplyScalar(s);
          const fc = ctr.clone().addScaledVector(ax[k], s / 2);
          const u = ax[(k + 1) % 3].clone().multiplyScalar(0.5), w = ax[(k + 2) % 3].clone().multiplyScalar(0.5);
          const cs = [[-1, -1], [1, -1], [1, 1], [-1, 1]].map(([a, b]) => fc.clone().addScaledVector(u, a).addScaledVector(w, b));
          const flip = new THREE.Vector3().subVectors(cs[1], cs[0]).cross(new THREE.Vector3().subVectors(cs[2], cs[0])).dot(nrm) < 0;
          for (const i of flip ? [0, 2, 1, 0, 3, 2] : [0, 1, 2, 0, 2, 3]) push(o, cs[i].clone().divideScalar(STUD), nrm, col);
        }
  }
  // Large beveled blocks: a 44-triangle chamfered box coloured from the original's occlusion.
  function block(mesh, base, o) {
    const { width: w, height: h, depth: d } = mesh.geometry.parameters;
    const b = Math.min(0.34, 0.17 * Math.min(w, h, d)), H = [w / 2, h / 2, d / 2];
    const pts = [];
    for (const sx of [-1, 1]) for (const sy of [-1, 1]) for (const sz of [-1, 1]) {
      pts.push(new THREE.Vector3(sx * H[0], sy * (H[1] - b), sz * (H[2] - b)));
      pts.push(new THREE.Vector3(sx * (H[0] - b), sy * H[1], sz * (H[2] - b)));
      pts.push(new THREE.Vector3(sx * (H[0] - b), sy * (H[1] - b), sz * H[2]));
    }
    const hull = new ConvexGeometry(pts);
    const src = mesh.geometry.getAttribute("position"), sc = mesh.material.vertexColors ? mesh.geometry.getAttribute("color") : null;
    const hp = hull.getAttribute("position"), t = new THREE.Vector3(), cen = new THREE.Vector3(), cols = [];
    for (let i = 0; i < hp.count; i += 3) {
      cen.set(0, 0, 0);
      for (let k = 0; k < 3; k++) cen.add(t.fromBufferAttribute(hp, i + k));
      cen.divideScalar(3);
      let best = 0, bd = Infinity;
      if (sc) for (let j = 0; j < src.count; j++) { const dd = t.fromBufferAttribute(src, j).distanceToSquared(cen); if (dd < bd) { bd = dd; best = j; } }
      const c = base.clone();
      if (sc) c.multiply(new THREE.Color(sc.getX(best), sc.getY(best), sc.getZ(best)));
      for (let k = 0; k < 3; k++) cols.push(c.r, c.g, c.b);
    }
    hull.setAttribute("color", new THREE.Float32BufferAttribute(cols, 3));
    bake(hull, mesh.matrixWorld, new THREE.Color(1, 1, 1), true, o);
  }

  let skipped = 0;
  nk.model.traverse((o) => {
    if (!o.isMesh || !o.visible || o.userData.nkSkip) return;
    const b = owner(o);
    if (!b) { skipped++; return; }
    const base = o.material.color ?? new THREE.Color(1, 1, 1);
    if (o.isInstancedMesh) cubes(o, base, out[b.name]);
    else if (o.geometry.type === "BoxGeometry" && o.geometry.parameters?.width) block(o, base, out[b.name]);
    else bake(o.geometry, o.matrixWorld, base, !!o.material.vertexColors, out[b.name]);
  });

  // ---------- palette texture ----------
  const keyOf = (r, g, b) => { const h = new THREE.Color(r, g, b).getHex(THREE.SRGBColorSpace); return (((h >> 19) & 31) << 10) | (((h >> 11) & 31) << 5) | ((h >> 3) & 31); };
  const pal = new Map();
  for (const t of Object.values(out)) for (let i = 0; i < t.col.length; i += 9) { const k = keyOf(t.col[i], t.col[i + 1], t.col[i + 2]); if (!pal.has(k)) pal.set(k, pal.size); }
  const side = Math.max(4, 2 ** Math.ceil(Math.log2(Math.ceil(Math.sqrt(pal.size)))));
  const cv = document.createElement("canvas");
  cv.width = cv.height = side;
  const ctx = cv.getContext("2d");
  for (const [k, i] of pal) {
    ctx.fillStyle = `rgb(${((k >> 10) & 31) * 8 + 4},${((k >> 5) & 31) * 8 + 4},${(k & 31) * 8 + 4})`;
    ctx.fillRect(i % side, Math.floor(i / side), 1, 1);
  }
  const tex = new THREE.CanvasTexture(cv);
  tex.magFilter = tex.minFilter = THREE.NearestFilter;
  tex.generateMipmaps = false;
  tex.colorSpace = THREE.SRGBColorSpace;
  tex.flipY = false;
  const mat = new THREE.MeshStandardMaterial({ map: tex, roughness: 0.9, metalness: 0, name: "palette" });

  const scene = new THREE.Group();
  scene.name = nk.name ?? nk.model.name ?? "Creature";
  const tris = {}, centre = {}, sizeOf = {};
  for (const b of bones) {
    const t = out[b.name];
    if (!t.pos.length) continue;
    const uv = [];
    for (let i = 0; i < t.col.length; i += 9) {
      const idx = pal.get(keyOf(t.col[i], t.col[i + 1], t.col[i + 2]));
      const u = (idx % side + 0.5) / side, w = (Math.floor(idx / side) + 0.5) / side;
      uv.push(u, w, u, w, u, w);
    }
    const g = new THREE.BufferGeometry();
    g.setAttribute("position", new THREE.Float32BufferAttribute(t.pos, 3));
    g.setAttribute("normal", new THREE.Float32BufferAttribute(t.nor, 3));
    g.setAttribute("uv", new THREE.Float32BufferAttribute(uv, 2));
    g.computeBoundingBox();
    const mesh = new THREE.Mesh(g, mat);
    mesh.name = b.name;
    scene.add(mesh);
    tris[b.name] = t.pos.length / 9;
    centre[b.name] = g.boundingBox.getCenter(new THREE.Vector3()).toArray().map((x) => +x.toFixed(4));
    sizeOf[b.name] = g.boundingBox.getSize(new THREE.Vector3()).toArray().map((x) => +x.toFixed(4));
  }

  // ---------- rig: a Root above the top bone carries movement of the whole body ----------
  const top = bones.find((b) => !b.parent);
  const r4 = (a) => a.map((x) => +x.toFixed(4));
  const rig = [
    { name: "RootPart", parent: null, joint: r4(top.restP.clone().divideScalar(STUD).toArray()) },
    ...bones.map((b) => ({ name: b.name, parent: b.parent ?? "RootPart", joint: r4(b.restP.clone().divideScalar(STUD).toArray()), centre: centre[b.name] ?? null, size: sizeOf[b.name] ?? null, triangles: tris[b.name] ?? 0 })),
  ];

  // ---------- moves ----------
  const delta = (b) => b.obj.getWorldQuaternion(new THREE.Quaternion()).multiply(b.restQ.clone().invert());
  const sampleAt = (move, t) => { move.pose(t); nk.model.updateMatrixWorld(true); };
  const snapshot = () => bones.map((b) => [...b.obj.getWorldQuaternion(new THREE.Quaternion()).toArray(), ...b.obj.getWorldPosition(new THREE.Vector3()).toArray()]);
  const diff = (a, b) => a.reduce((m, x, i) => Math.max(m, ...x.map((y, j) => Math.abs(y - b[i][j]))), 0);
  // A loop without a stated length: the shortest period (0.3–16 s) after which the pose repeats.
  // Moves that never repeat exactly (layered sines) get 8 s with the ends cross-faded.
  function findLoop(move, start) {
    const probes = [0, 0.37, 0.81, 1.3].map((x) => start + x);
    const base = probes.map((t) => (sampleAt(move, t), snapshot()));
    const errAt = (T) => Math.max(...probes.map((t, i) => (sampleAt(move, t + T), diff(base[i], snapshot()))));
    for (let T = 0.3; T <= 16; T += 1 / 240) {
      const e = errAt(T);
      if (e < 0.01) {
        // refine between neighbouring steps
        let lo = T - 1 / 240, hi = T + 1 / 240;
        for (let k = 0; k < 12; k++) {
          const a = lo + (hi - lo) / 3, b2 = hi - (hi - lo) / 3;
          if (errAt(a) < errAt(b2)) hi = b2; else lo = a;
        }
        const L = (lo + hi) / 2;
        return { length: L, seam: errAt(L), blend: 0 };
      }
    }
    return { length: 8, seam: errAt(8), blend: 0.8 };
  }
  const moves = {};
  const frameOf = (move, t) => {
    sampleAt(move, t);
    const fr = { RootPart: [0, 0, 0, 1, 0, 0, 0] };
    for (const bn of bones) {
      const q = bn.parent ? delta(byName[bn.parent]).invert().multiply(delta(bn)) : delta(bn);
      const p = bn.parent ? [0, 0, 0] : bn.obj.getWorldPosition(new THREE.Vector3()).sub(bn.restP).divideScalar(STUD).toArray();
      fr[bn.name] = [...q.toArray(), ...p];
    }
    return fr;
  };
  const mixFrames = (a, b, w) => {
    const o = {};
    for (const k of Object.keys(a)) {
      const qa = new THREE.Quaternion(...a[k].slice(0, 4)), qb = new THREE.Quaternion(...b[k].slice(0, 4));
      o[k] = [...qa.slerp(qb, w).toArray(), ...a[k].slice(4).map((x, i) => x + (b[k][4 + i] - x) * w)];
    }
    return o;
  };
  const round = (fr) => Object.fromEntries(Object.entries(fr).map(([k, v]) => [k, v.map((x, i) => +x.toFixed(i < 4 ? 5 : 4))]));
  const smooth = (x) => x * x * (3 - 2 * x);
  for (const [name, move] of Object.entries(nk.moves)) {
    const start = move.start ?? 0;
    const found = move.length ? { length: move.length, seam: 0, blend: 0 } : findLoop(move, start);
    const L = found.length, frames = Math.max(2, Math.round(L * FPS));
    const track = Object.fromEntries(rig.map((r) => [r.name, []]));
    for (let f = 0; f <= frames; f++) {
      const t = (f / frames) * L;
      let fr = frameOf(move, start + Math.min(t, move.loop === false ? L - 1e-4 : t));
      // cross-fade the opening into the pose one loop later, so the end meets the start
      if (found.blend && t < found.blend) fr = mixFrames(frameOf(move, start + L + t), fr, smooth(t / found.blend));
      if (found.blend && f === frames) fr = frameOf(move, start + L);
      for (const [k, v] of Object.entries(round(fr))) track[k].push(v);
    }
    moves[name] = { label: move.label ?? name, kind: move.kind ?? (move.loop === false ? "skill" : "move"), loop: move.loop !== false, fps: frames / L, length: +L.toFixed(4), seam: +found.seam.toFixed(4), blended: !!found.blend, tracks: track };
  }

  // ---------- self-check: rebuild poses from joints + transforms ----------
  let maxErr = 0;
  for (const [name, m] of Object.entries(moves)) {
    const n = m.tracks.RootPart.length - 1;
    for (const f of [Math.floor(n / 2), Math.floor((n * 3) / 4)]) {
      sampleAt(nk.moves[name], (nk.moves[name].start ?? 0) + Math.min((f / n) * m.length, m.length - 1e-4));
      const world = {};
      for (const r of rig) {
        const [qx, qy, qz, qw, px, py, pz] = m.tracks[r.name][f];
        const J = new THREE.Vector3(...r.joint);
        world[r.name] = (r.parent ? world[r.parent].clone() : new THREE.Matrix4())
          .multiply(new THREE.Matrix4().makeTranslation(J.x, J.y, J.z))
          .multiply(new THREE.Matrix4().compose(new THREE.Vector3(px, py, pz), new THREE.Quaternion(qx, qy, qz, qw), new THREE.Vector3(1, 1, 1)))
          .multiply(new THREE.Matrix4().makeTranslation(-J.x, -J.y, -J.z));
        const b = byName[r.name];
        if (b) maxErr = Math.max(maxErr, J.clone().applyMatrix4(world[r.name]).distanceTo(b.obj.getWorldPosition(new THREE.Vector3()).divideScalar(STUD)));
      }
    }
  }
  rest();

  const glb = await new GLTFExporter().parseAsync(scene, { binary: true });
  const size = new THREE.Box3().setFromObject(scene).getSize(new THREE.Vector3());
  return {
    glb,
    rig: { format: "nuansakits.rig/1", name: scene.name, rig },
    moves,
    stats: {
      parts: Object.keys(tris).length,
      triangles: tris,
      maxPartTriangles: Math.max(...Object.values(tris)),
      totalTriangles: Object.values(tris).reduce((a, b) => a + b, 0),
      colours: pal.size,
      culledFaces: culled,
      skippedMeshes: skipped,
      size: size.toArray().map((x) => +x.toFixed(2)),
      jointError: +maxErr.toFixed(5),
      moves: Object.fromEntries(Object.entries(moves).map(([k, m]) => [k, { label: m.label, kind: m.kind, length: m.length, seam: m.seam, blended: m.blended }])),
    },
  };
}

window.addEventListener("message", async (e) => {
  if (e.data?.source !== "nk-app" || e.data.type !== "convert") return;
  try {
    post({ type: "progress", text: "Converting…" });
    const r = await convert();
    post({ type: "result", glb: r.glb, rig: r.rig, moves: r.moves, stats: r.stats }, [r.glb]);
  } catch (err) {
    fail(err);
  }
});
window.__nkConvert = convert;
post({ type: "ready", moves: Object.keys(nk.moves ?? {}) });
