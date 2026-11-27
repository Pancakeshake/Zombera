# OrchPlaygroundPyramidScript.ps1 - 4-Tier Top-Down Pyramid Family-Tree workflow layout.
# Tier 1: Lead Chat (Apex) -> Tier 2: Sub-Chats -> Tier 3: Spawned Subagents & Nested Chats
# -> Tier 4: Most Recent Debuggable Image (click to annotate) + Currently Doing & Live Plan.
# Pure DOM (createElement/textContent only), zero external URLs. Windows PowerShell 5.1 only.

function Get-OrchPlaygroundPyramidScript {
@'
(function(){
  "use strict";
  function el(tag, cls, txt){
    var n = document.createElement(tag);
    if (cls) { n.className = cls; }
    if (txt !== undefined && txt !== null) { n.textContent = String(txt); }
    return n;
  }
  function fmtAgeShort(sec){
    var n = Number(sec);
    if (!isFinite(n) || n < 0) { return ""; }
    if (n < 60) { return "just now"; }
    if (n < 3600) { return Math.floor(n / 60) + "m ago"; }
    if (n < 86400) { return Math.floor(n / 3600) + "h ago"; }
    return Math.floor(n / 86400) + "d ago";
  }
  function statusMeta(item){
    var st = String((item && item.status) || "").toLowerCase();
    var cat = String((item && item.statusCategory) || "").toLowerCase();
    if (item && item.running) { return { bucket: "running", cls: "running", tone: "tone-running", color: "#34d399", marker: "pg-arr-green", label: "Running" }; }
    if (st === "blocked" || cat === "blocked") { return { bucket: "stalled", cls: "stalled", tone: "tone-stalled", color: "#f87171", marker: "pg-arr-red", label: "Blocked", halt: "!" }; }
    if (st === "review ready" || cat === "review_ready") { return { bucket: "decision", cls: "decision", tone: "tone-decision", color: "#f59e0b", marker: "pg-arr-amber", label: "Review ready", halt: "?" }; }
    if (st === "waiting" || cat === "waiting") { return { bucket: "stalled", cls: "waiting", tone: "tone-decision", color: "#f59e0b", marker: "pg-arr-amber", label: "Waiting" }; }
    if (st === "completed" || cat === "completed") { return { bucket: "idle", cls: "capture", tone: "tone-capture", color: "#64748b", marker: "pg-arr-muted", label: "Completed" }; }
    return { bucket: "idle", cls: "capture", tone: "tone-capture", color: "#64748b", marker: "pg-arr-muted", label: item && item.status ? item.status : "Idle" };
  }
  function treeMatchesSystem(tree, sysId){
    if (!tree || sysId === "all") { return true; }
    var hay = String(tree.title || "") + " " + String(tree.doing || "") + " " +
      (tree.children || []).map(function(c){ return c.title || ""; }).join(" ");
    if (sysId === "world") { return /world builder|wb lab|seed|terrain|road|coastal/i.test(hay); }
    if (sysId === "props") { return /prop|shared texture|meshy|colour variant|foliage/i.test(hay); }
    if (sysId === "buildings") { return /house|building|blender kits from generator/i.test(hay); }
    if (sysId === "characters") { return /character|garment|shirt|uma|rig/i.test(hay); }
    if (sysId === "gameplay") { return /combat|stealth|weapon|vehicle|ai/i.test(hay); }
    if (sysId === "testing") { return /test|audit|bench|verify|repeat-issue/i.test(hay); }
    return false;
  }
  function pickLeadTree(trees, state){
    if (!Array.isArray(trees) || !trees.length) { return null; }
    if (state.leadTreeId) {
      var explicit = trees.filter(function(t){ return t.sessionId === state.leadTreeId; })[0];
      if (explicit && (state.sysId === "all" || treeMatchesSystem(explicit, state.sysId))) { return explicit; }
    }
    var matched = trees.filter(function(t){ return treeMatchesSystem(t, state.sysId); });
    if (matched.length) {
      matched.sort(function(a, b){
        var ak = (a.children || []).length, bk = (b.children || []).length;
        if (ak !== bk) { return bk - ak; }
        return (a.ageSeconds || 0) - (b.ageSeconds || 0);
      });
      return matched[0];
    }
    if (state.sysId === "all") { return trees[0]; }
    return null;
  }

  function filterTreesByOwner(trees, state){
    var of = state.ownerFilter || "all";
    if (!Array.isArray(trees) || of === "all") { return Array.isArray(trees) ? trees : []; }
    var low = String(of).toLowerCase();
    return trees.filter(function(t){ return String(t.owner || state.hostOwner || "").toLowerCase() === low; });
  }
  function pickIconForNode(item, fallback){
    var p = String((item && item.provider) || "").toLowerCase();
    if (p === "antigravity" || p === "codex" || p === "deepseek" || p === "unity" || p === "blender") { return p; }
    var ttl = String((item && item.title) || "");
    if (/blender/i.test(ttl)) { return "blender"; }
    if (/unity|seed/i.test(ttl)) { return "unity"; }
    return fallback || "claude";
  }

  function renderBar(trees, state, onChange){
    var bar = document.getElementById("pg-tree-bar");
    if (!bar) { return; }
    bar.textContent = "";
    var isPyr = state.layoutMode === "pyramid";
    var modeWrap = el("div", "pg-tree-seg");
    var sysBtn = el("button", "pg-tree-pill", "\u25be Game Systems"); sysBtn.type = "button";
    sysBtn.setAttribute("aria-pressed", state.layoutMode === "systems" ? "true" : "false");
    sysBtn.addEventListener("click", function(){ state.layoutMode = "systems"; state.nodePos = {}; onChange(true); });
    modeWrap.appendChild(sysBtn);
    if (window.__orchPlaygroundCyclesRender && window.__orchPlaygroundCyclesRender.renderAiViewDropdown) {
      window.__orchPlaygroundCyclesRender.renderAiViewDropdown(modeWrap, state, onChange);
    }
    bar.appendChild(modeWrap);
    if (state.layoutMode === "systems" && window.__orchPlaygroundCycles) {
      var cat = window.__orchPlaygroundCycles.getCatalog(state);
      var anyOpen = cat.systems.some(function(s){ return state.expandedSystems && state.expandedSystems[s.id]; });
      var expBtn = el("button", "pg-tree-pill expand-btn", anyOpen ? "Collapse All" : "Expand All"); expBtn.type = "button";
      expBtn.addEventListener("click", function(){ state.expandedSystems = {}; state.expandedCycles = {}; if (!anyOpen) { cat.systems.forEach(function(s){ state.expandedSystems[s.id] = true; }); cat.cycles.forEach(function(c){ state.expandedCycles[c.id] = true; }); } state.cycleId = "all"; state.sysId = "all"; state.nodePos = {}; onChange(true); });
      bar.appendChild(expBtn);
    }

    /* Connected PCs / Owner Filter pills */
    var peers = (Array.isArray(state.livePeers) && state.livePeers.length)
      ? state.livePeers
      : [{ owner: state.hostOwner || "Cody", machineName: state.hostMachine || "", isHost: true, online: true, treeCount: (trees || []).length }];
    bar.appendChild(el("span", "pg-peer-sep"));
    if (peers.length > 1) {
      var allB = el("button", "pg-peer-pill", "All PCs (" + peers.length + ")"); allB.type = "button";
      allB.setAttribute("aria-pressed", (state.ownerFilter || "all") === "all" ? "true" : "false");
      allB.addEventListener("click", function(){ state.ownerFilter = "all"; state.leadTreeId = ""; state.nodePos = {}; onChange(true); });
      bar.appendChild(allB);
    }
    peers.forEach(function(pr){
      var pb = el("button", "pg-peer-pill"); pb.type = "button";
      pb.setAttribute("aria-pressed", String(state.ownerFilter || "all").toLowerCase() === String(pr.owner || "").toLowerCase() ? "true" : "false");
      pb.title = (pr.owner || "PC") + (pr.machineName ? (" \u00b7 " + pr.machineName) : "") + (pr.isHost ? " (Host)" : (pr.online ? " (Online)" : " (Offline)"));
      pb.appendChild(el("span", "pg-peer-dot" + (pr.online ? " on" : "")));
      pb.appendChild(el("span", "", (pr.owner || "PC") + (pr.isHost ? " (Host)" : "")));
      pb.addEventListener("click", function(){
        var cur = String(state.ownerFilter || "all").toLowerCase();
        var next = cur === String(pr.owner || "").toLowerCase() ? "all" : String(pr.owner || "all");
        state.ownerFilter = next; state.leadTreeId = ""; state.nodePos = {}; onChange(true);
      });
      bar.appendChild(pb);
    });
    var linkBtn = el("button", "pg-link-pc-btn", state.showLinkTip ? "Hide Link PC" : "+ Link PC"); linkBtn.type = "button";
    linkBtn.title = "Show 1-line command to stream Claude / Antigravity / Codex chats from another PC";
    linkBtn.addEventListener("click", function(){ state.showLinkTip = !state.showLinkTip; onChange(false); });
    bar.appendChild(linkBtn);

    var filteredTrees = filterTreesByOwner(trees, state);
    if (isPyr && filteredTrees.length) {
      bar.appendChild(el("span", "pg-peer-sep"));
      var active = pickLeadTree(filteredTrees, state);
      var shownTrees = filteredTrees.filter(function(t){ return (t.children && t.children.length > 0) || t.running || t.isRemote; }).slice(0, 6);
      if (!shownTrees.length) { shownTrees = filteredTrees.slice(0, 4); }
      shownTrees.forEach(function(t){
        var cnt = (t.children || []).length;
        var pfx = t.isRemote && t.owner ? ("[" + t.owner + "] ") : "";
        var lbl = pfx + String(t.title || "Lead").slice(0, 28) + (cnt > 0 ? (" (" + cnt + ")") : "");
        var b = el("button", "pg-tree-pill lead-pick", lbl); b.type = "button";
        b.setAttribute("aria-pressed", active && active.sessionId === t.sessionId ? "true" : "false");
        b.title = (t.owner ? (t.owner + " \u00b7 ") : "") + t.title + (t.doing ? (" \u2014 " + t.doing) : "");
        b.addEventListener("click", function(){
          state.leadTreeId = t.sessionId;
          state.selectedId = "tree-lead:" + t.sessionId;
          state.nodePos = {};
          onChange(true);
        });
        bar.appendChild(b);
      });

      if (active && (active.children || []).length > 8) {
        var exp = el("button", "pg-tree-pill expand-btn", state.expandAllSubs ? "Show top 8 sub-chats" : ("Show all " + active.children.length + " sub-chats"));
        exp.type = "button";
        exp.addEventListener("click", function(){
          state.expandAllSubs = !state.expandAllSubs;
          state.nodePos = {};
          onChange(true);
        });
        bar.appendChild(exp);
      }
    }

    var hostHdr = bar.parentNode || bar;
    var oldTip = hostHdr.querySelector(".pg-link-tip");
    if (oldTip) { oldTip.parentNode.removeChild(oldTip); }
    if (state.showLinkTip) {
      var cmd = "powershell -NoProfile -ExecutionPolicy Bypass -File scripts\\orch\\Start-RemoteAgentReporter.ps1 -HubUrl \"" + window.location.origin + "\" -Owner \"Eve\" -SaveConfig";
      var tip = el("div", "pg-link-tip", "Run on PC 2:  " + cmd);
      tip.title = "Click to copy command";
      tip.addEventListener("click", function(){
        if (navigator.clipboard && navigator.clipboard.writeText) { navigator.clipboard.writeText(cmd).catch(function(){ }); }
      });
      hostHdr.appendChild(tip);
    }
  }

  function buildPyramidGraph(model, state){
    var sys = model.sysById[state.sysId] || model.systems[0];
    var trees = filterTreesByOwner(state.liveTrees, state);
    var leadTree = pickLeadTree(trees, state);
    var hostOwner = state.hostOwner || "Cody";
    var hostMachine = state.hostMachine || "";
    var allJobs = model.jobs.filter(function(j){ return state.sysId === "all" || j.sysId === state.sysId; });
    var caps = model.captures.filter(function(c){ return state.sysId === "all" || c.sysId === state.sysId; });
    if (!caps.length && state.sysId !== "all") { caps = model.captures.slice(0, 6); }
    if (state.frameIdx >= caps.length) { state.frameIdx = 0; }
    var activeCap = caps[state.frameIdx] || null;
    var nodes = [], edges = [];
    var runCnt = 0, stallCnt = 0, decCnt = 0;

    /* Prepare Tier 1 (Lead) + Tier 2 (Sub-Chats) + Tier 3 (Subagents / Nested Children) */
    var tier1Node = null, tier2Nodes = [], tier3Nodes = [];
    var subChats = [];
    if (leadTree) {
      var lm = statusMeta(leadTree);
      if (lm.bucket === "running") { runCnt++; }
      else if (lm.bucket === "stalled") { stallCnt++; }
      else if (lm.bucket === "decision") { decCnt++; stallCnt++; }

      var kidCount = (leadTree.children || []).length;
      var lOwner = leadTree.owner || hostOwner;
      var lMach = leadTree.machine || hostMachine;
      var lRem = !!leadTree.isRemote;
      tier1Node = {
        id: "tree-lead:" + leadTree.sessionId, tier: 1, col: 1, x: 0, y: 112, w: 390, h: 158,
        kind: "tree-lead", bucket: lm.bucket, tone: lm.bucket === "running" ? "tone-running" : (lm.bucket === "stalled" ? "tone-stalled" : "tone-claude"),
        icon: pickIconForNode(leadTree, "claude"), brand: "Lead Chat" + (kidCount ? (" \u00b7 " + kidCount + " sub-chats") : ""),
        title: leadTree.title, statusText: lm.label, statusClass: lm.cls,
        summary: leadTree.doing || leadTree.activeTool || "Lead coordinator chat",
        doing: leadTree.doing || "", needsAction: leadTree.needsAction || "",
        activeTool: leadTree.activeTool || "", checklist: leadTree.checklist || [],
        subagents: leadTree.subagents || [], ageText: fmtAgeShort(leadTree.ageSeconds),
        hasWave: !!leadTree.running, sysId: sys.id, thread: "grandplan",
        owner: lOwner, pcOwner: lOwner, pcMachine: lMach, isRemote: lRem
      };
      nodes.push(tier1Node);

      var rawKids = (leadTree.children || []).filter(function(c){
        if (state.search) {
          var hay = ((c.title || "") + " " + (c.doing || "") + " " + (c.status || "") + " " + (c.owner || "")).toLowerCase();
          if (hay.indexOf(state.search) < 0) { return false; }
        }
        if (state.filter === "running") { return !!c.running; }
        if (state.filter === "stalled") { return c.statusCategory === "blocked" || c.statusCategory === "review_ready"; }
        if (state.filter === "decision") { return c.statusCategory === "review_ready" || !!c.needsAction; }
        return true;
      });
      if (!rawKids.length && (leadTree.children || []).length) { rawKids = leadTree.children; }
      var limit = state.expandAllSubs ? 24 : 8;
      subChats = rawKids.slice(0, limit);

      subChats.forEach(function(c){
        var cm = statusMeta(c);
        if (cm.bucket === "running") { runCnt++; }
        else if (cm.bucket === "stalled") { stallCnt++; }
        else if (cm.bucket === "decision") { decCnt++; stallCnt++; }
        var sCount = (c.subagents || []).length + (c.children || []).length;
        var cOwner = c.owner || lOwner, cMach = c.machine || lMach, cRem = (c.isRemote !== undefined) ? !!c.isRemote : lRem;
        var nd = {
          id: "tree-sub:" + c.sessionId, tier: 2, col: 2, x: 0, y: 0, w: 256, h: 146,
          kind: "tree-subchat", bucket: cm.bucket, tone: cm.tone,
          icon: pickIconForNode(c, "claude"),
          brand: "Sub-Chat" + (sCount ? (" \u00b7 +" + sCount) : ""),
          title: c.title, statusText: cm.label, statusClass: cm.cls,
          summary: c.doing || c.activeTool || cm.label,
          doing: c.doing || "", needsAction: c.needsAction || "",
          activeTool: c.activeTool || "", checklist: c.checklist || [],
          subagents: c.subagents || [], nestedChildren: c.children || [],
          ageText: fmtAgeShort(c.ageSeconds), hasWave: !!c.running,
          sysId: sys.id, thread: "grandplan", owner: cOwner, pcOwner: cOwner, pcMachine: cMach, isRemote: cRem
        };
        nodes.push(nd); tier2Nodes.push(nd);
        edges.push({ from: tier1Node, to: nd, treeEdge: true, color: cm.color, marker: cm.marker, active: !!c.running, stalled: cm.bucket === "stalled" || cm.bucket === "decision", haltIcon: cm.halt || "" });

        /* Tier 3: Subagents + Nested child chats directly connected to THIS sub-chat */
        (c.children || []).slice(0, 2).forEach(function(gc){
          var gcm = statusMeta(gc);
          var gnd = {
            id: "tree-child:" + gc.sessionId, tier: 3, parentNodeId: nd.id, col: 3, x: 0, y: 0, w: 224, h: 118,
            kind: "tree-subagent", bucket: gcm.bucket, tone: gcm.tone,
            icon: pickIconForNode(gc, "claude"), brand: "Child Chat", title: gc.title,
            statusText: gcm.label, statusClass: gcm.cls,
            summary: gc.doing || gcm.label, doing: gc.doing || "",
            activeTool: gc.activeTool || "", ageText: fmtAgeShort(gc.ageSeconds),
            sysId: sys.id, thread: "grandplan", owner: gc.owner || cOwner, pcOwner: gc.owner || cOwner, pcMachine: gc.machine || cMach, isRemote: (gc.isRemote !== undefined) ? !!gc.isRemote : cRem
          };
          nodes.push(gnd); tier3Nodes.push(gnd);
          edges.push({ from: nd, to: gnd, treeEdge: true, color: gcm.color, marker: gcm.marker, active: !!gc.running, stalled: gcm.bucket === "stalled" });
        });
        (c.subagents || []).slice(0, 2).forEach(function(sa){
          var isRun = !!sa.running;
          var colr = isRun ? "#34d399" : "#38bdf8";
          var snd = {
            id: "tree-sa:" + c.sessionId + ":" + sa.id, tier: 3, parentNodeId: nd.id, col: 3, x: 0, y: 0, w: 224, h: 116,
            kind: "tree-subagent", bucket: isRun ? "running" : "idle", tone: isRun ? "tone-running" : "tone-subagent",
            icon: "codex", brand: "Subagent \u00b7 " + (sa.agentType || "agent") + (sa.model ? (" \u00b7 " + sa.model) : ""),
            title: sa.description || sa.id,
            statusText: isRun ? "Running" : (sa.finished ? "Finished" : "Idle"),
            statusClass: isRun ? "running" : "capture",
            summary: sa.doing || (sa.finished ? "Completed subagent task" : "Subagent worker"),
            doing: sa.doing || "", ageText: fmtAgeShort(sa.ageSeconds),
            hasWave: isRun, sysId: sys.id, thread: "grandplan",
            owner: sa.owner || cOwner, pcOwner: sa.owner || cOwner, pcMachine: sa.machine || cMach, isRemote: (sa.isRemote !== undefined) ? !!sa.isRemote : cRem
          };
          nodes.push(snd); tier3Nodes.push(snd);
          edges.push({ from: nd, to: snd, treeEdge: true, color: colr, marker: isRun ? "pg-arr-green" : "pg-arr-cyan", active: isRun, dashed: !isRun });
        });
      });

      /* Lead's own subagents if none shown from sub-chats */
      if (!tier3Nodes.length && (leadTree.subagents || []).length) {
        leadTree.subagents.slice(0, 3).forEach(function(sa){
          var isRun = !!sa.running;
          var snd = {
            id: "tree-sa:lead:" + sa.id, tier: 3, parentNodeId: tier1Node.id, col: 3, x: 0, y: 0, w: 228, h: 116,
            kind: "tree-subagent", bucket: isRun ? "running" : "idle", tone: isRun ? "tone-running" : "tone-subagent",
            icon: "codex", brand: "Lead Subagent \u00b7 " + (sa.agentType || "agent"),
            title: sa.description || sa.id, statusText: isRun ? "Running" : "Finished",
            statusClass: isRun ? "running" : "capture", summary: sa.doing || "Subagent worker",
            doing: sa.doing || "", ageText: fmtAgeShort(sa.ageSeconds), sysId: sys.id, thread: "grandplan",
            owner: sa.owner || lOwner, pcOwner: sa.owner || lOwner, pcMachine: sa.machine || lMach, isRemote: (sa.isRemote !== undefined) ? !!sa.isRemote : lRem
          };
          nodes.push(snd); tier3Nodes.push(snd);
          edges.push({ from: tier1Node, to: snd, treeEdge: true, color: isRun ? "#34d399" : "#38bdf8", marker: isRun ? "pg-arr-green" : "pg-arr-cyan", active: isRun, dashed: !isRun });
        });
      }
    } else {
      /* Fallback pyramid from model.jobs when no Claude Desktop tree matches this system */
      allJobs.forEach(function(j){ if (j.bucket === "running") { runCnt++; } else if (j.bucket === "stalled") { stallCnt++; } else if (j.bucket === "decision") { decCnt++; stallCnt++; } });
      tier1Node = {
        id: "lead:" + sys.id, tier: 1, col: 1, x: 0, y: 112, w: 360, h: 146,
        kind: "tree-lead", bucket: runCnt > 0 ? "running" : "idle", tone: "tone-claude",
        icon: sys.icon || "claude", brand: "Lead Area", title: sys.label,
        statusText: runCnt > 0 ? ("Running (" + runCnt + ")") : "Monitoring",
        statusClass: runCnt > 0 ? "running" : "capture",
        summary: allJobs.length ? allJobs[0].summary : "Select a lead tree above or dispatch work below.",
        doing: allJobs.length ? allJobs[0].summary : "", sysId: sys.id, thread: "grandplan",
        owner: hostOwner, pcOwner: hostOwner, pcMachine: hostMachine, isRemote: false
      };
      nodes.push(tier1Node);
      allJobs.slice(0, 6).forEach(function(j){
        var nd = {
          id: j.id, tier: 2, col: 2, x: 0, y: 0, w: 248, h: 136,
          kind: "tree-subchat", bucket: j.bucket, tone: j.bucket === "running" ? "tone-running" : (j.bucket === "stalled" ? "tone-stalled" : "tone-capture"),
          icon: j.icon, brand: j.brand, title: j.title, statusText: j.badge, statusClass: j.statusClass,
          summary: j.summary, doing: j.summary, activeTool: j.activeTool || "", checklist: j.checklist || [],
          ageText: j.ageText || "", hasWave: j.bucket === "running", sysId: j.sysId, thread: j.thread || "grandplan",
          owner: j.pcOwner || hostOwner, pcOwner: j.pcOwner || hostOwner, pcMachine: j.pcMachine || hostMachine, isRemote: !!j.isRemote
        };
        nodes.push(nd); tier2Nodes.push(nd);
        var colr = j.bucket === "running" ? "#34d399" : (j.bucket === "stalled" ? "#f87171" : "#64748b");
        edges.push({ from: tier1Node, to: nd, treeEdge: true, color: colr, marker: j.bucket === "running" ? "pg-arr-green" : "pg-arr-muted", active: j.bucket === "running" });
      });
    }

    /* Tier 4 (Base of Pyramid): Most Recent Debuggable Image + Live "Currently Doing" Agent Card */
    var focusNode = nodes.filter(function(n){ return n.id === state.selectedId && (n.tier === 1 || n.tier === 2 || n.tier === 3); })[0]
      || tier2Nodes.filter(function(n){ return n.bucket === "running"; })[0]
      || tier1Node;

    var debugCapNode = {
      id: "capture:" + sys.id, tier: 4, col: 4, x: 0, y: 0, w: 456, h: activeCap ? 336 : 196,
      kind: activeCap ? "capture" : "work-output", bucket: "capture", tone: "tone-capture",
      icon: "unity", brand: "Most recent debuggable image",
      title: activeCap ? activeCap.name : "No capture image yet",
      statusText: activeCap ? "Click image to debug & mark bugs" : "Waiting for capture",
      statusClass: activeCap ? "running" : "capture",
      summary: activeCap ? (activeCap.caption || activeCap.thread || "Click to annotate bugs and send straight to AI") : "Captures from World Builder, Props, or Buildings appear here for 1-click visual debugging.",
      capture: activeCap, captures: caps.slice(0, 6), sysId: sys.id,
      thread: activeCap ? activeCap.thread : "grandplan"
    };
    var doingNode = {
      id: "doing:" + (focusNode ? focusNode.id : sys.id), tier: 4, col: 4, x: 0, y: 0, w: 420, h: 256,
      kind: "tree-doing", bucket: focusNode ? focusNode.bucket : "idle",
      tone: focusNode && focusNode.bucket === "running" ? "tone-running" : (focusNode && focusNode.bucket === "stalled" ? "tone-stalled" : "tone-review"),
      icon: focusNode ? focusNode.icon : "claude",
      brand: "Currently doing \u00b7 " + (focusNode ? focusNode.brand : "Agent"),
      title: focusNode ? focusNode.title : sys.label,
      statusText: focusNode ? (focusNode.statusText + (focusNode.ageText ? (" \u00b7 " + focusNode.ageText) : "")) : "Idle",
      statusClass: focusNode ? focusNode.statusClass : "capture",
      doing: focusNode ? (focusNode.doing || focusNode.summary || "") : "",
      needsAction: focusNode ? (focusNode.needsAction || "") : "",
      activeTool: focusNode ? (focusNode.activeTool || "") : "",
      checklist: focusNode ? (focusNode.checklist || []) : [],
      sysId: sys.id, thread: (focusNode && focusNode.thread) || "grandplan",
      owner: (focusNode && focusNode.owner) || hostOwner,
      pcOwner: (focusNode && focusNode.pcOwner) || hostOwner,
      pcMachine: (focusNode && focusNode.pcMachine) || hostMachine,
      isRemote: !!(focusNode && focusNode.isRemote)
    };
    nodes.push(debugCapNode, doingNode);

    var anchorFrom = focusNode || tier1Node;
    var baseSources = tier3Nodes.length ? tier3Nodes.slice(0, 2) : (tier2Nodes.length ? [anchorFrom] : [tier1Node]);
    edges.push({ from: anchorFrom, to: debugCapNode, treeEdge: true, color: "#a78bfa", marker: "pg-arr-purple", badge: !!activeCap, active: !!(anchorFrom && anchorFrom.bucket === "running") });
    edges.push({ from: anchorFrom, to: doingNode, treeEdge: true, color: "#34d399", marker: "pg-arr-green", active: !!(anchorFrom && anchorFrom.bucket === "running") });
    if (baseSources.length && baseSources[0] !== anchorFrom) {
      edges.push({ from: baseSources[0], to: debugCapNode, treeEdge: true, color: "#64748b", marker: "pg-arr-muted", dashed: true });
    }

    if (window.__orchDevInjectNode) { window.__orchDevInjectNode(nodes, edges, tier1Node, sys, state); }
    if (window.__orchProtoInject) { window.__orchProtoInject(nodes, edges, tier1Node, sys, state); }
    if (window.__orchFlowNotesInject) { window.__orchFlowNotesInject(nodes, edges, tier1Node, sys, state); }

    return {
      isPyramid: true, nodes: nodes, edges: edges, sys: sys,
      counts: { run: runCnt, stall: stallCnt, dec: decCnt }
    };
  }

  function packPyramidLayout(nodesHost, graph, customPos){
    var els = {};
    nodesHost.querySelectorAll("[data-pg-node]").forEach(function(c){ els[c.getAttribute("data-pg-node")] = c; });
    graph.nodes.forEach(function(n){
      var c = els[n.id];
      if (c && c.offsetHeight > 0) { n.h = c.offsetHeight; }
    });
    var t1 = graph.nodes.filter(function(n){ return n.tier === 1; });
    var t2 = graph.nodes.filter(function(n){ return n.tier === 2; });
    var t3 = graph.nodes.filter(function(n){ return n.tier === 3; });
    var t4 = graph.nodes.filter(function(n){ return n.tier === 4; });
    var extras = graph.nodes.filter(function(n){ return !n.tier; });

    var gapX = 24, gapY = 58;
    var rowSize = t2.length <= 5 ? Math.max(1, t2.length) : 4;
    var maxCols = Math.min(rowSize, Math.max(1, t2.length));
    var t2RowW = maxCols * 256 + Math.max(0, maxCols - 1) * gapX;
    var t3RowW = t3.length * 224 + Math.max(0, t3.length - 1) * 20;
    var t4RowW = t4.reduce(function(acc, n){ return acc + n.w; }, 0) + Math.max(0, t4.length - 1) * 28;
    var totalW = Math.max(960, t2RowW, t3RowW, t4RowW) + 120;
    var cx = Math.round(totalW / 2);

    var curY = 116;
    function placeCenteredRow(arr, y, gx){
      var rowW = arr.reduce(function(acc, n){ return acc + n.w; }, 0) + Math.max(0, arr.length - 1) * gx;
      var x = Math.round(cx - rowW / 2);
      var maxH = 0;
      arr.forEach(function(n){
        n.x = x; n.y = y;
        if (els[n.id]) { els[n.id].style.left = x + "px"; els[n.id].style.top = y + "px"; }
        x += n.w + gx;
        if (n.h > maxH) { maxH = n.h; }
      });
      return y + maxH;
    }

    if (t1.length) { curY = placeCenteredRow(t1, curY, gapX) + gapY; }
    for (var i = 0; i < t2.length; i += rowSize) {
      var slice = t2.slice(i, i + rowSize);
      curY = placeCenteredRow(slice, curY, gapX) + (i + rowSize < t2.length ? 34 : gapY);
    }
    if (t3.length) { curY = placeCenteredRow(t3, curY, 20) + gapY; }
    if (t4.length) { curY = placeCenteredRow(t4, curY, 28) + 32; }

    /* Keep side extras (OrchDev, Codex Prototype, Area Notes) neatly beside Tier 1 apex */
    var exLeft = t1.length ? (t1[0].x + t1[0].w + 46) : (cx + 260);
    var exY = 104;
    extras.forEach(function(n){
      if (n.kind === "team-note") { return; }
      n.x = exLeft; n.y = exY;
      if (els[n.id]) { els[n.id].style.left = n.x + "px"; els[n.id].style.top = n.y + "px"; }
      exY += (n.h || 140) + 18;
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

  function renderTreeCardBody(card, nd, renderPlanList){
    var titleEl = el("div", "pg-node-title", nd.title || nd.brand);
    titleEl.title = nd.title || "";
    card.appendChild(titleEl);

    var st = el("div", "pg-node-status " + (nd.statusClass || "capture"));
    st.appendChild(el("span", "dot"));
    st.appendChild(el("span", "", (nd.statusText || "Idle") + (nd.ageText && nd.kind !== "tree-doing" ? (" \u00b7 " + nd.ageText) : "")));
    card.appendChild(st);

    if (nd.activeTool) {
      card.appendChild(el("div", "pg-tool-chip", "\u2699 " + nd.activeTool));
    }
    if (nd.needsAction) {
      card.appendChild(el("div", "pg-needs-chip", "Action: " + nd.needsAction));
    }
    var boxCls = nd.kind === "tree-doing" ? "pg-node-box pg-doing-box" : "pg-node-box";
    var bodyText = nd.doing || nd.summary || "No recent activity recorded.";
    card.appendChild(el("div", boxCls, bodyText));

    if (nd.kind === "tree-doing" && nd.checklist && nd.checklist.length && typeof renderPlanList === "function") {
      card.appendChild(renderPlanList(nd.checklist));
    }
    if (nd.hasWave) {
      var w = el("div", "pg-wave");
      [5,10,16,8,14,18,11,6,15,17,9,13,18,10,7,14,16,9,12,6].forEach(function(h){
        var bar = el("span"); bar.style.height = h + "px"; w.appendChild(bar);
      });
      card.appendChild(w);
    }
  }

  window.__orchPlaygroundPyramid = Object.freeze({
    renderBar: renderBar,
    buildGraph: buildPyramidGraph,
    packLayout: packPyramidLayout,
    renderCardBody: renderTreeCardBody
  });
})();
'@
}
