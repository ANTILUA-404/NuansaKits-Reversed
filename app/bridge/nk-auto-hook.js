// NuansaKits bridge hook (written automatically). It runs at the end of the page's own script and
// tells NuansaKits where the creature, its bones and its moves are. If the page names things
// differently, edit this file (see the claude-design skill) and convert again.
window.__nk = (() => {
  const bones = [], seen = new Set(), used = new Set();
  const pretty = (s) => s.replace(/^rig_/, "").replace(/_joint$/, "").replace(/(^|_)([a-z0-9])/g, (_, a, c) => c.toUpperCase());
  const unique = (n) => { let k = n, i = 2; while (used.has(k)) k = n + i++; used.add(k); return k; };
  const add = (name, obj) => {
    if (!obj || !obj.isObject3D || seen.has(obj)) return;
    seen.add(obj);
    let n = pretty(obj.name || name);
    if (n === "Root") n = "Body"; // the rig's root bone carries the torso
    bones.push({ name: unique(n), obj });
  };
  for (const [k, v] of Object.entries(rig)) {
    if (v?.isObject3D) add(k, v);
    else if (Array.isArray(v)) v.forEach((e, i) => {
      if (e?.isObject3D) add(`${k}${i}`, e);
      else if (e && typeof e === "object") for (const [kk, vv] of Object.entries(e)) add(`${k}${i}_${kk}`, vv);
    });
  }
  for (const b of bones) {
    let p = b.obj.parent;
    while (p && !seen.has(p)) p = p.parent;
    b.parent = p ? bones.find((x) => x.obj === p).name : null;
  }
  const skills = typeof SK !== "undefined" ? SK : {};
  const labels = typeof LABELS !== "undefined" ? LABELS : {};
  const moves = {};
  for (const [k, fn] of Object.entries(ANIMS)) {
    const sk = skills[k];
    moves[k] = {
      label: labels[k] ?? sk?.label ?? k,
      kind: sk ? "skill" : "move",
      loop: !sk,
      length: sk ? sk.T : undefined,
      start: sk ? 0 : 2,
      pose: (t) => applyPose(fn(t)),
    };
  }
  return { THREE, model, name: model.name, bones, moves, rest: () => applyPose(ZERO) };
})();