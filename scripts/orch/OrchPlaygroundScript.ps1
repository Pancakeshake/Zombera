# OrchPlaygroundScript.ps1 - Interactive Chat Workflow Playground Controller.
# Fuses live processes, Unity slot waiters, open decisions, runs, and capture highlights
# by game system; drives Systems & Jobs rail, animated dot-grid canvas, Right Workflow
# Controller drawer (with inline thread feed + decision resolution/dismissal), docked
# Workflow Command Bar, Fleet Hold/Refresh controls, and Recent Activity ticker.
# Pure DOM (zero innerHTML), zero external URLs. Windows PowerShell 5.1 only.

if (-not (Test-Path function:Get-OrchPlaygroundModelJs)) { . (Join-Path $PSScriptRoot 'OrchPlaygroundModelScript.ps1') }
if (-not (Test-Path function:Get-OrchPlaygroundRenderJs)) { . (Join-Path $PSScriptRoot 'OrchPlaygroundRenderScript.ps1') }
if (-not (Test-Path function:Get-OrchPlaygroundInspectorJs)) { . (Join-Path $PSScriptRoot 'OrchPlaygroundInspectorScript.ps1') }

function Get-OrchPlaygroundScript {
    $modelJs = Get-OrchPlaygroundModelJs; $renderJs = Get-OrchPlaygroundRenderJs; $inspectorJs = Get-OrchPlaygroundInspectorJs
    $mainJs = @'
(function(){
  var root = document.getElementById("pg-workspace"), panel = document.getElementById("panel-chat");
  if (!root || !panel) { return; }
  function el(tag, cls, txt){ var n = document.createElement(tag); if (cls) { n.className = cls; } if (txt !== undefined && txt !== null) { n.textContent = String(txt); } return n; }
  function getData(){
    if (window.__orchPlaygroundData) { return window.__orchPlaygroundData; }
    try {
      var s = document.getElementById("usage-data");
      return s ? JSON.parse(s.textContent || "{}") : {};
    } catch (e) { return {}; }
  }
  function getCtrl(){
    try { if (window.__ORCH_CTRL__ && window.__ORCH_CTRL__.token) { return window.__ORCH_CTRL__; } } catch (e) { }
    try {
      var s = document.getElementById("orch-control");
      return s ? JSON.parse(s.textContent || "{}") : {};
    } catch (e) { return {}; }
  }

  /*__ORCH_PG_RENDER_JS__*/
  /*__ORCH_PG_INSPECTOR_JS__*/

  var ctrl = getCtrl();
  var state = {
    sysId: "all",
    filter: "all",
    search: "",
    tool: "select",
    highlightStalled: false,
    selectedId: null,
    activeThread: "grandplan",
    frameIdx: 0,
    scale: 0.9,
    tx: 20,
    ty: 20,
    isServer: !!(ctrl && ctrl.token) || panel.getAttribute("data-chat-server") === "true",
    canAct: !!(ctrl && ctrl.token),
    liveHighlights: null, liveCycles: null, cycleId: "all", expandedSystems: {}, expandedCycles: {}, cyclesBootstrapped: false,
    liveSessions: null, liveTrees: null, livePeers: null, hostOwner: "Cody", hostMachine: "", ownerFilter: "all", showLinkTip: false, layoutMode: "systems", leadTreeId: "", expandAllSubs: false,
    nodePos: {},
    closedDecisions: {}, cancelledBookings: {}
  };
  var suppressClickUntil = 0;

  /*__ORCH_PG_MODEL_JS__*/

  var lastModel = null, lastGraph = null;

  function applyTransform(){
    var stage = document.getElementById("pg-stage");
    var pct = document.getElementById("pg-zoom-pct");
    var wrapEl = document.getElementById("pg-canvas-wrap");
    if (stage) { stage.style.transform = "translate(" + Math.round(state.tx) + "px," + Math.round(state.ty) + "px) scale(" + state.scale.toFixed(3) + ")"; }
    if (wrapEl) { wrapEl.style.backgroundPosition = Math.round(state.tx) + "px " + Math.round(state.ty) + "px"; }
    if (pct) { pct.textContent = Math.round(state.scale * 100) + "%"; }
  }

  function fitView(){
    var vp = document.getElementById("pg-viewport");
    if (!vp || !lastGraph || !lastGraph.nodes.length) { return; }
    var vw = vp.clientWidth || 900, vh = vp.clientHeight || 560;
    var minX = 1e9, minY = 1e9, maxX = -1e9, maxY = -1e9;
    lastGraph.nodes.forEach(function(n){
      if (n.x < minX) { minX = n.x; }
      if (n.y < minY) { minY = n.y; }
      if (n.x + n.w > maxX) { maxX = n.x + n.w; }
      if (n.y + n.h > maxY) { maxY = n.y + n.h; }
    });
    var hdr = document.getElementById("pg-canvas-header");
    var padL = 62, padR = 26, padT = hdr ? Math.max(66, hdr.offsetTop + hdr.offsetHeight + 18) : 74, padB = 28;
    var gw = Math.max(200, maxX - minX), gh = Math.max(200, maxY - minY);
    var sc = Math.min((vw - padL - padR) / gw, (vh - padT - padB) / gh, 1.02);
    sc = Math.max(0.45, sc);
    state.scale = sc;
    state.tx = padL + ((vw - padL - padR) - gw * sc) / 2 - minX * sc;
    state.ty = padT + ((vh - padT - padB) - gh * sc) / 2 - minY * sc;
    applyTransform();
  }

  function syncFleetHoldButton(){
    syncToolbarControls();
  }

  function updateCmdTarget(selNode){
    var isDev = state.sysId === "orch-dev" || (selNode && selNode.thread === "orch-dev");
    state.activeThread = isDev ? "orch-dev" : ((selNode && selNode.thread) ? selNode.thread : "grandplan");
  }

  function renderAll(shouldFit){
    ctrl = getCtrl();
    state.canAct = !!(ctrl && ctrl.token);
    state.isServer = state.canAct || panel.getAttribute("data-chat-server") === "true";
    syncFleetHoldButton();
    lastModel = buildModel();
    var m = lastModel;

    var totRun = 0, totStall = 0, totDec = 0;
    m.jobs.forEach(function(j){
      if (state.sysId !== "all" && j.sysId !== state.sysId) { return; }
      if (j.bucket === "running") { totRun++; }
      if (j.bucket === "stalled") { totStall++; }
      if (j.bucket === "decision") { totDec++; totStall++; }
    });
    var cR = document.getElementById("pg-cnt-running"), cS = document.getElementById("pg-cnt-stalled"), cD = document.getElementById("pg-cnt-decision");
    if (cR) { cR.textContent = String(totRun); }
    if (cS) { cS.textContent = String(totStall); }
    if (cD) { cD.textContent = String(totDec); }
    var sumEl = document.getElementById("pg-rail-summary");
    if (sumEl) { sumEl.textContent = totRun + " run \u00b7 " + totStall + " stalled"; }

    root.setAttribute("data-pg-sys", state.sysId || "all");

    var sysHost = document.getElementById("pg-systems-list");
    if (sysHost && window.__orchPlaygroundCyclesRender) {
      window.__orchPlaygroundCyclesRender.renderCyclesLeftRail(sysHost, m, state, makeMark, function(cid, sid){
        if (window.__orchPlaygroundCloseAnnotate) { window.__orchPlaygroundCloseAnnotate(); }
        state.cycleId = cid || "all";
        state.sysId = sid || "all";
        state.frameIdx = 0; state.nodePos = {};
        if (cid && cid !== "all") {
          state.expandedSystems[sid] = true;
          state.expandedCycles[cid] = true;
          state.selectedId = "gcyc:" + cid;
        } else {
          state.selectedId = null;
        }
        renderAll(true);
      });
    } else if (sysHost) {
      sysHost.textContent = "";
      m.systems.forEach(function(s){
        var rCnt = 0, sCnt = 0, dCnt = 0, kCnt = 0;
        m.jobs.forEach(function(j){
          if (s.id !== "all" && j.sysId !== s.id) { return; }
          if (j.bucket === "running") { rCnt++; }
          else if (j.bucket === "decision") { dCnt++; sCnt++; }
          else if (j.bucket === "stalled") { sCnt++; }
        });
        m.captures.forEach(function(c){ if (s.id === "all" || c.sysId === s.id) { kCnt++; } });
        if (state.search && s.id !== "all" && s.label.toLowerCase().indexOf(state.search) < 0 && !rCnt && !sCnt) { return; }
        var btn = el("button", "pg-sys-btn"); btn.type = "button"; btn.setAttribute("role", "listitem");
        btn.setAttribute("aria-current", s.id === state.sysId ? "true" : "false");
        var top = el("div", "pg-sys-row");
        top.appendChild(makeMark(s.icon, 14));
        top.appendChild(el("span", "pg-sys-name", s.label));
        btn.appendChild(top);
        var bdg = el("div", "pg-sys-badges");
        var nInfo = window.__orchFlowNotesGetCounts ? window.__orchFlowNotesGetCounts() : null;
        var nCnt = nInfo ? (s.id === "all" ? (nInfo.openCount || 0) : Number((nInfo.byArea && nInfo.byArea[s.id]) || 0)) : 0;
        if (rCnt) { bdg.appendChild(el("span", "pg-badge run", "\u25cf " + rCnt)); }
        if (sCnt) { bdg.appendChild(el("span", "pg-badge stall", "\u26a0 " + sCnt)); }
        if (dCnt) { bdg.appendChild(el("span", "pg-badge dec", "? " + dCnt)); }
        if (nCnt) { bdg.appendChild(el("span", "pg-badge note", "\u270e " + nCnt)); }
        if (kCnt) { bdg.appendChild(el("span", "pg-badge cap", "\u25a3 " + kCnt)); }
        if (!rCnt && !sCnt && !dCnt && !kCnt && !nCnt) { bdg.appendChild(el("span", "pg-badge", "quiet")); }
        btn.appendChild(bdg);
        btn.addEventListener("click", function(){
          if (window.__orchPlaygroundCloseAnnotate) { window.__orchPlaygroundCloseAnnotate(); }
          state.sysId = s.id; state.frameIdx = 0; state.selectedId = (s.id === "orch-dev") ? "orch-dev:chat" : null;
          if (s.id === "orch-dev" && window.__orchDevChatSync) { window.__orchDevChatSync(); }
          renderAll(true);
        });
        sysHost.appendChild(btn);
      });
    }

    var hlHost = document.getElementById("pg-sys-highlights");
    if (hlHost) {
      hlHost.textContent = "";
      var sysCaps = m.captures.filter(function(c){ return state.sysId === "all" || c.sysId === state.sysId; }).slice(0, 8);
      sysCaps.forEach(function(cap, idx){
        var tb = el("button", "pg-hl-thumb"); tb.type = "button";
        tb.setAttribute("aria-pressed", idx === state.frameIdx ? "true" : "false");
        tb.title = cap.name + " (click to preview, double-click to annotate)";
        var ti = el("img"); ti.src = cap.url; ti.alt = cap.name; ti.width = 72; ti.height = 46; ti.loading = "lazy";
        tb.appendChild(ti);
        tb.addEventListener("click", function(){
          state.frameIdx = idx; state.selectedId = "capture:" + state.sysId;
          if (window.__orchPlaygroundIsAnnotating && window.__orchPlaygroundIsAnnotating() && window.__orchPlaygroundAnnotate) {
            window.__orchPlaygroundAnnotate(cap, cap.sysId || state.sysId);
            return;
          }
          renderAll(false);
        });
        tb.addEventListener("dblclick", function(){
          if (window.__orchPlaygroundAnnotate) { window.__orchPlaygroundAnnotate(cap, cap.sysId || state.sysId); }
        });
        hlHost.appendChild(tb);
      });
    }

    var jobsHost = document.getElementById("pg-jobs-list");
    var jobsCnt = document.getElementById("pg-jobs-count");
    var visibleJobs = m.jobs.filter(function(j){ return (state.sysId === "all" || j.sysId === state.sysId) && matchesFilter(j, state.filter, state.search); });
    if (jobsCnt) { jobsCnt.textContent = String(visibleJobs.length); }
    if (jobsHost) {
      jobsHost.textContent = "";
      visibleJobs.slice(0, 40).forEach(function(j){
        var cls = "pg-job-btn" + (j.bucket === "stalled" ? " is-stalled" : (j.bucket === "decision" ? " is-decision" : (j.bucket === "running" ? " is-running" : "")));
        var jb = el("button", cls); jb.type = "button"; jb.setAttribute("role", "listitem");
        jb.setAttribute("aria-current", state.selectedId === j.id ? "true" : "false");
        var jt = el("div", "pg-job-top");
        jt.appendChild(el("span", "pg-job-title", j.title));
        jt.appendChild(el("span", "pg-job-pill " + j.statusClass, j.badge));
        jb.appendChild(jt);
        jb.appendChild(el("div", "pg-job-sub", j.stallReason || j.summary || j.brand));
        jb.addEventListener("click", function(){ state.selectedId = j.id; renderAll(false); });
        jobsHost.appendChild(jb);
      });
      if (!visibleJobs.length) { jobsHost.appendChild(el("div", "pg-job-sub", "No items match current filter.")); }
    }

    if (window.__orchFlowNotesRenderRail) { window.__orchFlowNotesRenderRail(state.sysId, state.selectedId, function(id){ state.selectedId = id; renderAll(false); }); }
    if (window.__orchPlaygroundPyramid) { window.__orchPlaygroundPyramid.renderBar(state.liveTrees || [], state, function(fit){ renderAll(!!fit); }); }
    lastGraph = buildGraph(m, state);
    var curSys = lastGraph.sys;
    var ct = document.getElementById("pg-canvas-title"), cs = document.getElementById("pg-canvas-sub");
    if (ct) { ct.textContent = curSys.label; }
    if (cs) { cs.textContent = lastGraph.counts.run + " running \u00b7 " + lastGraph.counts.stall + " stalled/blocked \u00b7 " + lastGraph.counts.dec + " open decisions"; }

    var nodesHost = document.getElementById("pg-nodes");
    var edgesSvg = document.getElementById("pg-edges");
    var cbs = {
      onPickFrame: function(idx){ state.frameIdx = idx; state.selectedId = "capture:" + state.sysId; renderAll(false); },
      onSelectNode: function(nd){ state.selectedId = nd.id; renderAll(false); },
      wasDragged: function(){ return Date.now() < suppressClickUntil; },
      onDecisionClosed: function(did){
        if (did) { state.closedDecisions[did] = true; }
        state.selectedId = null; renderAll(false);
      },
      onBookingCancelled: function(bid){
        if (bid) { state.cancelledBookings[bid] = true; }
        state.selectedId = null; renderAll(false);
      },
      onLoadThread: loadInlineThread,
      onAction: postPgAction,
      onToggleSystem: function(sid){
        state.expandedSystems[sid] = !state.expandedSystems[sid];
        if (state.expandedSystems[sid] && window.__orchPlaygroundCycles) {
          window.__orchPlaygroundCycles.getCatalog(state).cycles.forEach(function(c){
            if (c.systemId === sid && state.expandedCycles[c.id] === undefined) { state.expandedCycles[c.id] = true; }
          });
        }
        state.nodePos = {}; renderAll(true);
      },
      onToggleCycle: function(cid){ state.expandedCycles[cid] = (state.expandedCycles[cid] === false); state.nodePos = {}; renderAll(true); },
      onPickCycle: function(cid, sid){
        state.cycleId = cid; state.sysId = sid; state.expandedSystems[sid] = true; state.expandedCycles[cid] = true;
        state.selectedId = "gcyc:" + cid; state.nodePos = {}; renderAll(true);
      },
      onPickChat: function(ch){
        if (ch && ch.rawJob) { state.selectedId = ch.rawJob.id; renderAll(false); return; }
        if (ch && ch.sessionId) { state.layoutMode = "pyramid"; state.leadTreeId = ch.sessionId; state.nodePos = {}; renderAll(true); }
      }
    };
    if (nodesHost) {
      nodesHost.textContent = "";
      lastGraph.nodes.forEach(function(nd){ nodesHost.appendChild(renderNodeCard(nd, state, cbs)); });
      packGraphLayout(nodesHost, lastGraph, state.nodePos);
    }
    if (edgesSvg) { renderEdges(edgesSvg, lastGraph.edges, state.highlightStalled); }

    var selNode = null;
    if (state.selectedId) {
      selNode = lastGraph.nodes.filter(function(n){ return n.id === state.selectedId; })[0] || null;
      if (!selNode) { selNode = m.jobs.filter(function(j){ return j.id === state.selectedId; })[0] || null; }
    }
    updateCmdTarget(selNode);
    renderInspector(selNode, state, cbs);

    if (shouldFit) { fitView(); }
  }

  /* Wire Top Bar, Canvas Pan/Zoom, Inspector Close, Activity Drawer */
  var holdBtn = document.getElementById("pg-fleet-hold");
  if (holdBtn) {
    holdBtn.addEventListener("click", function(){ handleFleetHoldClick(holdBtn); });
  }
  var refBtn = document.getElementById("pg-refresh-btn");
  if (refBtn) {
    refBtn.addEventListener("click", function(){ handleToolbarRefreshClick(refBtn, function(){ pollPlaygroundLive(); pollPlaygroundCycles(); }); });
  }

  var searchEl = document.getElementById("pg-rail-search");
  if (searchEl) { searchEl.addEventListener("input", function(){ state.search = String(searchEl.value || "").trim().toLowerCase(); renderAll(false); }); }

  var filterHost = document.getElementById("pg-status-filters");
  if (filterHost) {
    filterHost.querySelectorAll("[data-pg-filter]").forEach(function(btn){
      btn.addEventListener("click", function(){
        state.filter = btn.getAttribute("data-pg-filter") || "all";
        filterHost.querySelectorAll("[data-pg-filter]").forEach(function(b){ b.setAttribute("aria-pressed", b === btn ? "true" : "false"); });
        renderAll(true);
      });
    });
  }

  var wrap = document.getElementById("pg-canvas-wrap");
  root.querySelectorAll("[data-pg-tool]").forEach(function(btn){
    btn.addEventListener("click", function(){
      state.tool = btn.getAttribute("data-pg-tool") || "select";
      if (wrap) { wrap.setAttribute("data-tool", state.tool); }
      root.querySelectorAll("[data-pg-tool]").forEach(function(b){ b.setAttribute("aria-pressed", b === btn ? "true" : "false"); });
    });
  });
  var tFit = document.getElementById("pg-tool-fit"), zFit = document.getElementById("pg-zoom-fit"), tReset = document.getElementById("pg-tool-reset");
  if (tFit) { tFit.addEventListener("click", fitView); }
  if (zFit) { zFit.addEventListener("click", fitView); }
  if (tReset) { tReset.addEventListener("click", function(){ state.nodePos = {}; renderAll(true); }); }
  var zIn = document.getElementById("pg-zoom-in"), zOut = document.getElementById("pg-zoom-out");
  if (zIn) { zIn.addEventListener("click", function(){ state.scale = Math.min(1.6, state.scale * 1.15); applyTransform(); }); }
  if (zOut) { zOut.addEventListener("click", function(){ state.scale = Math.max(0.4, state.scale / 1.15); applyTransform(); }); }
  var tStall = document.getElementById("pg-tool-stalled");
  if (tStall) {
    tStall.addEventListener("click", function(){
      state.highlightStalled = !state.highlightStalled;
      tStall.setAttribute("aria-pressed", state.highlightStalled ? "true" : "false");
      renderAll(false);
    });
  }
  var insClose = document.getElementById("pg-ins-close");
  if (insClose) { insClose.addEventListener("click", function(){ state.selectedId = null; renderAll(false); }); }

  var vp = document.getElementById("pg-viewport");
  var panDrag = false, nodeDrag = null, sx = 0, sy = 0, stx = 0, sty = 0, moved = false;
  if (vp) {
    vp.addEventListener("wheel", function(ev){
      ev.preventDefault();
      var r = vp.getBoundingClientRect();
      var cx = ev.clientX - r.left, cy = ev.clientY - r.top;
      var oldS = state.scale, factor = ev.deltaY < 0 ? 1.1 : 0.91;
      var newS = Math.max(0.4, Math.min(1.6, oldS * factor));
      state.tx = cx - (cx - state.tx) * (newS / oldS);
      state.ty = cy - (cy - state.ty) * (newS / oldS);
      state.scale = newS; applyTransform();
    }, { passive: false });
    vp.addEventListener("mousedown", function(ev){
      if (ev.target && ev.target.closest && ev.target.closest("button,input,textarea,select")) { return; }
      var cardEl = ev.target && ev.target.closest && ev.target.closest(".pg-node");
      sx = ev.clientX; sy = ev.clientY; moved = false;
      if (cardEl && state.tool !== "pan" && ev.button === 0 && lastGraph) {
        var nid = cardEl.getAttribute("data-pg-node");
        var nd = lastGraph.nodes.filter(function(n){ return n.id === nid; })[0];
        if (nd) { nodeDrag = { el: cardEl, nd: nd, ox: nd.x, oy: nd.y }; return; }
      }
      panDrag = true; stx = state.tx; sty = state.ty;
      if (wrap) { wrap.classList.add("panning"); }
    });
    window.addEventListener("mousemove", function(ev){
      if (nodeDrag) {
        var dx = ev.clientX - sx, dy = ev.clientY - sy;
        if (!moved && Math.abs(dx) + Math.abs(dy) < 4) { return; }
        moved = true;
        nodeDrag.el.classList.add("dragging");
        nodeDrag.nd.x = nodeDrag.ox + dx / state.scale;
        nodeDrag.nd.y = nodeDrag.oy + dy / state.scale;
        nodeDrag.el.style.left = Math.round(nodeDrag.nd.x) + "px";
        nodeDrag.el.style.top = Math.round(nodeDrag.nd.y) + "px";
        state.nodePos[nodeDrag.nd.id] = { x: nodeDrag.nd.x, y: nodeDrag.nd.y };
        var eSvg = document.getElementById("pg-edges");
        if (eSvg && lastGraph) { renderEdges(eSvg, lastGraph.edges, state.highlightStalled); }
        return;
      }
      if (!panDrag) { return; }
      state.tx = stx + (ev.clientX - sx); state.ty = sty + (ev.clientY - sy);
      applyTransform();
    });
    window.addEventListener("mouseup", function(){
      if (nodeDrag) {
        nodeDrag.el.classList.remove("dragging");
        if (moved) {
          suppressClickUntil = Date.now() + 180;
          if (nodeDrag.nd.kind === "team-note" && window.__orchFlowNotesDragEnd) { window.__orchFlowNotesDragEnd(nodeDrag.nd.noteId, nodeDrag.nd.x, nodeDrag.nd.y); }
        }
        nodeDrag = null;
      }
      if (panDrag) {
        panDrag = false; if (wrap) { wrap.classList.remove("panning"); }
      }
    });
  }

  document.addEventListener("keydown", function(ev){
    if (panel.hidden) { return; }
    var tag = String((ev.target && ev.target.tagName) || "").toUpperCase();
    if (tag === "INPUT" || tag === "TEXTAREA" || tag === "SELECT") { return; }
    if (ev.key === "Escape" && state.selectedId) { state.selectedId = null; renderAll(false); }
    else if (ev.key === "f" || ev.key === "F") { fitView(); }
  });

  function pollPlaygroundCycles(){
    ctrl = getCtrl();
    if (!ctrl || !ctrl.token) { return; }
    fetch("/api/playground-cycles", { headers: { "X-Orch-Token": ctrl.token } })
      .then(function(r){ return r.ok ? r.json() : null; })
      .then(function(j){
        if (j && j.ok && Array.isArray(j.cycles)) {
          var first = !state.liveCycles;
          state.liveCycles = j;
          renderAll(first);
        }
      }).catch(function(){ });
  }

  function pollPlaygroundLive(){
    ctrl = getCtrl();
    if (!ctrl || !ctrl.token || document.visibilityState === "hidden" || panel.hidden) { return; }
    fetch("/api/playground-live", { headers: { "X-Orch-Token": ctrl.token } })
      .then(function(r){ return r.ok ? r.json() : null; })
      .then(function(j){
        if (j && (Array.isArray(j.sessions) || Array.isArray(j.trees))) {
          var firstTree = !state.liveTrees && Array.isArray(j.trees) && j.trees.length > 0;
          if (j.hostOwner) { state.hostOwner = j.hostOwner; } if (j.hostMachine) { state.hostMachine = j.hostMachine; }
          if (Array.isArray(j.peers)) { state.livePeers = j.peers; } if (Array.isArray(j.sessions)) { state.liveSessions = j.sessions; } if (Array.isArray(j.trees)) { state.liveTrees = j.trees; }
          renderAll(firstTree);
        }
      }).catch(function(){ });
  }

  window.__orchPlaygroundSync = function(nextData){
    if (nextData) { window.__orchPlaygroundData = nextData; }
    renderAll(false);
  };
  window.__orchPlaygroundRefresh = function(){ renderAll(false); };
  window.__orchPlaygroundGetFocus = function(){ return { sysId: state.sysId || "all", cycleId: state.cycleId || "all" }; };
  if (state.canAct) {
    fetch("/api/highlights", { headers: { "X-Orch-Token": ctrl.token } }).then(function(r){ return r.ok ? r.json() : null; }).then(function(j){
      if (j && Array.isArray(j.highlights) && j.highlights.length) {
        state.liveHighlights = j.highlights;
        renderAll(false);
      }
    }).catch(function(){ });
    pollPlaygroundLive();
    pollPlaygroundCycles();
    window.setInterval(pollPlaygroundLive, 10000);
    window.setInterval(pollPlaygroundCycles, 30000);
  }

  renderAll(true);
  var tabChat = document.getElementById("tab-chat");
  if (tabChat) { tabChat.addEventListener("click", function(){ window.setTimeout(fitView, 40); pollPlaygroundLive(); }); }
  window.addEventListener("hashchange", function(){ if (!panel.hidden) { window.setTimeout(fitView, 40); } });
  window.addEventListener("resize", function(){ if (!panel.hidden) { fitView(); } });
})();
'@
    return $mainJs.Replace('/*__ORCH_PG_RENDER_JS__*/', $renderJs).Replace('/*__ORCH_PG_INSPECTOR_JS__*/', $inspectorJs).Replace('/*__ORCH_PG_MODEL_JS__*/', $modelJs)
}
