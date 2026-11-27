# OrchPlaygroundPrototypeScript.ps1 - Client controller for the Codex Prototype Generation chat skill.
# Handles screenshot paste/drop/browse, async POST /api/prototypes, live SSE updates, canvas cards,
# and Inspector live preview + Codex result reader. Pure DOM nodes only, zero external URLs.

function Get-OrchPlaygroundPrototypeScript {
@'
(function(){
  "use strict";
  var pState = {
    items: [],
    codexAvailable: true,
    runningCount: 0,
    imageData: "",
    imageName: "",
    imageMime: ""
  };

  function el(tag, cls, txt){
    var n = document.createElement(tag);
    if (cls) { n.className = cls; }
    if (txt !== undefined && txt !== null) { n.textContent = String(txt); }
    return n;
  }
  function getToken(){
    try { if (window.__ORCH_CTRL__ && window.__ORCH_CTRL__.token) { return String(window.__ORCH_CTRL__.token); } } catch (e) { }
    return "";
  }
  function relTime(iso){
    if (!iso) { return ""; }
    var ms = Date.parse(iso);
    if (!isFinite(ms)) { return ""; }
    var m = Math.max(0, Math.round((Date.now() - ms) / 60000));
    if (m < 1) { return "just now"; }
    if (m < 60) { return m + "m ago"; }
    return Math.round(m / 60) + "h ago";
  }

  function fetchPrototypes(){
    var tok = getToken();
    if (!tok) { return Promise.resolve(); }
    return fetch("/api/prototypes?limit=24", { cache: "no-store", headers: { "X-Orch-Token": tok } })
      .then(function(r){ return r.ok ? r.json() : null; })
      .then(function(j){
        if (!j || !j.ok) { return; }
        pState.items = Array.isArray(j.items) ? j.items : [];
        pState.codexAvailable = !!j.codexAvailable;
        pState.runningCount = Number(j.runningCount || 0);
        var btn = document.getElementById("pg-proto-btn");
        if (btn) {
          btn.disabled = !tok;
          btn.textContent = pState.runningCount > 0 ? ("\u2726 Prototype (" + pState.runningCount + " running)") : "\u2726 Prototype";
        }
        if (typeof window.__orchPlaygroundRefresh === "function") { window.__orchPlaygroundRefresh(); }
      })
      .catch(function(){ });
  }

  function clearAttachedImage(){
    pState.imageData = ""; pState.imageName = ""; pState.imageMime = "";
    var thumb = document.getElementById("pg-pt-thumb");
    var hint = document.getElementById("pg-pt-drop-hint");
    var rm = document.getElementById("pg-pt-clear-img");
    var fi = document.getElementById("pg-pt-file");
    if (thumb) { thumb.hidden = true; thumb.removeAttribute("src"); }
    if (hint) { hint.hidden = false; }
    if (rm) { rm.hidden = true; }
    if (fi) { fi.value = ""; }
  }

  function attachImageFile(file){
    if (!file || !file.type || file.type.indexOf("image/") !== 0) { return; }
    var st = document.getElementById("pg-pt-status");
    if (file.size > 12 * 1024 * 1024) {
      if (st) { st.className = "pg-ins-status err"; st.textContent = "Screenshot exceeds 12 MB limit."; }
      return;
    }
    var reader = new FileReader();
    reader.onload = function(){
      pState.imageData = String(reader.result || "");
      pState.imageName = file.name || "screenshot.png";
      pState.imageMime = file.type || "image/png";
      var thumb = document.getElementById("pg-pt-thumb");
      var hint = document.getElementById("pg-pt-drop-hint");
      var rm = document.getElementById("pg-pt-clear-img");
      if (thumb) { thumb.src = pState.imageData; thumb.hidden = false; }
      if (hint) { hint.hidden = true; }
      if (rm) { rm.hidden = false; }
      if (st) { st.className = "pg-ins-status ok"; st.textContent = "Attached " + pState.imageName + " (" + Math.round(file.size / 1024) + " KB)"; }
    };
    reader.readAsDataURL(file);
  }

  function openComposer(prefillDesc, areaId){
    var dlg = document.getElementById("pg-proto-composer");
    if (!dlg) { return; }
    var areaSel = document.getElementById("pg-pt-area");
    var desc = document.getElementById("pg-pt-desc");
    var st = document.getElementById("pg-pt-status");
    if (areaSel && areaId) { areaSel.value = areaId; }
    if (desc && prefillDesc) { desc.value = prefillDesc; }
    if (st) { st.className = "pg-ins-status"; st.textContent = pState.codexAvailable ? "Codex CLI ready (gpt-6.2-astra)" : "Codex CLI not detected"; }
    dlg.hidden = false;
    if (desc) { desc.focus(); }
  }

  function closeComposer(){
    var dlg = document.getElementById("pg-proto-composer");
    if (dlg) { dlg.hidden = true; }
  }

  function submitPrototype(){
    var tok = getToken();
    var desc = document.getElementById("pg-pt-desc");
    var title = document.getElementById("pg-pt-title");
    var kind = document.getElementById("pg-pt-kind");
    var area = document.getElementById("pg-pt-area");
    var effort = document.getElementById("pg-pt-effort");
    var st = document.getElementById("pg-pt-status");
    var btn = document.getElementById("pg-pt-submit");
    if (!desc || !st) { return; }
    var dTxt = String(desc.value || "").trim();
    if (!dTxt) { st.className = "pg-ins-status err"; st.textContent = "Enter a description for Codex."; desc.focus(); return; }
    if (!tok) { st.className = "pg-ins-status err"; st.textContent = "Open via Hub to run Codex prototypes."; return; }
    if (btn) { btn.disabled = true; }
    st.className = "pg-ins-status"; st.textContent = "Sending screenshot & brief to Codex...";
    fetch("/api/prototypes", {
      method: "POST",
      headers: { "Content-Type": "application/json", "X-Orch-Token": tok },
      body: JSON.stringify({
        title: title ? String(title.value || "").trim() : "",
        description: dTxt,
        kind: kind ? kind.value : "html-ui",
        area: area ? area.value : "all",
        effort: effort ? effort.value : "high",
        imageData: pState.imageData || null,
        imageName: pState.imageName || null,
        imageMime: pState.imageMime || null
      })
    }).then(function(r){ return r.json().then(function(j){ return { ok: r.ok && j && j.ok !== false, data: j || {} }; }); })
      .then(function(res){
        if (btn) { btn.disabled = false; }
        if (!res.ok) { st.className = "pg-ins-status err"; st.textContent = res.data.error || "Could not start Codex."; return; }
        desc.value = "";
        if (title) { title.value = ""; }
        clearAttachedImage();
        closeComposer();
        fetchPrototypes();
      }).catch(function(err){
        if (btn) { btn.disabled = false; }
        st.className = "pg-ins-status err"; st.textContent = String(err);
      });
  }

  function injectNodes(nodes, edges, leadNode, sys, pgState){
    var target = sys ? String(sys.id || "all") : "all";
    var matching = pState.items.filter(function(it){
      return target === "all" || it.area === target || it.area === "all";
    }).slice(0, 4);
    if (!matching.length) { return; }
    var c4X = 1184, y = 82;
    nodes.forEach(function(n){ if (n.col === 4) { var b = (n.y || 0) + (n.h || 150) + 22; if (b > y) { y = b; } } });
    matching.forEach(function(it){
      var cls = it.status === "completed" ? " ready" : (it.status === "failed" ? " failed" : "");
      var nd = {
        id: "proto:" + it.id,
        protoId: it.id,
        col: 4,
        x: c4X,
        y: y,
        w: 274,
        h: it.hasImage ? 196 : 138,
        kind: "codex-prototype",
        bucket: it.status === "running" ? "running" : "capture",
        tone: "tone-proto" + cls,
        icon: "codex",
        brand: "Codex Prototype",
        title: it.title || "Prototype",
        statusText: it.status === "running" ? ("Codex building (" + (it.elapsedSec || 0) + "s)") : (it.status === "completed" ? "Ready \u00b7 " + (it.outputFiles ? it.outputFiles.length : 0) + " files" : "Failed"),
        statusClass: it.status === "running" ? "running" : (it.status === "completed" ? "review" : "failed"),
        summary: it.status === "completed" ? (it.codexResult || it.description) : it.description,
        sysId: it.area || "all",
        proto: it
      };
      nodes.push(nd);
      if (leadNode) {
        edges.push({ from: leadNode, to: nd, color: it.status === "completed" ? "#34d399" : "#f59e0b", marker: it.status === "completed" ? "pg-arr-green" : "pg-arr-amber", active: it.status === "running", dashed: true });
      }
      y += nd.h + 22;
    });
  }

  function renderCard(nd, pgState, cbs){
    var it = nd.proto || {};
    var card = el("div", "pg-node " + (nd.tone || "tone-proto"));
    if (pgState.selectedId === nd.id) { card.classList.add("selected"); }
    card.style.left = Math.round(nd.x) + "px";
    card.style.top = Math.round(nd.y) + "px";
    card.style.width = nd.w + "px";
    card.style.minHeight = nd.h + "px";
    card.setAttribute("tabindex", "0");
    card.setAttribute("data-pg-node", nd.id);

    var head = el("div", "pg-node-head");
    var left = el("div", "pg-node-brand");
    left.appendChild(el("span", "pg-note-tag " + (it.status === "completed" ? "idea" : (it.status === "failed" ? "blocker" : "handoff")), "CODEX PROTO"));
    left.appendChild(el("span", "pg-note-area-pill", it.kind || "html-ui"));
    head.appendChild(left);
    head.appendChild(el("span", "pg-note-row-top", relTime(it.completedUtc || it.createdUtc)));
    card.appendChild(head);

    if (it.hasImage && it.inputImageUrl) {
      var im = el("img", "pg-proto-thumb");
      im.src = it.inputImageUrl; im.alt = it.title || "Input screenshot"; im.loading = "lazy";
      card.appendChild(im);
    }
    card.appendChild(el("div", "pg-node-title", it.title || "Prototype"));
    var st = el("div", "pg-node-status " + (nd.statusClass || "review"));
    st.appendChild(el("span", "dot"));
    st.appendChild(el("span", "", nd.statusText));
    card.appendChild(st);
    card.appendChild(el("div", "pg-node-box", String(nd.summary || "").slice(0, 140)));

    var pick = function(){ if (cbs.wasDragged && cbs.wasDragged()) { return; } cbs.onSelectNode(nd); };
    card.addEventListener("click", pick);
    card.addEventListener("keydown", function(ev){ if (ev.key === "Enter" || ev.key === " ") { ev.preventDefault(); cbs.onSelectNode(nd); } });
    return card;
  }

  function renderInspector(nd, pgState, aside, titleEl, iconEl, body){
    var live = pState.items.filter(function(x){ return x.id === nd.protoId; })[0] || nd.proto;
    if (!live) { aside.hidden = true; return; }
    aside.hidden = false;
    if (titleEl) { titleEl.textContent = live.title || "Codex Prototype"; }
    if (iconEl) { iconEl.textContent = ""; iconEl.appendChild(el("span", "pg-note-tag handoff", "CODEX")); }
    body.textContent = "";

    var stPill = el("div", "pg-node-status " + (live.status === "running" ? "running" : (live.status === "completed" ? "review" : "failed")));
    stPill.appendChild(el("span", "dot"));
    stPill.appendChild(el("span", "", live.status === "running"
      ? ("Codex is building your prototype (" + (live.elapsedSec || 0) + "s)...")
      : (live.status === "completed" ? ("Completed in " + (live.elapsedSec || 1) + "s \u00b7 " + (live.model || "codex")) : ("Failed: " + (live.error || "error")))));
    body.appendChild(stPill);

    if (live.hasPreviewHtml && live.previewUrl) {
      body.appendChild(el("div", "pg-rail-label", "Live Codex Prototype Preview"));
      var fr = el("iframe", "pg-proto-frame");
      fr.src = live.previewUrl;
      fr.setAttribute("sandbox", "allow-scripts");
      fr.title = live.title || "Prototype preview";
      body.appendChild(fr);
    }

    var acts = el("div", "pg-ins-actions");
    if (live.hasPreviewHtml && live.previewUrl) {
      var openBtn = el("button", "pg-cmd-send", "Open Full Preview");
      openBtn.type = "button";
      openBtn.addEventListener("click", function(){ window.open(live.previewUrl, "_blank", "noopener"); });
      acts.appendChild(openBtn);
    }
    var shareBtn = el("button", "btn", "Share as Area Note");
    shareBtn.type = "button"; shareBtn.disabled = !pgState.canAct;
    var stLine = el("div", "pg-ins-status");
    shareBtn.addEventListener("click", function(){
      var tok = getToken();
      if (!tok) { return; }
      var msg = "Codex prototype ready: " + live.title + (live.previewUrl ? (" (" + live.previewUrl + ")") : "") + "\n" + String(live.codexResult || live.description).slice(0, 400);
      fetch("/api/flow-notes", {
        method: "POST",
        headers: { "Content-Type": "application/json", "X-Orch-Token": tok },
        body: JSON.stringify({ area: live.area || "all", kind: "idea", text: msg })
      }).then(function(r){ return r.json(); }).then(function(j){
        stLine.className = "pg-ins-status " + (j && j.ok ? "ok" : "err");
        stLine.textContent = j && j.ok ? "Posted to Area Notes." : "Could not share.";
        if (j && j.ok && window.__orchFlowNotesSync) { window.__orchFlowNotesSync(); }
      });
    });
    acts.appendChild(shareBtn);

    if (live.status !== "running") {
      var delBtn = el("button", "btn pg-btn-danger", "Delete");
      delBtn.type = "button"; delBtn.disabled = !pgState.canAct;
      delBtn.addEventListener("click", function(){
        var tok = getToken();
        if (!tok) { return; }
        fetch("/api/prototypes/" + encodeURIComponent(live.id), { method: "DELETE", headers: { "X-Orch-Token": tok } })
          .then(function(r){ if (r.ok) { pgState.selectedId = null; fetchPrototypes(); } });
      });
      acts.appendChild(delBtn);
    }
    body.appendChild(acts);
    body.appendChild(stLine);

    if (live.codexResult) {
      body.appendChild(el("div", "pg-rail-label", "Codex Result"));
      body.appendChild(el("div", "pg-proto-result", live.codexResult));
    }

    if (Array.isArray(live.outputFiles) && live.outputFiles.length) {
      body.appendChild(el("div", "pg-rail-label", "Generated Files (" + live.outputFiles.length + ")"));
      var fl = el("div", "pg-proto-files");
      live.outputFiles.forEach(function(f){
        var a = el("a", "pg-proto-file", f);
        a.href = "/api/prototypes/" + encodeURIComponent(live.id) + "/preview/" + encodeURI(f);
        a.target = "_blank"; a.rel = "noopener";
        fl.appendChild(a);
      });
      body.appendChild(fl);
    }

    if (live.hasImage && live.inputImageUrl) {
      body.appendChild(el("div", "pg-rail-label", "Input Screenshot"));
      var im = el("img", "pg-ins-img");
      im.src = live.inputImageUrl; im.alt = "Input screenshot";
      body.appendChild(im);
    }
    body.appendChild(el("div", "pg-rail-label", "Original Request (" + (live.author || "User") + ")"));
    body.appendChild(el("div", "pg-node-box", live.description || ""));
  }

  function bindUi(){
    var openBtn = document.getElementById("pg-proto-btn");
    if (openBtn) {
      openBtn.addEventListener("click", function(){
        var ws = document.getElementById("pg-workspace");
        openComposer("", ws ? (ws.getAttribute("data-pg-sys") || "all") : "all");
      });
    }
    var closeBtn = document.getElementById("pg-pt-close"), cancelBtn = document.getElementById("pg-pt-cancel");
    if (closeBtn) { closeBtn.addEventListener("click", closeComposer); }
    if (cancelBtn) { cancelBtn.addEventListener("click", closeComposer); }
    var subBtn = document.getElementById("pg-pt-submit");
    if (subBtn) { subBtn.addEventListener("click", submitPrototype); }

    var desc = document.getElementById("pg-pt-desc");
    if (desc) {
      desc.addEventListener("keydown", function(ev){
        if ((ev.ctrlKey || ev.metaKey) && ev.key === "Enter") { ev.preventDefault(); submitPrototype(); }
        else if (ev.key === "Escape") { closeComposer(); }
      });
    }
    var drop = document.getElementById("pg-pt-drop"), fileIn = document.getElementById("pg-pt-file"), browse = document.getElementById("pg-pt-browse"), rm = document.getElementById("pg-pt-clear-img");
    if (browse && fileIn) { browse.addEventListener("click", function(ev){ ev.stopPropagation(); fileIn.click(); }); }
    if (drop && fileIn) {
      drop.addEventListener("click", function(){ fileIn.click(); });
      drop.addEventListener("dragover", function(ev){ ev.preventDefault(); drop.classList.add("over"); });
      drop.addEventListener("dragleave", function(){ drop.classList.remove("over"); });
      drop.addEventListener("drop", function(ev){ ev.preventDefault(); drop.classList.remove("over"); if (ev.dataTransfer && ev.dataTransfer.files && ev.dataTransfer.files[0]) { attachImageFile(ev.dataTransfer.files[0]); } });
    }
    if (fileIn) { fileIn.addEventListener("change", function(){ if (fileIn.files && fileIn.files[0]) { attachImageFile(fileIn.files[0]); } }); }
    if (rm) { rm.addEventListener("click", function(ev){ ev.stopPropagation(); clearAttachedImage(); }); }

    document.addEventListener("paste", function(ev){
      var dlg = document.getElementById("pg-proto-composer");
      if (!dlg || dlg.hidden) { return; }
      var items = ev.clipboardData && ev.clipboardData.items ? ev.clipboardData.items : [];
      for (var i = 0; i < items.length; i++) {
        if (items[i].type && items[i].type.indexOf("image/") === 0) {
          ev.preventDefault();
          attachImageFile(items[i].getAsFile());
          return;
        }
      }
    });
  }

  window.__orchProtoSync = fetchPrototypes;
  window.__orchProtoOpen = openComposer;
  window.__orchProtoInject = injectNodes;
  window.__orchProtoCard = renderCard;
  window.__orchProtoInspect = renderInspector;

  bindUi();
  fetchPrototypes();
  window.setInterval(function(){
    var panel = document.getElementById("panel-chat");
    if (pState.runningCount > 0 && panel && !panel.hidden && document.visibilityState === "visible") { fetchPrototypes(); }
  }, 4000);
})();
'@
}
