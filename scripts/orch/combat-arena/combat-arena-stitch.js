/* combat-arena-stitch.js - Composes labelled 4x2 (1920x798) contact sheets with optional
   corner-configurable PiP close-up / top-3/4 insets and contrast pills. */

function loadImg(src) {
  return new Promise(res => {
    const img = new Image();
    img.onload = () => res(img);
    img.onerror = () => res(img);
    img.src = src;
  });
}

export function fitTileHeaderLabel(label, maxW = 464, measureFn = s => s.length * 6.8) {
  let text = String(label || '');
  if (measureFn(text) <= maxW) return text;
  text = text
    .replace(/Release \(Evaded\)/g, 'Rel(Evd)')
    .replace(/Recovery \(Evaded\)/g, 'Rec(Evd)')
    .replace(/StaggerHeavy/g, 'StagH')
    .replace(/StaggerLight/g, 'StagL')
    .replace(/\bKnockdown\b/g, 'KD')
    .replace(/\bRecovery\b/g, 'Rec')
    .replace(/\bRelease\b/g, 'Rel');
  if (measureFn(text) <= maxW) return text;
  // Compact verbose state/event words BEFORE touching clip names so NO clip name or % is ever truncated!
  text = text
    .replace(/\bBlocked\b/g, 'Blk')
    .replace(/\bParried\b/g, 'Pry')
    .replace(/\bGuard\b/g, 'Grd')
    .replace(/\bReady\b/g, 'Rdy')
    .replace(/\bWindup\b/g, 'Wnd')
    .replace(/\bDodge\b/g, 'Ddg');
  if (measureFn(text) <= maxW) return text;
  text = text.replace(/\b(?:KI|UAL|ZF)_/g, '');
  if (measureFn(text) <= maxW) return text;
  // Shorten redundant trailing label prefix (e.g. "| Shd/Pole 130/130" -> "| 130/130") while keeping full clip & % intact!
  const parts = text.split(' | ');
  if (parts.length >= 3) {
    const tail = parts[parts.length - 1].replace(/^[A-Za-z]+\/[A-Za-z]+\s+(\d+\/\d+)$/, '$1');
    const compact = [...parts.slice(0, -1), tail].join(' | ');
    if (measureFn(compact) <= maxW) return compact;
    // Extreme fallback: wrap cleanly onto 2 intact lines (ZERO characters of any clip name or % ever chopped!)
    const splitAt = Math.ceil(parts.length / 2);
    return `${parts.slice(0, splitAt).join(' | ')}\n${[...parts.slice(splitAt, -1), tail].join(' | ')}`;
  }
  return text;
}

export async function stitchContactSheetDataUrl(tiles, sheetTitle) {
  const cols = 4, rows = 2, tw = 480, th = 360, hdr = 28, titleH = 38;
  const canvas = document.createElement('canvas');
  canvas.width = cols * tw;
  canvas.height = titleH + rows * (th + hdr);
  const ctx = canvas.getContext('2d');
  ctx.fillStyle = '#0d1118';
  ctx.fillRect(0, 0, canvas.width, canvas.height);
  ctx.fillStyle = '#182131';
  ctx.fillRect(0, 0, canvas.width, titleH);
  ctx.fillStyle = '#f8fafc';
  ctx.font = 'bold 16px "Segoe UI", sans-serif';
  ctx.fillText(sheetTitle || 'Combat Contact Sheet', 14, 24);

  for (let i = 0; i < Math.min(8, tiles.length); i++) {
    const tile = tiles[i];
    const c = i % cols, r = Math.floor(i / cols);
    const x = c * tw, y = titleH + r * (th + hdr);
    ctx.fillStyle = '#111827';
    ctx.fillRect(x, y, tw, hdr);
    ctx.fillStyle = '#93c5fd';
    ctx.font = 'bold 12px Consolas, monospace';
    const hdrText = fitTileHeaderLabel(tile.label || `T${i}`, tw - 16, s => ctx.measureText(s).width);
    if (hdrText.includes('\n')) {
      const [line1, line2] = hdrText.split('\n');
      ctx.font = 'bold 10px Consolas, monospace';
      ctx.fillText(line1, x + 8, y + 11, tw - 16);
      ctx.fillText(line2, x + 8, y + 23, tw - 16);
    } else {
      ctx.fillText(hdrText, x + 8, y + 18, tw - 16);
    }

    const img = await loadImg(tile.dataUrl);
    ctx.drawImage(img, x, y + hdr, tw, th);

    if (tile.insetDataUrl) {
      const iw = tile.insetW || 166;
      const ih = tile.insetH || 124;
      const corner = tile.insetCorner || 'tr';
      const pad = 8;
      const ix = (corner === 'tl' || corner === 'bl') ? (x + pad) : (x + tw - iw - pad);
      const iy = (corner === 'bl' || corner === 'br') ? (y + hdr + th - ih - pad) : (y + hdr + pad);
      const iImg = await loadImg(tile.insetDataUrl);
      ctx.fillStyle = '#0b1120';
      ctx.fillRect(ix - 2, iy - 2, iw + 4, ih + 4);
      ctx.drawImage(iImg, ix, iy, iw, ih);
      ctx.strokeStyle = '#60a5fa';
      ctx.lineWidth = 2;
      ctx.strokeRect(ix - 1, iy - 1, iw + 2, ih + 2);
      if (tile.insetLabel) {
        ctx.font = 'bold 10px Consolas, monospace';
        const pillW = Math.min(iw - 4, Math.max(42, Math.ceil(ctx.measureText(tile.insetLabel).width) + 10));
        ctx.fillStyle = 'rgba(15, 23, 42, 0.90)';
        ctx.fillRect(ix + 2, iy + 2, pillW, 16);
        ctx.fillStyle = '#93c5fd';
        ctx.fillText(tile.insetLabel, ix + 6, iy + 13, iw - 10);
      }
    }

    ctx.strokeStyle = '#334155';
    ctx.lineWidth = 2;
    ctx.strokeRect(x + 1, y + 1, tw - 2, th + hdr - 2);
  }
  return canvas.toDataURL('image/png');
}
