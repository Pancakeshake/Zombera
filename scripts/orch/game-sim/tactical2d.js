/* tactical2d.js - HiDPI 2D Tactical Radar & Outbreak Density view for the Orch 'Game' tab.
   Renders T0/T1/T2 population cells, buildings, car velocity vectors, pedestrians, zombies,
   LOD rings, and virtual player focus; clicking moves focus or dispatches player target. */

export function createTactical2D(canvas, onWorldClick) {
  const ctx = canvas.getContext('2d');
  let lastFrame = null;
  let spanMeters = 440;
  let cx = 0, cz = 0;

  function resize() {
    const rect = canvas.getBoundingClientRect();
    const dpr = Math.min(window.devicePixelRatio || 1, 2);
    const w = Math.max(10, Math.floor(rect.width * dpr));
    const h = Math.max(10, Math.floor(rect.height * dpr));
    if (canvas.width !== w || canvas.height !== h) {
      canvas.width = w;
      canvas.height = h;
    }
  }

  function toScreen(wx, wz, w, h, scale) {
    return [w * 0.5 + (wx - cx) * scale, h * 0.5 + (wz - cz) * scale];
  }

  function toWorld(ev) {
    const rect = canvas.getBoundingClientRect();
    const px = ev.clientX - rect.left;
    const py = ev.clientY - rect.top;
    const scale = Math.min(rect.width, rect.height) / spanMeters;
    return {
      x: cx + (px - rect.width * 0.5) / scale,
      z: cz + (py - rect.height * 0.5) / scale
    };
  }

  canvas.addEventListener('click', ev => {
    if (!lastFrame || !onWorldClick) return;
    onWorldClick(toWorld(ev));
  });

  canvas.addEventListener('wheel', ev => {
    ev.preventDefault();
    spanMeters = Math.max(120, Math.min(1200, spanMeters * (ev.deltaY > 0 ? 1.15 : 0.87)));
    if (lastFrame) render(lastFrame);
  }, { passive: false });

  function render(frame) {
    if (!frame) return;
    lastFrame = frame;
    resize();
    const w = canvas.width, h = canvas.height;
    if (w < 12 || h < 12) return;

    cx = frame.focusX;
    cz = frame.focusZ;
    const scale = Math.min(w, h) / spanMeters;

    ctx.fillStyle = '#090e17';
    ctx.fillRect(0, 0, w, h);

    // Subtle 50m tactical grid
    ctx.strokeStyle = 'rgba(148,163,184,0.08)';
    ctx.lineWidth = 1;
    const step = 50 * scale;
    const ox = (w * 0.5 - (cx % 50) * scale) % step;
    const oz = (h * 0.5 - (cz % 50) * scale) % step;
    ctx.beginPath();
    for (let x = ox; x < w; x += step) { ctx.moveTo(x, 0); ctx.lineTo(x, h); }
    for (let y = oz; y < h; y += step) { ctx.moveTo(0, y); ctx.lineTo(w, y); }
    ctx.stroke();

    // T0/T1/T2 population density cells
    for (const cell of frame.tacticalCells || []) {
      const [sx, sy] = toScreen(cell.x, cell.z, w, h, scale);
      const sz = cell.size * scale;
      const a = 0.06 + cell.density * 0.16;
      ctx.fillStyle = cell.tier === 2 ? `rgba(61,220,132,${a})`
        : (cell.tier === 1 ? `rgba(102,153,255,${a})` : `rgba(148,163,184,${a * 0.5})`);
      ctx.fillRect(sx - sz * 0.5, sy - sz * 0.5, sz, sz);
    }

    // LOD distance rings around focus
    const tun = frame.tuning || {};
    const drawRing = (r, color) => {
      ctx.strokeStyle = color;
      ctx.lineWidth = 1.5;
      ctx.beginPath();
      ctx.arc(w * 0.5, h * 0.5, r * scale, 0, Math.PI * 2);
      ctx.stroke();
    };
    drawRing(tun.pedRealDistMeters || 55, 'rgba(61,220,132,0.55)');
    drawRing(tun.carRealDistMeters || 95, 'rgba(102,153,255,0.5)');
    drawRing(260, 'rgba(240,178,56,0.28)');

    // Nearby buildings (highlight live cutaway interiors in emerald)
    for (const b of frame.nearbyBuildings || []) {
      const [sx, sy] = toScreen(b.x, b.z, w, h, scale);
      const bw = Math.max(4, b.width * scale);
      const bd = Math.max(4, b.depth * scale);
      ctx.fillStyle = b.mode === 'interior' ? 'rgba(61,220,132,0.55)' : 'rgba(148,163,184,0.34)';
      ctx.strokeStyle = b.mode === 'interior' ? '#3ddc84' : 'rgba(203,213,225,0.35)';
      ctx.lineWidth = b.mode === 'interior' ? 2 : 1;
      ctx.fillRect(sx - bw * 0.5, sy - bd * 0.5, bw, bd);
      ctx.strokeRect(sx - bw * 0.5, sy - bd * 0.5, bw, bd);
    }

    // Cars with heading vector
    for (const c of frame.cars || []) {
      const [sx, sy] = toScreen(c.x, c.z, w, h, scale);
      ctx.save();
      ctx.translate(sx, sy);
      ctx.rotate(-c.yaw + Math.PI * 0.5);
      ctx.fillStyle = c.lod === 'real' ? '#60a5fa' : '#93c5fd';
      ctx.fillRect(-5, -2.6, 10, 5.2);
      ctx.restore();
    }

    // Pedestrians
    for (const p of frame.pedestrians || []) {
      const [sx, sy] = toScreen(p.x, p.z, w, h, scale);
      ctx.fillStyle = p.fleeing ? '#fbbf24' : (p.lod === 'real' ? '#3ddc84' : '#86efac');
      ctx.beginPath();
      ctx.arc(sx, sy, p.lod === 'real' ? 3.5 : 2.5, 0, Math.PI * 2);
      ctx.fill();
    }

    // ZNM2 NavMesh walkable cells overlay (when toggled)
    if (frame._showNav && frame.navCells) {
      ctx.fillStyle = 'rgba(56,189,248,0.12)';
      ctx.strokeStyle = 'rgba(56,189,248,0.28)';
      ctx.lineWidth = 1;
      for (const n of frame.navCells) {
        const [sx, sy] = toScreen(n.x, n.z, w, h, scale);
        const sz = n.size * scale;
        ctx.fillRect(sx - sz * 0.5, sy - sz * 0.5, sz, sz);
        ctx.strokeRect(sx - sz * 0.5, sy - sz * 0.5, sz, sz);
      }
    }

    // Doors (Barricaded=amber, Breached=red, Intact=green)
    for (const d of frame.doors || []) {
      const [sx, sy] = toScreen(d.x, d.z, w, h, scale);
      ctx.fillStyle = d.state === 'Breached' ? '#ef4444' : (d.state === 'Barricaded' ? '#f59e0b' : '#22c55e');
      ctx.fillRect(sx - 3, sy - 3, 6, 6);
    }

    // Zombies (+ optional Vision Cones)
    for (const z of frame.zombies || []) {
      const [sx, sy] = toScreen(z.x, z.z, w, h, scale);
      if (frame._showCones) {
        const rPx = (z.visionRange || 28) * scale;
        const half = ((z.visionHalfFovDeg || 62) * Math.PI) / 180;
        const heading = -z.yaw + Math.PI * 0.5;
        ctx.fillStyle = 'rgba(239,68,68,0.14)';
        ctx.beginPath();
        ctx.moveTo(sx, sy);
        ctx.arc(sx, sy, rPx, heading - half, heading + half);
        ctx.closePath();
        ctx.fill();
      }
      ctx.fillStyle = z.state === 'chasing' ? '#ef4444' : '#f87171';
      ctx.beginPath();
      ctx.arc(sx, sy, z.lod === 'real' ? 4.2 : 3.0, 0, Math.PI * 2);
      ctx.fill();
    }

    // Squad members (cyan diamonds + formation slot link)
    for (const m of frame.squad || []) {
      const [sx, sy] = toScreen(m.x, m.z, w, h, scale);
      const [tx, ty] = toScreen(m.slotX, m.slotZ, w, h, scale);
      ctx.strokeStyle = 'rgba(34,211,238,0.45)';
      ctx.beginPath(); ctx.moveTo(sx, sy); ctx.lineTo(tx, ty); ctx.stroke();
      ctx.fillStyle = '#22d3ee';
      ctx.strokeStyle = '#0f172a';
      ctx.lineWidth = 1.5;
      ctx.beginPath();
      ctx.moveTo(sx, sy - 5); ctx.lineTo(sx + 5, sy); ctx.lineTo(sx, sy + 5); ctx.lineTo(sx - 5, sy); ctx.closePath();
      ctx.fill(); ctx.stroke();
    }

    // Virtual Player marker + target line
    if (frame.player) {
      const [px, py] = toScreen(frame.player.x, frame.player.z, w, h, scale);
      if (frame.player.targetX !== null && frame.player.targetZ !== null) {
        const [tx, ty] = toScreen(frame.player.targetX, frame.player.targetZ, w, h, scale);
        ctx.strokeStyle = 'rgba(168,85,247,0.7)';
        ctx.setLineDash([4, 4]);
        ctx.beginPath(); ctx.moveTo(px, py); ctx.lineTo(tx, ty); ctx.stroke();
        ctx.setLineDash([]);
      }
      ctx.fillStyle = '#a855f7';
      ctx.strokeStyle = '#ffffff';
      ctx.lineWidth = 2;
      ctx.beginPath();
      ctx.arc(px, py, 5.5, 0, Math.PI * 2);
      ctx.fill();
      ctx.stroke();
    }
  }

  return { render, resize };
}
