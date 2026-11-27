# OrchPlaygroundRenderScript.ps1 - Canvas node/edge layout, Live Capture filmstrip,
# Codex Reviewer reticle card, and Right Node Inspector with real /api/action controls.
# Pure DOM (zero innerHTML), zero external URLs. Windows PowerShell 5.1 only.

function Get-OrchPlaygroundRenderJs {
@'
  var SVG_NS = "http" + ":" + "//" + "www.w3.org/2000/svg";
  function svgEl(tag, attrs){
    var n = document.createElementNS(SVG_NS, tag);
    if (attrs) { Object.keys(attrs).forEach(function(k){ n.setAttribute(k, String(attrs[k])); }); }
    return n;
  }
  function makeMark(kind, size){
    var s = size || 16;
    var k = String(kind || "claude").toLowerCase();
    var svg = svgEl("svg", { viewBox:"0 0 24 24", width:s, height:s, "aria-hidden":"true", class:"pg-mark pg-mark-" + k });
    if (k === "unity") {
      svg.appendChild(svgEl("path", { d:"M12 2.5 20 7.2v9.6L12 21.5 4 16.8V7.2z", fill:"none", stroke:"currentColor", "stroke-width":"1.8", "stroke-linejoin":"round" }));
      svg.appendChild(svgEl("path", { d:"M12 2.5v9.5m0 0 8-4.8M12 12 4 7.2", fill:"none", stroke:"currentColor", "stroke-width":"1.5" }));
    } else if (k === "blender") {
      svg.appendChild(svgEl("circle", { cx:"13", cy:"13.5", r:"5.5", fill:"none", stroke:"currentColor", "stroke-width":"1.8" }));
      svg.appendChild(svgEl("circle", { cx:"13", cy:"13.5", r:"2", fill:"currentColor" }));
      svg.appendChild(svgEl("path", { d:"M3.5 11.5h6M6 7l5 2.5M5 16.5l3.5-2", fill:"none", stroke:"currentColor", "stroke-width":"1.8", "stroke-linecap":"round" }));
    } else if (k === "codex") {
      svg.appendChild(svgEl("rect", { x:"3", y:"4", width:"18", height:"16", rx:"3", fill:"none", stroke:"currentColor", "stroke-width":"1.8" }));
      svg.appendChild(svgEl("path", { d:"M7.5 9.5 10.5 12l-3 2.5M12.5 14.5h4", fill:"none", stroke:"currentColor", "stroke-width":"1.8", "stroke-linecap":"round", "stroke-linejoin":"round" }));
    } else if (k === "deepseek") {
      svg.appendChild(svgEl("circle", { cx:"12", cy:"12", r:"8.5", fill:"none", stroke:"currentColor", "stroke-width":"1.8" }));
      svg.appendChild(svgEl("path", { d:"M8 14c1.5-4 6.5-4 8 0M9 10h.01M15 10h.01", fill:"none", stroke:"currentColor", "stroke-width":"1.8", "stroke-linecap":"round" }));
    } else if (k === "antigravity") {
      svg.appendChild(svgEl("path", { d:"M12 3 20 19h-4l-4-8-4 8H4z", fill:"none", stroke:"currentColor", "stroke-width":"1.8", "stroke-linejoin":"round" }));
    } else {
      svg.appendChild(svgEl("path", { d:"M12 3v18M3 12h18M5.6 5.6l12.8 12.8M18.4 5.6 5.6 18.4", fill:"none", stroke:"currentColor", "stroke-width":"1.8", "stroke-linecap":"round" }));
    }
    return svg;
  }

  function buildGraph(model, state){
    if (state.layoutMode === "systems" && window.__orchPlaygroundCycles) {
      return window.__orchPlaygroundCycles.buildGraph(model, state);
    }
    if (state.layoutMode === "pyramid" && window.__orchPlaygroundPyramid) {
      return window.__orchPlaygroundPyramid.buildGraph(model, state);
    }
    var sys = model.sysById[state.sysId] || model.systems[0];
    var allJobs = model.jobs.filter(function(j){ return state.sysId === "all" || j.sysId === state.sysId; });
    var filtered = allJobs.filter(function(j){ return matchesFilter(j, state.filter, state.search); });
    if (!filtered.length && state.filter === "all" && !state.search) { filtered = allJobs.slice(0, 6); }
    var caps = model.captures.filter(function(c){ return state.sysId === "all" || c.sysId === state.sysId; });
    if (state.frameIdx >= caps.length) { state.frameIdx = 0; }
    var activeCap = caps[state.frameIdx] || null;
    var revRuns = model.reviews.filter(function(r){ return state.sysId === "all" || r.sysId === state.sysId; });
    var activeRev = revRuns[0] || (state.sysId === "all" ? model.reviews[0] : null);
    var sysEvents = model.events.filter(function(e){ return state.sysId === "all" || e.sysId === state.sysId; }).slice(0, 5);

    var nodes = [], edges = [];
    var runCnt = 0, stallCnt = 0, decCnt = 0;
    allJobs.forEach(function(j){
      if (j.bucket === "running") { runCnt++; }
      if (j.bucket === "stalled") { stallCnt++; }
      if (j.bucket === "decision") { decCnt++; stallCnt++; }
    });

    /* Column 2: up to 6 prioritized worker / stalled / queued / decision cards */
    var col2Jobs = filtered.slice(0, 6);
    if (state.selectedId) {
      var focused = allJobs.filter(function(j){ return j.id === state.selectedId; })[0];
      if (focused && col2Jobs.indexOf(focused) < 0) {
        col2Jobs = [focused].concat(col2Jobs.slice(0, 5));
      }
    }
    var c2X = 348, c2W = 262, curY = 82;
    var c2Nodes = [];
    if (!col2Jobs.length) {
      var emptyNode = {
        id: "empty:" + sys.id, col: 2, x: c2X, y: 170, w: c2W, h: 118,
        kind: "idle", tone: "capture", icon: sys.icon || "claude",
        brand: sys.label, title: "No matching work items",
        statusText: state.filter === "all" ? "Idle" : ("0 " + state.filter), statusClass: "capture",
        summary: "Switch status filter to All or select another system on the left rail.",
        sysId: sys.id, bucket: "idle"
      };
      nodes.push(emptyNode); c2Nodes.push(emptyNode); curY = 308;
    } else {
      col2Jobs.forEach(function(j){
        var hasWave = j.bucket === "running";
        var h = hasWave ? 156 : 138;
        var tone = j.bucket === "stalled" ? "tone-stalled" : (j.bucket === "decision" ? "tone-decision" : (j.bucket === "running" ? "tone-running" : "tone-capture"));
        var nd = {
          id: j.id, col: 2, x: c2X, y: curY, w: c2W, h: h,
          kind: j.kind, bucket: j.bucket, subKind: j.subKind || "",
          tone: tone, icon: j.icon, brand: j.brand, title: j.title,
          statusText: j.badge, statusClass: j.statusClass,
          summary: j.summary, stallReason: j.stallReason || "",
          activeTool: j.activeTool || "", activeSubagents: j.activeSubagents || 0,
          checklist: j.checklist || [],
          hasWave: hasWave, sysId: j.sysId, thread: j.thread || "",
          folder: j.folder || "", decisionId: j.decisionId || "",
          options: j.options || [], elapsed: j.elapsed || "",
          ageText: j.ageText || "", owner: j.owner || "",
          pcOwner: j.pcOwner || state.hostOwner || "", pcMachine: j.pcMachine || state.hostMachine || "", isRemote: !!j.isRemote,
          bookingId: j.bookingId || "", raw: j
        };
        nodes.push(nd); c2Nodes.push(nd);
        curY += h + 22;
      });
    }
    var col2MidY = Math.max(205, Math.round((82 + (curY - 22)) / 2));

    /* Column 1: Grand Orchestrator / System Lead */
    var leadStatus = runCnt > 0 ? ("Running (" + runCnt + ")") : (stallCnt > 0 ? (stallCnt + " stalled / blocked") : "Monitoring");
    var leadCls = runCnt > 0 ? "running" : (stallCnt > 0 ? "stalled" : "capture");
    var leadNote = col2Jobs.length ? (col2Jobs[0].title + (stallCnt > 0 ? (" \u00b7 " + stallCnt + " need attention") : "")) : "All quiet in this system.";
    var leadNode = {
      id: "lead:" + sys.id, col: 1, x: 56, y: Math.max(96, col2MidY - 82), w: 228, h: 164,
      kind: "lead", bucket: runCnt > 0 ? "running" : (stallCnt > 0 ? "stalled" : "idle"),
      tone: "tone-claude", icon: "claude", brand: "Claude", title: sys.label,
      statusText: leadStatus, statusClass: leadCls,
      summary: leadNote, sysId: sys.id, thread: "grandplan",
      owner: "Grand Orchestrator", pcOwner: state.hostOwner || "", pcMachine: state.hostMachine || "", isRemote: false,
      ageText: runCnt + " active \u00b7 " + stallCnt + " stalled \u00b7 " + decCnt + " decisions"
    };
    nodes.push(leadNode);

    /* Column 3: Live Capture (only when this system has real captures) OR Live Workflow Plan & Output Card */
    var c3X = 684, c3W = 428, c3H = activeCap ? 344 : 268;
    var c3Y = Math.max(82, col2MidY - Math.round(c3H / 2));
    var planJob = col2Jobs.filter(function(j){ return j.checklist && j.checklist.length; })[0] || col2Jobs.filter(function(j){ return j.bucket === "running"; })[0] || col2Jobs[0] || null;
    var capNode = {
      id: "capture:" + sys.id, col: 3, x: c3X, y: c3Y, w: c3W, h: c3H,
      kind: activeCap ? "capture" : "work-output", bucket: activeCap ? "capture" : (runCnt > 0 ? "running" : "capture"),
      tone: activeCap ? "tone-capture" : (runCnt > 0 ? "tone-running" : "tone-capture"),
      icon: activeCap ? "unity" : (sys.icon || "claude"),
      brand: activeCap ? "Live capture" : (planJob && planJob.checklist && planJob.checklist.length ? "Live workflow plan" : "Live workflow output"),
      title: activeCap ? activeCap.name : (planJob ? planJob.title : (sys.label + " status")),
      statusText: activeCap ? (state.isServer ? "Live" : "Snapshot") : (runCnt > 0 ? (planJob && planJob.activeTool ? planJob.activeTool.slice(0, 42) : "Streaming updates") : "Ready"),
      statusClass: (activeCap || runCnt > 0) ? "running" : "capture",
      summary: activeCap ? (activeCap.caption || activeCap.thread) : (planJob ? (planJob.summary || planJob.title) : "No active output yet for this system."),
      capture: activeCap, captures: caps.slice(0, 6),
      checklist: planJob ? (planJob.checklist || []) : [],
      activeTool: planJob ? (planJob.activeTool || "") : "",
      activeSubagents: planJob ? (planJob.activeSubagents || 0) : 0,
      workItems: col2Jobs.slice(0, 4), workEvents: sysEvents,
      sysId: sys.id, thread: activeCap ? activeCap.thread : (planJob && planJob.thread ? planJob.thread : "grandplan")
    };
    nodes.push(capNode);

    /* Column 4: System-matched Reviewer / Output Verification + Open Decisions */
    var c4X = 1184, c4W = 274, c4Y = Math.max(82, c3Y + 8);
    var extraDecs = allJobs.filter(function(j){ return j.bucket === "decision" && col2Jobs.indexOf(j) < 0; }).slice(0, 3);
    var revNode = null;
    if (activeCap || activeRev) {
      revNode = {
        id: "review:" + sys.id, col: 4, x: c4X, y: c4Y, w: c4W, h: activeCap ? 268 : 154,
        kind: "review", bucket: "review", tone: "tone-review",
        icon: activeRev ? activeRev.icon : "codex",
        brand: activeRev ? activeRev.brand : "Codex",
        title: activeRev ? activeRev.title : "Visual check",
        statusText: activeCap ? "Reviewing image" : (activeRev ? activeRev.statusText : "Standby"),
        statusClass: "review",
        summary: activeRev ? activeRev.summary : "Inspect latest capture clearance, geometry and regressions.",
        capture: activeCap, sysId: sys.id,
        folder: activeRev ? activeRev.folder : "", thread: activeCap ? activeCap.thread : "grandplan",
        owner: activeRev ? activeRev.owner : "Codex"
      };
      nodes.push(revNode);
    } else {
      revNode = {
        id: "output:" + sys.id, col: 4, x: c4X, y: c4Y, w: c4W, h: 152,
        kind: "review", bucket: runCnt > 0 ? "running" : "review", tone: "tone-review",
        icon: sys.icon || "claude", brand: "Deliverable / Next",
        title: decCnt > 0 ? (decCnt + " decision(s) waiting") : (runCnt > 0 ? "Awaiting worker report" : "System clear"),
        statusText: runCnt > 0 ? "In progress" : (decCnt > 0 ? "Needs review" : "Idle"),
        statusClass: runCnt > 0 ? "running" : (decCnt > 0 ? "decision" : "review"),
        summary: runCnt > 0 ? "Click any active card to read its live thread messages or steer the next step." : "No pending checks or captures for this system.",
        capture: null, sysId: sys.id, thread: capNode.thread || "grandplan", owner: sys.label
      };
      nodes.push(revNode);
    }

    var dY = c4Y + revNode.h + 22;
    extraDecs.forEach(function(dj){
      var dn = {
        id: dj.id, col: 4, x: c4X, y: dY, w: c4W, h: 136,
        kind: dj.kind, bucket: "decision", tone: "tone-decision", icon: "claude",
        brand: "Decision blocker", title: dj.title, statusText: "Needs your answer",
        statusClass: "decision", summary: dj.summary, stallReason: dj.stallReason,
        decisionId: dj.decisionId, options: dj.options || [], sysId: dj.sysId, owner: "Awaiting user"
      };
      nodes.push(dn);
      edges.push({ from: capNode, to: dn, color: "#f59e0b", marker: "pg-arr-amber", stalled: true, haltIcon: "?" });
      dY += 158;
    });

    /* Edges: Col 1 -> Col 2 -> Col 3 -> Col 4 */
    c2Nodes.forEach(function(n){
      var isRun = n.bucket === "running";
      var isStall = n.bucket === "stalled" || n.bucket === "decision";
      var c = n.bucket === "stalled" ? "#f87171" : (n.bucket === "decision" ? "#f59e0b" : (isRun ? "#34d399" : "#64748b"));
      var m = n.bucket === "stalled" ? "pg-arr-red" : (n.bucket === "decision" ? "pg-arr-amber" : (isRun ? "pg-arr-green" : "pg-arr-muted"));
      edges.push({ from: leadNode, to: n, color: c, marker: m, active: isRun, stalled: isStall, haltIcon: n.bucket === "decision" ? "?" : (n.bucket === "stalled" ? "!" : "") });
      edges.push({ from: n, to: capNode, color: c, marker: m, active: isRun, stalled: isStall });
    });
    edges.push({ from: capNode, to: revNode, color: "#a78bfa", marker: "pg-arr-purple", badge: !!activeCap, active: !!(runCnt > 0) });
    if (window.__orchDevInjectNode) { window.__orchDevInjectNode(nodes, edges, leadNode, sys, state); }
    if (window.__orchProtoInject) { window.__orchProtoInject(nodes, edges, leadNode, sys, state); }
    if (window.__orchFlowNotesInject) { window.__orchFlowNotesInject(nodes, edges, leadNode, sys, state); }

    return { nodes: nodes, edges: edges, sys: sys, counts: { run: runCnt, stall: stallCnt, dec: decCnt } };
  }

  function renderEdges(svg, edges, highlightStalled){
    svg.textContent = "";
    var defs = svgEl("defs");
    [["pg-arr-green","#34d399"],["pg-arr-red","#f87171"],["pg-arr-amber","#f59e0b"],["pg-arr-purple","#a78bfa"],["pg-arr-cyan","#38bdf8"],["pg-arr-muted","#64748b"]].forEach(function(pair){
      var mk = svgEl("marker", { id:pair[0], viewBox:"0 0 10 10", refX:"8", refY:"5", markerWidth:"6", markerHeight:"6", orient:"auto" });
      mk.appendChild(svgEl("path", { d:"M 1 1.5 L 8.5 5 L 1 8.5 z", fill:pair[1] }));
      defs.appendChild(mk);
    });
    svg.appendChild(defs);
    edges.forEach(function(e){
      if (e.loopEdge) {
        var lx1 = e.from.x + Math.round(e.from.w / 2), ly1 = e.from.y + e.from.h;
        var lx2 = e.to.x + Math.round(e.to.w / 2), ly2 = e.to.y + e.to.h + 4;
        var dropY = Math.max(ly1, ly2) + 36;
        var ld = "M " + lx1 + " " + ly1 + " C " + lx1 + " " + dropY + ", " + lx2 + " " + dropY + ", " + lx2 + " " + ly2;
        svg.appendChild(svgEl("path", { d:ld, fill:"none", stroke:e.color, "stroke-width":"2", "stroke-dasharray":"6 5", "stroke-opacity":"0.75", "marker-end":"url(#" + e.marker + ")" }));
        if (e.active) { svg.appendChild(svgEl("path", { d:ld, fill:"none", stroke:e.color, "stroke-width":"2.2", "stroke-opacity":"0.85", "stroke-linecap":"round", class:"pg-edge-flow" })); }
        if (e.loopLabel) {
          var lmx = Math.round((lx1 + lx2) / 2), lmy = dropY - 7;
          var lw = Math.max(110, e.loopLabel.length * 6.4 + 18);
          svg.appendChild(svgEl("rect", { x:lmx - lw / 2, y:lmy - 10, width:lw, height:20, rx:10, fill:"#131620", stroke:e.color, "stroke-width":"1.3" }));
          var lt = svgEl("text", { x:lmx, y:lmy + 3.5, "text-anchor":"middle", fill:e.color, "font-size":"10.5", "font-weight":"700" });
          lt.textContent = e.loopLabel;
          svg.appendChild(lt);
        }
        return;
      }
      var vert = !!(e.noteEdge || e.treeEdge);
      var x1 = vert ? (e.from.x + Math.round(e.from.w / 2)) : (e.from.x + e.from.w);
      var y1 = vert ? (e.from.y + e.from.h) : (e.from.y + Math.round(e.from.h / 2));
      var x2 = vert ? (e.to.x + Math.round(e.to.w / 2)) : (e.to.x - 4);
      var y2 = vert ? (e.to.y - 4) : (e.to.y + Math.round(e.to.h / 2));
      var mx = Math.round((x1 + x2) / 2), my = Math.round((y1 + y2) / 2);
      var dim = (highlightStalled && !e.stalled);
      var baseOp = dim ? "0.18" : (e.active ? "0.42" : (e.stalled ? "0.24" : (e.dashed ? "0.62" : "0.78")));
      var d = vert
        ? ("M " + x1 + " " + y1 + " C " + x1 + " " + my + ", " + x2 + " " + my + ", " + x2 + " " + y2)
        : ("M " + x1 + " " + y1 + " C " + mx + " " + y1 + ", " + mx + " " + y2 + ", " + x2 + " " + y2);
      var pathAttrs = { d:d, fill:"none", stroke:e.color, "stroke-width":e.badge ? "2.4" : (e.dashed ? "1.8" : "2"), "stroke-opacity":baseOp, "marker-end":"url(#" + e.marker + ")" };
      if (e.dashed) { pathAttrs["stroke-dasharray"] = "6 5"; }
      svg.appendChild(svgEl("path", pathAttrs));
      if (!dim && e.active) {
        svg.appendChild(svgEl("path", { d:d, fill:"none", stroke:e.color, "stroke-width":"2.2", "stroke-opacity":"0.75", "stroke-linecap":"round", class:"pg-edge-flow" }));
      } else if (!dim && e.stalled) {
        svg.appendChild(svgEl("path", { d:d, fill:"none", stroke:e.color, "stroke-width":"2.1", "stroke-linecap":"round", class:"pg-edge-stalled" }));
      }
      if (e.badge) {
        var bx = Math.round((x1 + x2) / 2) - 13, by = Math.round((y1 + y2) / 2) - 12;
        var g = svgEl("g", { opacity: dim ? "0.22" : "0.95" });
        g.appendChild(svgEl("rect", { x:bx, y:by, width:"26", height:"24", rx:"6", fill:"#171b26", stroke:"#a78bfa", "stroke-width":"1.5" }));
        g.appendChild(svgEl("rect", { x:bx + 5, y:by + 5, width:"16", height:"14", rx:"2", fill:"none", stroke:"#a78bfa", "stroke-width":"1.3" }));
        g.appendChild(svgEl("path", { d:"M " + (bx + 7) + " " + (by + 16) + " L " + (bx + 11) + " " + (by + 11) + " L " + (bx + 14) + " " + (by + 14) + " L " + (bx + 17) + " " + (by + 10) + " L " + (bx + 20) + " " + (by + 16), fill:"none", stroke:"#a78bfa", "stroke-width":"1.3" }));
        svg.appendChild(g);
      } else if (!dim && e.haltIcon) {
        var hx = Math.round((x1 + x2) / 2), hy = Math.round((y1 + y2) / 2);
        var hg = svgEl("g", { opacity: "0.88" });
        hg.appendChild(svgEl("circle", { cx:hx, cy:hy, r:"8.5", fill:"#131620", stroke:e.color, "stroke-width":"1.4" }));
        var ht = svgEl("text", { x:hx, y:hy + 3.5, "text-anchor":"middle", fill:e.color, "font-size":"10.5", "font-weight":"700" });
        ht.textContent = e.haltIcon;
        hg.appendChild(ht);
        svg.appendChild(hg);
      }
    });
  }

  function ownerAccent(name, isRemote){
    if (!isRemote) { return "#38bdf8"; }
    var pal = ["#f472b6", "#34d399", "#fbbf24", "#c084fc", "#fb923c", "#2dd4bf"];
    var h = 0, s = String(name || "pc");
    for (var i = 0; i < s.length; i++) { h = (h * 31 + s.charCodeAt(i)) >>> 0; }
    return pal[h % pal.length];
  }

  function renderNodeCard(nd, state, callbacks){
    if (nd.kind === "team-note" && window.__orchFlowNotesCard) { return window.__orchFlowNotesCard(nd, state, callbacks); }
    if (nd.kind === "orch-dev-chat" && window.__orchDevRenderCard) { return window.__orchDevRenderCard(nd, state, callbacks); }
    if (nd.kind === "codex-prototype" && window.__orchProtoCard) { return window.__orchProtoCard(nd, state, callbacks); }
    if ((nd.kind === "cycle-system" || nd.kind === "cycle-header" || nd.kind === "cycle-step") && window.__orchPlaygroundCyclesRender) {
      return window.__orchPlaygroundCyclesRender.renderCard(nd, state, callbacks, makeMark);
    }
    var card = el("div", "pg-node " + (nd.tone || ""));
    if (state.selectedId === nd.id) { card.classList.add("selected"); }
    if (state.highlightStalled && nd.bucket !== "stalled" && nd.bucket !== "decision") { card.classList.add("pg-dim"); }
    card.style.left = nd.x + "px"; card.style.top = nd.y + "px";
    card.style.width = nd.w + "px"; card.style.minHeight = nd.h + "px";
    card.setAttribute("tabindex", "0");
    card.setAttribute("data-pg-node", nd.id);

    var pcOwner = nd.pcOwner || state.hostOwner || "";
    if (pcOwner && nd.kind !== "idle") {
      var oCol = ownerAccent(pcOwner, !!nd.isRemote);
      var oTag = el("div", "pg-owner-tag" + (nd.isRemote ? " remote" : ""));
      oTag.style.setProperty("--owner-col", oCol);
      oTag.title = pcOwner + (nd.pcMachine ? (" \u00b7 " + nd.pcMachine) : "") + (nd.isRemote ? " (Remote PC)" : " (Host PC)");
      oTag.appendChild(el("span", "pg-owner-dot"));
      oTag.appendChild(el("span", "", pcOwner));
      if (nd.isRemote) { oTag.appendChild(el("span", "pg-owner-rem", "REMOTE")); }
      card.appendChild(oTag);
    }

    var head = el("div", "pg-node-head");
    var brand = el("div", "pg-node-brand");
    brand.appendChild(makeMark(nd.icon, 16));
    brand.appendChild(el("span", "", nd.brand));
    head.appendChild(brand);
    if (nd.kind === "capture" && nd.capture) {
      var pill = el("span", "pg-live-pill" + (state.isServer ? " on" : ""));
      pill.appendChild(el("span", "pg-live-dot"));
      pill.appendChild(el("span", "", nd.statusText));
      head.appendChild(pill);
    } else {
      head.appendChild(el("span", "pg-node-dots", "\u2026"));
    }
    card.appendChild(head);

    if (nd.kind === "capture" && nd.capture) {
      var hero = el("div", "pg-cap-hero");
      hero.title = "Click to open full-screen annotator & mark bugs for AI";
      var img = el("img");
      img.src = nd.capture.url; img.alt = nd.capture.name || "Live capture";
      img.width = 404; img.height = 196; img.loading = "lazy";
      hero.appendChild(img);
      hero.appendChild(el("span", "pg-cap-annot-pill", "\u270e Annotate & mark bugs"));
      hero.addEventListener("click", function(ev){
        if (callbacks.wasDragged && callbacks.wasDragged()) { return; }
        ev.stopPropagation();
        if (window.__orchPlaygroundAnnotate) { window.__orchPlaygroundAnnotate(nd.capture, nd.sysId); }
      });
      card.appendChild(hero);
      var meta = el("div", "pg-cap-meta");
      meta.appendChild(el("span", "pg-cap-name", nd.capture.name));
      meta.appendChild(el("span", "", nd.capture.timeShort || nd.capture.thread || ""));
      card.appendChild(meta);
      if (nd.captures && nd.captures.length > 1) {
        var strip = el("div", "pg-filmstrip");
        nd.captures.forEach(function(cap, idx){
          if (idx > 0) { strip.appendChild(el("span", "pg-frame-sep", "\u203a")); }
          var fb = el("button", "pg-frame-btn"); fb.type = "button";
          fb.setAttribute("aria-pressed", idx === state.frameIdx ? "true" : "false");
          fb.title = cap.name;
          var ti = el("img"); ti.src = cap.url; ti.alt = cap.name; ti.width = 82; ti.height = 50; ti.loading = "lazy";
          fb.appendChild(ti);
          fb.addEventListener("click", function(ev){ ev.stopPropagation(); callbacks.onPickFrame(idx); });
          strip.appendChild(fb);
        });
        card.appendChild(strip);
      }
    } else if ((nd.kind === "tree-lead" || nd.kind === "tree-subchat" || nd.kind === "tree-subagent" || nd.kind === "tree-doing") && window.__orchPlaygroundPyramid) {
      window.__orchPlaygroundPyramid.renderCardBody(card, nd, renderPlanList);
    } else if (nd.kind === "work-output") {
      var stW = el("div", "pg-node-status " + nd.statusClass);
      stW.appendChild(el("span", "dot")); stW.appendChild(el("span", "", nd.statusText));
      card.appendChild(stW);
      if (nd.checklist && nd.checklist.length) {
        card.appendChild(renderPlanList(nd.checklist));
      }
      if (nd.activeSubagents > 0) {
        card.appendChild(el("div", "pg-sub-pill", "\u25cf " + nd.activeSubagents + " subagent" + (nd.activeSubagents > 1 ? "s" : "") + " working"));
      }
      if (nd.summary) {
        card.appendChild(el("div", "pg-node-box", nd.summary));
      }
      if (!nd.checklist || !nd.checklist.length) {
        var list = el("div", "pg-out-list");
        (nd.workItems || []).forEach(function(it){
          var row = el("div", "pg-out-row");
          var dot = el("span", "pg-out-tag " + it.statusClass, it.bucket === "running" ? "\u25cf" : (it.bucket === "stalled" ? "!" : "?"));
          row.appendChild(dot);
          row.appendChild(el("span", "pg-out-txt", it.title + (it.elapsed ? (" (" + it.elapsed + ")") : "")));
          list.appendChild(row);
        });
        if (list.childNodes.length) { card.appendChild(list); }
      }
    } else if (nd.kind === "review") {
      var st = el("div", "pg-node-status " + nd.statusClass);
      st.appendChild(el("span", "dot")); st.appendChild(el("span", "", nd.statusText));
      card.appendChild(st);
      if (nd.capture) {
        var crop = el("div", "pg-rev-crop");
        crop.title = "Click to open full-screen annotator & mark bugs for AI";
        var ci = el("img"); ci.src = nd.capture.url; ci.alt = "Review crop";
        ci.width = 244; ci.height = 112; ci.loading = "lazy";
        crop.appendChild(ci); crop.appendChild(el("div", "pg-reticle"));
        crop.appendChild(el("span", "pg-cap-annot-pill", "\u270e Mark"));
        crop.addEventListener("click", function(ev){
          if (callbacks.wasDragged && callbacks.wasDragged()) { return; }
          ev.stopPropagation();
          if (window.__orchPlaygroundAnnotate) { window.__orchPlaygroundAnnotate(nd.capture, nd.sysId); }
        });
        card.appendChild(crop);
      }
      card.appendChild(el("div", "pg-node-box", nd.title || nd.summary));
    } else {
      if (nd.kind === "lead") { card.appendChild(el("div", "pg-node-title", nd.title)); }
      else if (nd.title && nd.title !== nd.brand) { card.appendChild(el("div", "pg-node-title", nd.title)); }
      var st2 = el("div", "pg-node-status " + nd.statusClass);
      st2.appendChild(el("span", "dot"));
      st2.appendChild(el("span", "", nd.statusText + (nd.elapsed ? (" \u00b7 " + nd.elapsed) : "")));
      card.appendChild(st2);
      card.appendChild(el("div", "pg-node-box", nd.stallReason || nd.summary || ""));
      if (nd.hasWave) {
        var w = el("div", "pg-wave");
        [5,10,16,8,14,18,11,6,15,17,9,13,18,10,7,14,16,9,12,6].forEach(function(h){
          var bar = el("span"); bar.style.height = h + "px"; w.appendChild(bar);
        });
        card.appendChild(w);
      }
    }

    var pick = function(){ if (callbacks.wasDragged && callbacks.wasDragged()) { return; } callbacks.onSelectNode(nd); };
    card.addEventListener("click", pick);
    card.addEventListener("keydown", function(ev){ if (ev.key === "Enter" || ev.key === " ") { ev.preventDefault(); callbacks.onSelectNode(nd); } });
    return card;
  }

  function packGraphLayout(nodesHost, graph, customPos){
    if (!nodesHost || !graph || !graph.nodes.length) { return; }
    if (graph.isSystems && window.__orchPlaygroundCycles) {
      window.__orchPlaygroundCycles.packLayout(nodesHost, graph, customPos);
      return;
    }
    if (graph.isPyramid && window.__orchPlaygroundPyramid) {
      window.__orchPlaygroundPyramid.packLayout(nodesHost, graph, customPos);
      return;
    }
    var els = {};
    nodesHost.querySelectorAll("[data-pg-node]").forEach(function(c){ els[c.getAttribute("data-pg-node")] = c; });
    var byCol = { 1: [], 2: [], 3: [], 4: [] };
    graph.nodes.forEach(function(n){
      var c = els[n.id];
      if (c && c.offsetHeight > 0) { n.h = c.offsetHeight; }
      if (byCol[n.col]) { byCol[n.col].push(n); }
    });
    var gap = 22;
    [2, 4].forEach(function(col){
      var y = 82;
      byCol[col].forEach(function(n){
        n.y = y;
        if (els[n.id]) { els[n.id].style.top = y + "px"; }
        y += n.h + gap;
      });
    });
    var col2 = byCol[2];
    var midY = col2.length ? Math.round((col2[0].y + (col2[col2.length - 1].y + col2[col2.length - 1].h)) / 2) : 240;
    [1, 3].forEach(function(col){
      if (!byCol[col].length) { return; }
      var n = byCol[col][0];
      n.y = Math.max(82, midY - Math.round(n.h / 2));
      if (els[n.id]) { els[n.id].style.top = n.y + "px"; }
    });
    if (customPos) {
      graph.nodes.forEach(function(n){
        var p = customPos[n.id];
        if (!p) { return; }
        n.x = p.x; n.y = p.y;
        if (els[n.id]) { els[n.id].style.left = Math.round(p.x) + "px"; els[n.id].style.top = Math.round(p.y) + "px"; }
      });
    }
  }
'@
}
