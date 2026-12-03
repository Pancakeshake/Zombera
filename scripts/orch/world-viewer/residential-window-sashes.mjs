// Build sash joinery from the two glass faces of an authored exterior window.
// The assembler's rectangle coordinates are integer millimetres in kit-local space.
export function residentialSashStyle(name, spec) {
  if (!/^(house-|apartment(?:-|$)|terrace-row$|townhouse-|semi-detached-pair$)/.test(name)) return null;
  if (/^apartment/.test(name)) return 'awning';
  if (/weatherboard|fibro|workers.cottage|old rural farmhouse|lap-sided/i.test(spec) || name === 'terrace-row')
    return 'double-hung';
  return 'sliding';
}

function addMember(quads, pane, far, u0, u1, v0, v1, vertical, relief) {
  const depth0 = far.plane - relief, depth1 = pane.plane + relief;
  function face(axis, plane, sign, left, right, bottom, top) {
    quads.push({ mat: 'KitSlot_frame', axis, plane, sign, u0: left, u1: right, v0: bottom, v1: top });
  }
  face(pane.axis, depth0, -1, u0, u1, v0, v1);
  face(pane.axis, depth1,  1, u0, u1, v0, v1);
  // The two ends meet jambs or another member. Only the exposed returns need faces.
  if (vertical) {
    face(2 - pane.axis, u0, -1, depth0, depth1, v0, v1);
    face(2 - pane.axis, u1,  1, depth0, depth1, v0, v1);
  } else {
    const span = pane.axis === 0 ? [depth0, depth1, u0, u1] : [u0, u1, depth0, depth1];
    face(1, v0, -1, ...span);
    face(1, v1,  1, ...span);
  }
}

function addSash(quads, pane, far, style) {
  const {u0, u1, v0, v1} = pane;
  const width = u1 - u0, height = v1 - v0;
  const mid = Math.round((u0 + u1) / 2);
  if (style === 'double-hung') {
    const rail = Math.round(v0 + height * 0.51);
    addMember(quads, pane, far, u0, u1, rail - 26, rail + 26, false, 24);
    if (width >= 1200)
      addMember(quads, pane, far, mid - 15, mid + 15, rail + 26, v1, true, 12);
  } else if (style === 'awning') {
    // A fixed light beside a narrower vent sash. Small openings take one top light.
    const transom = Math.round(v1 - height * 0.28);
    let ventStart = u0;
    if (width >= 1200) {
      const stile = Math.round(u0 + width * 0.61);
      addMember(quads, pane, far, stile - 20, stile + 20, v0, v1, true, 20);
      ventStart = stile + 20;
    }
    addMember(quads, pane, far, ventStart, u1, transom - 18, transom + 18, false, 14);
  } else {
    addMember(quads, pane, far, mid - 23, mid + 23, v0, v1, true, 20);
  }
}

export function appendWindowSashes(quads, windows, style) {
  let count = 0;
  for (const faces of windows) {
    if (faces.length !== 2) continue;
    const pane = faces[0].sign > 0 ? faces[0] : faces[1];
    const far = faces[0].sign < 0 ? faces[0] : faces[1];
    if (pane.sign !== 1 || far.sign !== -1 || pane.axis !== far.axis || pane.plane <= far.plane) continue;
    // A rotated source jamb can round opposite edges to adjacent millimetres.
    if (['u0', 'u1', 'v0', 'v1'].some(key => Math.abs(pane[key] - far[key]) > 1)) continue;
    addSash(quads, { ...pane, u0: Math.max(pane.u0, far.u0), u1: Math.min(pane.u1, far.u1),
                     v0: Math.max(pane.v0, far.v0), v1: Math.min(pane.v1, far.v1) }, far, style);
    count++;
  }
  return count;
}
