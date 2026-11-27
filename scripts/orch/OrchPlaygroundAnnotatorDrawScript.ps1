# OrchPlaygroundAnnotatorDrawScript.ps1 - Canvas mark drawing primitives for the Image Annotator.
# Renders Circle, Bug Pin, Arrow, Box, Numbered Pin, and numbered badges onto the overlay and export canvas.
# Pure canvas 2D (zero innerHTML), zero external URLs. Windows PowerShell 5.1 only.

function Get-OrchPlaygroundAnnotatorDrawJs {
@'
  function drawBugIcon(ctx, cx, cy, r, color){
    ctx.save();
    ctx.fillStyle = "rgba(12,14,20,0.88)";
    ctx.strokeStyle = color;
    ctx.lineWidth = Math.max(2, r * 0.14);
    ctx.beginPath(); ctx.arc(cx, cy, r, 0, Math.PI * 2); ctx.fill(); ctx.stroke();
    ctx.strokeStyle = color; ctx.fillStyle = color;
    ctx.lineWidth = Math.max(1.8, r * 0.12);
    ctx.lineCap = "round";
    ctx.beginPath(); ctx.ellipse(cx, cy + r * 0.1, r * 0.34, r * 0.42, 0, 0, Math.PI * 2); ctx.stroke();
    ctx.beginPath(); ctx.arc(cx, cy - r * 0.34, r * 0.19, Math.PI, 0); ctx.stroke();
    [[-0.36, -0.08, -0.64, -0.22], [-0.38, 0.12, -0.68, 0.12], [-0.34, 0.32, -0.62, 0.46],
     [0.36, -0.08, 0.64, -0.22], [0.38, 0.12, 0.68, 0.12], [0.34, 0.32, 0.62, 0.46],
     [-0.12, -0.48, -0.28, -0.66], [0.12, -0.48, 0.28, -0.66]].forEach(function(seg){
      ctx.beginPath();
      ctx.moveTo(cx + seg[0] * r, cy + seg[1] * r);
      ctx.lineTo(cx + seg[2] * r, cy + seg[3] * r);
      ctx.stroke();
    });
    ctx.restore();
  }

  function drawBadge(ctx, bx, by, num, color, scale){
    var r = Math.max(11, Math.round(13 * scale));
    ctx.save();
    ctx.fillStyle = color;
    ctx.strokeStyle = "#0c0e14";
    ctx.lineWidth = Math.max(2, 2.5 * scale);
    ctx.beginPath(); ctx.arc(bx, by, r, 0, Math.PI * 2); ctx.fill(); ctx.stroke();
    ctx.fillStyle = "#0c0e14";
    ctx.font = "800 " + Math.max(11, Math.round(13 * scale)) + "px system-ui,sans-serif";
    ctx.textAlign = "center"; ctx.textBaseline = "middle";
    ctx.fillText(String(num), bx, by + 0.5);
    ctx.restore();
  }

  function drawMark(ctx, m, num, w, h, hi){
    var sc = Math.max(0.85, Math.min(2.2, w / 900));
    var x1 = m.x1 * w, y1 = m.y1 * h, x2 = m.x2 * w, y2 = m.y2 * h;
    var lw = (hi ? 4.4 : 3.2) * sc;
    ctx.save();
    ctx.strokeStyle = m.color;
    ctx.fillStyle = m.color;
    ctx.lineWidth = lw;
    ctx.shadowColor = "rgba(0,0,0,0.75)";
    ctx.shadowBlur = 6 * sc;
    var bx = x1, by = y1;
    if (m.tool === "circle") {
      var cx = (x1 + x2) / 2, cy = (y1 + y2) / 2;
      var rx = Math.max(12 * sc, Math.abs(x2 - x1) / 2);
      var ry = Math.max(12 * sc, Math.abs(y2 - y1) / 2);
      ctx.beginPath(); ctx.ellipse(cx, cy, rx, ry, 0, 0, Math.PI * 2);
      ctx.fillStyle = m.color + "1c"; ctx.fill(); ctx.stroke();
      bx = cx + rx * 0.74; by = cy - ry * 0.74;
    } else if (m.tool === "box") {
      var lx = Math.min(x1, x2), ly = Math.min(y1, y2);
      var bw = Math.max(16 * sc, Math.abs(x2 - x1)), bh = Math.max(16 * sc, Math.abs(y2 - y1));
      ctx.fillStyle = m.color + "18";
      ctx.fillRect(lx, ly, bw, bh);
      ctx.strokeRect(lx, ly, bw, bh);
      bx = lx + bw; by = ly;
    } else if (m.tool === "arrow") {
      var ang = Math.atan2(y2 - y1, x2 - x1);
      var hl = 15 * sc;
      ctx.beginPath(); ctx.moveTo(x1, y1); ctx.lineTo(x2, y2); ctx.stroke();
      ctx.beginPath();
      ctx.moveTo(x2, y2);
      ctx.lineTo(x2 - hl * Math.cos(ang - 0.45), y2 - hl * Math.sin(ang - 0.45));
      ctx.lineTo(x2 - hl * Math.cos(ang + 0.45), y2 - hl * Math.sin(ang + 0.45));
      ctx.closePath(); ctx.fill();
      bx = x1; by = y1;
    } else if (m.tool === "bug") {
      var br = 18 * sc;
      drawBugIcon(ctx, x1, y1, br, m.color);
      bx = x1 + br * 0.85; by = y1 - br * 0.85;
    } else {
      ctx.beginPath(); ctx.arc(x1, y1, 8 * sc, 0, Math.PI * 2); ctx.fill();
      bx = x1 + 14 * sc; by = y1 - 14 * sc;
    }
    ctx.restore();
    bx = Math.max(16 * sc, Math.min(w - 16 * sc, bx));
    by = Math.max(16 * sc, Math.min(h - 16 * sc, by));
    drawBadge(ctx, bx, by, num, m.color, sc);
  }
'@
}
