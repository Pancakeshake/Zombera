# OrchPlaygroundAnnotatorScript.ps1 - Interactive full-workspace Image Annotator engine.
# Supports Circle, Bug Pin, Arrow, Box, and Numbered Pin tools with auto-numbering (1, 2, 3...),
# per-mark AI note editing, full-res PNG flattening, /api/chat-media upload, and chat-send
# delivery to grandplan (with attachmentIds) or any subchat thread.
# Pure DOM (zero innerHTML), zero external URLs. Windows PowerShell 5.1 only.

if (-not (Test-Path function:Get-OrchPlaygroundAnnotatorDrawJs)) { . (Join-Path $PSScriptRoot 'OrchPlaygroundAnnotatorDrawScript.ps1') }

function Get-OrchPlaygroundAnnotatorScript {
    $drawJs = Get-OrchPlaygroundAnnotatorDrawJs
    $js = @'
(function(){
  var overlay = document.getElementById("pg-annotator");
  var imgEl = document.getElementById("pg-ann-img");
  var canvas = document.getElementById("pg-ann-canvas");
  if (!overlay || !imgEl || !canvas) { return; }

  function el(tag, cls, txt){
    var n = document.createElement(tag);
    if (cls) { n.className = cls; }
    if (txt !== undefined && txt !== null) { n.textContent = String(txt); }
    return n;
  }
  function getCtrl(){
    try { if (window.__ORCH_CTRL__ && window.__ORCH_CTRL__.token) { return window.__ORCH_CTRL__; } } catch (e) { }
    return null;
  }
  function getData(){
    if (window.__orchPlaygroundData) { return window.__orchPlaygroundData; }
    try { var s = document.getElementById("usage-data"); return s ? JSON.parse(s.textContent || "{}") : {}; } catch (e) { return {}; }
  }

  var st = {
    tool: "circle",
    color: "#f87171",
    capture: null,
    sysLabel: "",
    marks: [],
    draft: null,
    hiIdx: -1
  };

  /*__ORCH_PG_ANN_DRAW_JS__*/

  var stageEl = document.getElementById("pg-ann-stage");
  function syncCanvasSize(){
    var nw = imgEl.naturalWidth, nh = imgEl.naturalHeight;
    if (stageEl && nw > 0 && nh > 0) {
      var sw = Math.max(160, stageEl.clientWidth - 28);
      var sh = Math.max(140, stageEl.clientHeight - 46);
      var k = Math.min(sw / nw, sh / nh, 2.2);
      var dw = Math.max(120, Math.round(nw * k));
      var dh = Math.max(90, Math.round(nh * k));
      imgEl.style.width = dw + "px";
      imgEl.style.height = dh + "px";
      if (canvas.width !== dw || canvas.height !== dh) { canvas.width = dw; canvas.height = dh; }
      return;
    }
    var w = imgEl.clientWidth, h = imgEl.clientHeight;
    if (w > 0 && h > 0 && (canvas.width !== w || canvas.height !== h)) { canvas.width = w; canvas.height = h; }
  }

  function redraw(){
    syncCanvasSize();
    var ctx = canvas.getContext("2d");
    if (!ctx) { return; }
    ctx.clearRect(0, 0, canvas.width, canvas.height);
    st.marks.forEach(function(m, idx){ drawMark(ctx, m, idx + 1, canvas.width, canvas.height, idx === st.hiIdx); });
    if (st.draft) { drawMark(ctx, st.draft, st.marks.length + 1, canvas.width, canvas.height, true); }
  }

  function renderNotesList(focusIndex){
    var host = document.getElementById("pg-ann-list");
    var cnt = document.getElementById("pg-ann-count");
    if (cnt) { cnt.textContent = st.marks.length + (st.marks.length === 1 ? " mark" : " marks"); }
    if (!host) { return; }
    host.textContent = "";
    if (!st.marks.length) {
      host.appendChild(el("div", "pg-job-sub", "Circle an area or stamp a Bug pin on the image to add numbered AI callouts."));
      return;
    }
    var kindLabels = { circle:"Circle", bug:"Bug", arrow:"Arrow", box:"Box", pin:"Pin" };
    st.marks.forEach(function(m, idx){
      var item = el("div", "pg-ann-item" + (idx === st.hiIdx ? " is-hi" : ""));
      var hd = el("div", "pg-ann-item-head");
      var num = el("span", "pg-ann-num", String(idx + 1)); num.style.background = m.color;
      hd.appendChild(num);
      hd.appendChild(el("span", "pg-ann-kind", kindLabels[m.tool] || m.tool));
      var px = Math.round(((m.x1 + m.x2) / 2) * 100), py = Math.round(((m.y1 + m.y2) / 2) * 100);
      hd.appendChild(el("span", "pg-ann-pos", px + "%, " + py + "%"));
      var del = el("button", "pg-ann-del", "\u00d7"); del.type = "button"; del.title = "Remove mark";
      del.addEventListener("click", function(){ st.marks.splice(idx, 1); st.hiIdx = -1; redraw(); renderNotesList(-1); });
      hd.appendChild(del);
      item.appendChild(hd);
      var ta = el("textarea", "pg-ann-note");
      ta.placeholder = "Tell the AI what to fix or check at #" + (idx + 1) + "...";
      ta.value = m.note || "";
      ta.addEventListener("input", function(){ m.note = ta.value; });
      item.addEventListener("mouseenter", function(){ st.hiIdx = idx; redraw(); });
      item.addEventListener("mouseleave", function(){ st.hiIdx = -1; redraw(); });
      item.appendChild(ta);
      host.appendChild(item);
      if (idx === focusIndex) { window.setTimeout(function(){ ta.focus(); }, 20); }
    });
  }

  function populateThreads(preferred, sysLabel){
    var sel = document.getElementById("pg-ann-thread");
    if (!sel) { return; }
    sel.textContent = "";
    var d = getData();
    var names = [], seen = {};
    var activeRows = [];
    ((d.chat && d.chat.sidebar) || []).forEach(function(g){
      var rows = Array.isArray(g && g.rows) ? g.rows : (g && g.name ? [g] : []);
      rows.forEach(function(r){
        if (r && r.name && !r.isArchived && !r.readOnly) { activeRows.push(r); }
      });
    });
    if ((!preferred || preferred === "grandplan") && sysLabel && sysLabel !== "all") {
      var sysKey = String(sysLabel).toLowerCase();
      for (var i = 0; i < activeRows.length; i++) {
        var nm = String(activeRows[i].name || ""), tt = String(activeRows[i].title || "");
        if (nm !== "grandplan" && (nm + " " + tt).toLowerCase().indexOf(sysKey) >= 0) { preferred = nm; break; }
      }
    }
    function addOpt(name, label){
      if (!name || seen[name]) { return; }
      seen[name] = true; names.push({ name: name, label: label || name });
    }
    if (preferred && preferred !== "grandplan" && preferred !== "orch-dev") { addOpt(preferred, preferred + " (relevant chat)"); }
    if (preferred === "orch-dev") { addOpt("orch-dev", "orch-dev (Orchestrator Dev \u00b7 Antigravity)"); }
    addOpt("grandplan", "grandplan (Grand Orchestrator + image attachment)");
    addOpt("orch-dev", "orch-dev (Orchestrator Dev \u00b7 Antigravity)");
    activeRows.forEach(function(r){ addOpt(r.name, String(r.title || r.name).slice(0, 44)); });
    names.slice(0, 24).forEach(function(o){
      var opt = el("option", "", o.label); opt.value = o.name;
      if (o.name === (preferred || "grandplan")) { opt.selected = true; }
      sel.appendChild(opt);
    });
  }

  function buildFlattenedCanvas(){
    var nw = imgEl.naturalWidth || canvas.width || 1280;
    var nh = imgEl.naturalHeight || canvas.height || 720;
    var maxW = 1920;
    var ratio = nw > maxW ? (maxW / nw) : 1;
    var fw = Math.round(nw * ratio), fh = Math.round(nh * ratio);
    var out = document.createElement("canvas");
    out.width = fw; out.height = fh;
    var ctx = out.getContext("2d");
    ctx.drawImage(imgEl, 0, 0, fw, fh);
    st.marks.forEach(function(m, idx){ drawMark(ctx, m, idx + 1, fw, fh, false); });
    return out;
  }

  function buildPromptText(){
    var capName = (st.capture && st.capture.name) ? st.capture.name : "capture.png";
    var header = (st.capture && st.capture.orchUi)
      ? ("[Orchestrator UI Bug: " + (st.capture.tabLabel || capName) + " | " + (st.capture.hash || "") + " | " + (st.capture.theme || "dark") + " | " + (st.capture.viewport || "") + "]")
      : ("[Annotated capture: " + capName + (st.sysLabel ? (" (" + st.sysLabel + ")") : "") + "]");
    var lines = [header];
    st.marks.forEach(function(m, idx){
      var px = Math.round(((m.x1 + m.x2) / 2) * 100), py = Math.round(((m.y1 + m.y2) / 2) * 100);
      var lbl = m.tool.charAt(0).toUpperCase() + m.tool.slice(1);
      var note = String(m.note || "").trim();
      lines.push("#" + (idx + 1) + " [" + lbl + " @ " + px + "%, " + py + "%]: " + (note || "(marked on image)"));
    });
    var overall = document.getElementById("pg-ann-overall");
    var extra = overall ? String(overall.value || "").trim() : "";
    if (extra) { lines.push("Note: " + extra); }
    return lines.join("\n");
  }

  function sendAnnotated(){
    var statusEl = document.getElementById("pg-ann-status");
    var sendBtn = document.getElementById("pg-ann-send");
    var ctrl = getCtrl();
    if (!ctrl || !ctrl.token) {
      if (statusEl) { statusEl.className = "pg-ins-status err"; statusEl.textContent = "Start orch serve to upload and send marked images."; }
      return;
    }
    var threadSel = document.getElementById("pg-ann-thread");
    var routeSel = document.getElementById("pg-ann-route");
    var target = (threadSel && threadSel.value) ? threadSel.value : "grandplan";
    var route = (routeSel && routeSel.value) ? routeSel.value : "auto";
    if (sendBtn) { sendBtn.disabled = true; }
    if (statusEl) { statusEl.className = "pg-ins-status"; statusEl.textContent = "Rendering & uploading annotated image..."; }

    try {
      var flat = buildFlattenedCanvas();
      var dataUrl = flat.toDataURL("image/png");
      var mime = "image/png", ext = "png";
      var b64 = dataUrl.split(",")[1] || "";
      if (b64.length * 0.75 > 3800000) {
        dataUrl = flat.toDataURL("image/jpeg", 0.9);
        mime = "image/jpeg"; ext = "jpg";
        b64 = dataUrl.split(",")[1] || "";
      }
      var stem = String((st.capture && st.capture.name) || "capture").replace(/\.[^.]+$/, "").replace(/[^A-Za-z0-9._-]/g, "_").slice(0, 60);
      var uploadName = "annotated-" + stem + "." + ext;
      fetch("/api/chat-media", {
        method: "POST",
        headers: { "Content-Type": "application/json", "X-Orch-Token": ctrl.token },
        body: JSON.stringify({ name: uploadName, mime: mime, data: b64 })
      }).then(function(r){ return r.json().then(function(j){ return { ok: r.ok && j && j.ok, data: j }; }); })
        .then(function(up){
          if (!up.ok || !up.data.media || !up.data.media.id) {
            throw new Error((up.data && up.data.error) || "Image upload failed");
          }
          var mediaId = String(up.data.media.id);
          if (st.capture && typeof st.capture.onApply === "function") {
            var notes = st.marks.map(function(m, idx){
              var px = Math.round(((m.x1 + m.x2) / 2) * 100), py = Math.round(((m.y1 + m.y2) / 2) * 100);
              return "#" + (idx + 1) + " [" + m.tool + " @ " + px + "%, " + py + "%]: " + (String(m.note || "").trim() || "(marked)");
            });
            var ovEl = document.getElementById("pg-ann-overall");
            if (ovEl && ovEl.value.trim()) { notes.push("Note: " + ovEl.value.trim()); }
            st.capture.onApply({ id: mediaId, url: "/media/" + mediaId, diskPath: "artifacts/orch/media/chat/blobs/" + mediaId + "." + ext, name: uploadName, notes: notes, markCount: st.marks.length });
            if (sendBtn) { sendBtn.disabled = false; }
            closeAnn();
            return { ok: true, appliedToPrompt: true };
          }
          var text = buildPromptText();
          var payload = { action: "chat-send", name: target, text: text, route: route };
          if (target === "grandplan") { payload.attachmentIds = [mediaId]; }
          else { payload.text = text + "\nAnnotated image: A:\\Zombera\\artifacts\\orch\\media\\chat\\blobs\\" + mediaId + "." + ext + " (/media/" + mediaId + ")"; }
          if (statusEl) { statusEl.textContent = "Sending to " + target + "..."; }
          return fetch("/api/action", {
            method: "POST",
            headers: { "Content-Type": "application/json", "X-Orch-Token": ctrl.token },
            body: JSON.stringify(payload)
          }).then(function(r){ return r.json().then(function(j){ return { ok: r.ok && j && j.ok !== false, data: j, mediaId: mediaId }; }); });
        }).then(function(res){
          if (res && res.appliedToPrompt) { return; }
          if (sendBtn) { sendBtn.disabled = false; }
          if (!res.ok) { throw new Error((res.data && (res.data.error || res.data.message)) || "chat-send failed"); }
          if (statusEl) { statusEl.className = "pg-ins-status ok"; statusEl.textContent = "Sent annotated image + " + st.marks.length + " mark(s) to " + target + "!"; }
          window.setTimeout(closeAnn, 650);
        }).catch(function(err){
          if (sendBtn) { sendBtn.disabled = false; }
          if (statusEl) { statusEl.className = "pg-ins-status err"; statusEl.textContent = String(err && err.message || err); }
        });
    } catch (err) {
      if (sendBtn) { sendBtn.disabled = false; }
      if (statusEl) { statusEl.className = "pg-ins-status err"; statusEl.textContent = "Canvas export failed: " + String(err && err.message || err); }
    }
  }

  /* Pointer Drawing on Canvas */
  function relPos(ev){
    var r = canvas.getBoundingClientRect();
    return {
      x: Math.max(0, Math.min(1, (ev.clientX - r.left) / Math.max(1, r.width))),
      y: Math.max(0, Math.min(1, (ev.clientY - r.top) / Math.max(1, r.height)))
    };
  }
  canvas.addEventListener("pointerdown", function(ev){
    if (ev.button !== 0) { return; }
    ev.stopPropagation();
    try { canvas.setPointerCapture(ev.pointerId); } catch (e) { }
    var p = relPos(ev);
    if (st.tool === "bug" || st.tool === "pin") {
      st.marks.push({ tool: st.tool, color: st.color, x1: p.x, y1: p.y, x2: p.x, y2: p.y, note: "" });
      redraw(); renderNotesList(st.marks.length - 1);
      return;
    }
    st.draft = { tool: st.tool, color: st.color, x1: p.x, y1: p.y, x2: p.x, y2: p.y, note: "" };
    redraw();
  });
  canvas.addEventListener("pointermove", function(ev){
    if (!st.draft) { return; }
    var p = relPos(ev);
    st.draft.x2 = p.x; st.draft.y2 = p.y;
    redraw();
  });
  canvas.addEventListener("pointerup", function(){
    if (!st.draft) { return; }
    var d = st.draft; st.draft = null;
    if (Math.hypot(d.x2 - d.x1, d.y2 - d.y1) < 0.015) {
      if (d.tool === "arrow") {
        d.x2 = Math.min(0.96, d.x1 + 0.09); d.y2 = Math.max(0.04, d.y1 - 0.07);
      } else {
        var cx = d.x1, cy = d.y1;
        d.x1 = Math.max(0.02, cx - 0.055); d.y1 = Math.max(0.02, cy - 0.055);
        d.x2 = Math.min(0.98, cx + 0.055); d.y2 = Math.min(0.98, cy + 0.055);
      }
    }
    st.marks.push(d);
    redraw(); renderNotesList(st.marks.length - 1);
  });

  /* Toolbar & Modal Controls */
  var toolsHost = document.getElementById("pg-ann-tools");
  if (toolsHost) {
    toolsHost.querySelectorAll("[data-ann-tool]").forEach(function(b){
      b.addEventListener("click", function(){
        st.tool = b.getAttribute("data-ann-tool") || "circle";
        toolsHost.querySelectorAll("[data-ann-tool]").forEach(function(x){ x.setAttribute("aria-pressed", x === b ? "true" : "false"); });
      });
    });
  }
  var colHost = document.getElementById("pg-ann-colors");
  if (colHost) {
    colHost.querySelectorAll("[data-ann-color]").forEach(function(b){
      b.addEventListener("click", function(){
        st.color = b.getAttribute("data-ann-color") || "#f87171";
        colHost.querySelectorAll("[data-ann-color]").forEach(function(x){ x.setAttribute("aria-pressed", x === b ? "true" : "false"); });
      });
    });
  }
  var undoBtn = document.getElementById("pg-ann-undo");
  if (undoBtn) { undoBtn.addEventListener("click", function(){ if (st.marks.length) { st.marks.pop(); redraw(); renderNotesList(-1); } }); }
  var clrBtn = document.getElementById("pg-ann-clear");
  if (clrBtn) { clrBtn.addEventListener("click", function(){ st.marks = []; redraw(); renderNotesList(-1); }); }
  var closeBtn = document.getElementById("pg-ann-close");
  var backBtn = document.getElementById("pg-ann-back");
  var expandBtn = document.getElementById("pg-ann-expand");
  var homeParent = overlay.parentNode;
  function setFullPageMode(full){
    overlay.classList.toggle("is-fullscreen", full);
    overlay.classList.toggle("is-docked", !full);
    if (full && document.body && overlay.parentNode !== document.body) {
      document.body.appendChild(overlay);
    } else if (!full && homeParent && overlay.parentNode !== homeParent) {
      homeParent.appendChild(overlay);
    }
    if (document.body) { document.body.classList.toggle("pg-ann-open", full && !overlay.hidden); }
    if (expandBtn) { expandBtn.textContent = full ? "\u2199 Dock to Tree" : "\u26f6 Full Page"; }
  }
  function closeAnn(){
    overlay.hidden = true;
    overlay.classList.remove("is-fullscreen", "is-docked");
    if (document.body) { document.body.classList.remove("pg-ann-open"); }
    if (homeParent && overlay.parentNode !== homeParent) { homeParent.appendChild(overlay); }
    st.draft = null;
  }
  if (closeBtn) { closeBtn.addEventListener("click", closeAnn); }
  if (backBtn) { backBtn.addEventListener("click", closeAnn); }
  if (expandBtn) {
    expandBtn.addEventListener("click", function(){
      setFullPageMode(overlay.classList.contains("is-docked"));
      window.setTimeout(redraw, 30);
    });
  }
  overlay.addEventListener("pointerdown", function(ev){ ev.stopPropagation(); });
  overlay.addEventListener("wheel", function(ev){ ev.stopPropagation(); }, { passive: true });
  var sendBtn = document.getElementById("pg-ann-send");
  if (sendBtn) { sendBtn.addEventListener("click", sendAnnotated); }
  function buildCopyListText(){
    var lines = st.marks.map(function(m, idx){
      var note = String(m.note || "").trim();
      var lbl = m.tool.charAt(0).toUpperCase() + m.tool.slice(1);
      return (idx + 1) + ". " + (note || ("(" + lbl + " mark)"));
    });
    var overall = document.getElementById("pg-ann-overall");
    var extra = overall ? String(overall.value || "").trim() : "";
    if (extra) { lines.push(extra); }
    return lines.join("\n");
  }
  function copyAnnotatedImage(){
    var statusEl = document.getElementById("pg-ann-status");
    var flat = buildFlattenedCanvas();
    var listText = buildCopyListText();
    function showCopied(msg){
      if (statusEl) { statusEl.className = "pg-ins-status ok"; statusEl.textContent = msg; }
      if (copyBtn) {
        copyBtn.textContent = "Copied \u2713";
        window.setTimeout(function(){ copyBtn.textContent = "Copy Annotated Image"; }, 1600);
      }
    }
    function fallbackDownload(reason){
      var a = document.createElement("a");
      a.download = "annotated-" + String((st.capture && st.capture.name) || "capture.png").replace(/\.[^.]+$/, "") + ".png";
      a.href = flat.toDataURL("image/png");
      a.click();
      if (statusEl) { statusEl.className = "pg-ins-status"; statusEl.textContent = reason + " Downloaded PNG instead."; }
    }
    if (!navigator.clipboard || typeof navigator.clipboard.write !== "function" || typeof window.ClipboardItem !== "function") {
      fallbackDownload("Clipboard image copy requires localhost/HTTPS.");
      return;
    }
    flat.toBlob(function(blob){
      if (!blob) { fallbackDownload("Could not encode PNG blob."); return; }
      var itemData = { "image/png": blob };
      if (listText) { itemData["text/plain"] = new Blob([listText], { type: "text/plain" }); }
      navigator.clipboard.write([new window.ClipboardItem(itemData)]).then(function(){
        showCopied(listText
          ? ("Copied annotated image + numbered list (" + st.marks.length + " mark" + (st.marks.length === 1 ? "" : "s") + ") to clipboard.")
          : "Copied annotated image to clipboard (Ctrl+V to paste).");
      }).catch(function(){
        if (!listText) { fallbackDownload("Clipboard permission unavailable."); return; }
        navigator.clipboard.write([new window.ClipboardItem({ "image/png": blob })]).then(function(){
          showCopied("Copied annotated image to clipboard (browser skipped text+image together).");
        }).catch(function(){ fallbackDownload("Clipboard permission unavailable."); });
      });
    }, "image/png");
  }
  var copyBtn = document.getElementById("pg-ann-copy");
  if (copyBtn) { copyBtn.addEventListener("click", copyAnnotatedImage); }
  var copyListBtn = document.getElementById("pg-ann-copy-list");
  if (copyListBtn) {
    copyListBtn.addEventListener("click", function(){
      var statusEl = document.getElementById("pg-ann-status");
      var txt = buildCopyListText();
      if (!txt) {
        if (statusEl) { statusEl.className = "pg-ins-status"; statusEl.textContent = "Add a mark or note first to copy the list."; }
        return;
      }
      if (navigator.clipboard && typeof navigator.clipboard.writeText === "function") {
        navigator.clipboard.writeText(txt).then(function(){
          if (statusEl) { statusEl.className = "pg-ins-status ok"; statusEl.textContent = "Copied numbered list (" + st.marks.length + " mark" + (st.marks.length === 1 ? "" : "s") + ") to clipboard."; }
          copyListBtn.textContent = "Copied \u2713";
          window.setTimeout(function(){ copyListBtn.textContent = "Copy List"; }, 1400);
        }).catch(function(){
          if (statusEl) { statusEl.className = "pg-ins-status err"; statusEl.textContent = "Could not access clipboard."; }
        });
      }
    });
  }

  imgEl.addEventListener("load", redraw);
  if (typeof window.ResizeObserver === "function" && stageEl) {
    try { new window.ResizeObserver(function(){ if (!overlay.hidden) { redraw(); } }).observe(stageEl); } catch (e) { }
  }
  window.addEventListener("resize", function(){ if (!overlay.hidden) { redraw(); } });
  document.addEventListener("keydown", function(ev){
    if (overlay.hidden) { return; }
    if (ev.key === "Escape") { ev.preventDefault(); closeAnn(); return; }
    var tag = String((ev.target && ev.target.tagName) || "").toUpperCase();
    if (tag === "INPUT" || tag === "TEXTAREA" || tag === "SELECT") { return; }
    if ((ev.ctrlKey || ev.metaKey) && ev.key.toLowerCase() === "z") { ev.preventDefault(); if (st.marks.length) { st.marks.pop(); redraw(); renderNotesList(-1); } }
    var keyMap = { "1":"circle", "2":"bug", "3":"arrow", "4":"box", "5":"pin" };
    if (keyMap[ev.key] && toolsHost) {
      var btn = toolsHost.querySelector('[data-ann-tool="' + keyMap[ev.key] + '"]');
      if (btn) { btn.click(); }
    }
  });

  window.__orchPlaygroundCloseAnnotate = closeAnn;
  window.__orchPlaygroundIsAnnotating = function(){ return !overlay.hidden; };
  window.__orchPlaygroundAnnotate = function(capture, sysLabel){
    if (!capture || !capture.url) { return; }
    st.capture = capture; st.sysLabel = sysLabel || ""; st.marks = []; st.draft = null; st.hiIdx = -1;
    var ins = document.getElementById("pg-inspector");
    if (ins) { ins.hidden = true; }
    var fn = document.getElementById("pg-ann-filename"), sy = document.getElementById("pg-ann-sys");
    var ov = document.getElementById("pg-ann-overall"), stEl = document.getElementById("pg-ann-status");
    var rt = document.getElementById("pg-ann-route");
    if (fn) { fn.textContent = capture.name || "capture.png"; }
    if (sy) { sy.textContent = sysLabel || ""; }
    if (ov) { ov.value = ""; }
    if (stEl) { stEl.className = "pg-ins-status"; stEl.textContent = ""; }
    if (backBtn) { backBtn.textContent = capture.onApply ? "\u2190 Back to Prompt" : (capture.orchUi ? "\u2190 Back" : "\u2190 Workflow"); }
    if (sendBtn) { sendBtn.textContent = capture.onApply ? "Apply Marks to Prompt" : "Send Annotated to AI"; }
    if (expandBtn) { expandBtn.hidden = !!(capture.orchUi || capture.onApply); }
    populateThreads(capture.thread || "grandplan", sysLabel);
    if (rt) { rt.value = capture.route || ((capture.thread === "orch-dev") ? "antigravity" : "auto"); }
    imgEl.src = capture.url;
    overlay.hidden = false;
    setFullPageMode(true);
    renderNotesList(-1);
    window.setTimeout(redraw, 40);
  };
})();
'@
    return $js.Replace('/*__ORCH_PG_ANN_DRAW_JS__*/', $drawJs)
}
