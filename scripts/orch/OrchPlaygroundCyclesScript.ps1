# OrchPlaygroundCyclesScript.ps1 - Collapsible Game Systems -> Development Cycles workflow graph.
# Renders Game Systems as collapsible root dropdown nodes on the dot-grid canvas; expanding a
# system drops out its Development Cycles (Offline Lab, Blender 5.1, Orch Hub, Unity Slot)
# with live matched AI chats, script chains, avg step speeds, and curved loop-back arrows.
# Pure DOM (zero innerHTML), zero external URLs. Windows PowerShell 5.1 only.

function Get-OrchPlaygroundCyclesScript {
@'
(function(){
  "use strict";

  var FALLBACK_SYSTEMS = [
    { id:"world", label:"World Gen, Roads & Terrain", icon:"unity", description:"Procedural worlds, terrain, roads, cities & streaming tiles" },
    { id:"props", label:"Props, Kits & Vehicles", icon:"blender", description:"Prop bakery, procedural Blender kits & URP vehicles" },
    { id:"buildings", label:"Buildings & Base Building", icon:"unity", description:"Modular houses, interiors, chunks & city catalogs" },
    { id:"characters", label:"Characters, Garments & UMA", icon:"blender", description:"UMA bodies, garment fit pipeline & zombie retopo" },
    { id:"gameplay", label:"Animation, Combat & Game Sim", icon:"claude", description:"UAL->UMA clips, weapons & shared SimCore" },
    { id:"orch-dev", label:"Orchestrator & Tooling", icon:"antigravity", description:"Grand Orchestrator Hub, Playground & Game Sim" }
  ];

  var FALLBACK_CYCLES = [
    {
      id:"offline-world-lab", systemId:"world", name:"Offline 2D/3D World Lab", env:"Offline Lab", icon:"claude", gate:"Zero Unity Lock",
      matchRegex:"wb-par|wb-opt|offline world|world builder lab|wb lab|cityphases|coastal|road.*lab",
      avgLoopSec:165, loopSpeedText:"2.8m", measured:false, sampleCount:0, lastStatus:"Ready",
      entryCommand:"tools\\offline-world\\wb-par -> scene.json + terrain.bin", docPath:"docs/world-builder-pipeline.md", neverDo:[],
      steps:[
        { id:"ai", kind:"ai-chats", label:"AI Chats & Subagents", tool:"Claude / Subagents", icon:"claude", scripts:["2d/3d offline World Builder Lab"], avgSec:95, avgText:"1.6m", measured:false, detail:"Designs road/terrain fixes in isolated lab." },
        { id:"gen", kind:"tool", label:"Offline World Generator", tool:"C# SimHost (wb-par)", icon:"unity", scripts:["A:\\ZomberaTemp\\wb-par","scene.json + terrain.bin"], avgSec:38, avgText:"38s", measured:false, detail:"Builds full world headlessly without Unity." },
        { id:"verify", kind:"verify", label:"2D/3D Visual & Metric Gate", tool:"Offline Probes", icon:"codex", scripts:["World Viewer pack","Clearance & slope checks"], avgSec:18, avgText:"18s", measured:false, detail:"Captures contact sheets & loops back on issues.", loopsBack:true },
        { id:"land", kind:"land", label:"Land to Live Assets/", tool:"Lab Landing Gate", icon:"unity", scripts:["Copy proven .cs -> Assets/"], avgSec:14, avgText:"14s", measured:false, detail:"Lands proven lab code into live." }
      ]
    },
    {
      id:"prop-bakery", systemId:"props", name:"Prop Bakery (Arch-Viz -> Low-Poly)", env:"Blender 5.1", icon:"blender", gate:"Blender Lock",
      matchRegex:"prop conversion|prop-conversion|prop_bake|run_convert|cgaxis|arch-viz",
      avgLoopSec:110, loopSpeedText:"1.8m", measured:false, sampleCount:0, lastStatus:"Ready",
      entryCommand:"python scripts\\blender\\props\\run_convert.py --workers 1", docPath:"docs/agents/pipelines.md", neverDo:[],
      steps:[
        { id:"ai", kind:"ai-chats", label:"Prop Conversion Chats", tool:"Claude / Codex", icon:"claude", scripts:["Prop conversion triage"], avgSec:35, avgText:"35s", measured:false, detail:"Selects props and reviews quarantine." },
        { id:"bake", kind:"tool", label:"Blender 5.1 Headless Bakery", tool:"Blender 5.1", icon:"blender", scripts:["scripts/blender/props/run_convert.py","prop_bake.py"], avgSec:55, avgText:"55s", measured:false, detail:"Decimates and bakes maps." },
        { id:"verify", kind:"verify", label:"1000-Tri/m Gate", tool:"convert-progress.json", icon:"codex", scripts:["convert-progress.json"], avgSec:6, avgText:"6s", measured:false, detail:"Checks pass=true & loops on quarantine.", loopsBack:true },
        { id:"export", kind:"land", label:"Export to Unity", tool:"orch asset export", icon:"unity", scripts:["orch asset export run"], avgSec:14, avgText:"14s", measured:false, detail:"Copies verified FBX preserving GUIDs." }
      ]
    }
  ];

  function fmtDurShort(sec){
    var n = Number(sec || 0);
    if (!isFinite(n) || n <= 0.001) { return "0s"; }
    if (n < 1) { return Math.round(n * 1000) + "ms"; }
    if (n < 60) { return n < 10 ? (n.toFixed(1) + "s") : (Math.round(n) + "s"); }
    if (n < 3600) { var m = n / 60; return m < 10 ? (m.toFixed(1) + "m") : (Math.round(m) + "m"); }
    return Math.floor(n / 3600) + "h " + Math.round((n % 3600) / 60) + "m";
  }

  function getCatalog(state){
    var live = state && state.liveCycles;
    var systems = (live && Array.isArray(live.systems) && live.systems.length) ? live.systems : FALLBACK_SYSTEMS;
    var cycles = (live && Array.isArray(live.cycles) && live.cycles.length) ? live.cycles : FALLBACK_CYCLES;
    return { systems: systems, cycles: cycles };
  }

  function compileRegex(pattern){
    if (!pattern) { return null; }
    try { return new RegExp(pattern, "i"); } catch (e) { return null; }
  }

  function collectAllChats(model, state){
    var out = [], seen = {};
    function pushChat(c){
      if (!c || !c.id) { return; }
      var k = String(c.id).toLowerCase();
      if (seen[k]) { return; }
      seen[k] = true;
      out.push(c);
    }
    var trees = Array.isArray(state && state.liveTrees) ? state.liveTrees : [];
    trees.forEach(function(t){
      if (!t || !t.sessionId) { return; }
      var runningKids = (t.children || []).filter(function(ch){ return ch && ch.running; }).length;
      pushChat({
        id: "sess:" + String(t.sessionId).toLowerCase(),
        sessionId: t.sessionId,
        title: String(t.title || "Lead chat"),
        summary: String(t.doing || t.status || ""),
        provider: String(t.provider || "claude"),
        running: !!(t.running || runningKids > 0),
        status: t.running ? "Running" : (runningKids > 0 ? ("Running (+" + runningKids + ")") : String(t.status || "Idle")),
        bucket: (t.running || runningKids > 0) ? "running" : (/block|stall/i.test(String(t.status || "")) ? "stalled" : (/review/i.test(String(t.status || "")) ? "decision" : "idle")),
        subCount: (t.children || []).length,
        owner: t.owner || state.hostOwner || "",
        isRemote: !!t.isRemote,
        checklist: t.checklist || [],
        rawJob: null
      });
    });
    ((model && model.jobs) || []).forEach(function(j){
      if (!j || !j.id) { return; }
      pushChat({
        id: j.id,
        sessionId: "",
        title: String(j.title || j.brand || "Worker"),
        summary: String(j.stallReason || j.summary || j.activeTool || ""),
        provider: String(j.icon || "claude"),
        running: j.bucket === "running",
        status: String(j.badge || j.bucket || "Idle"),
        bucket: j.bucket || "idle",
        subCount: Number(j.activeSubagents || 0),
        owner: j.pcOwner || state.hostOwner || "",
        isRemote: !!j.isRemote,
        sysId: j.sysId || "",
        checklist: j.checklist || [],
        rawJob: j
      });
    });
    return out;
  }

  function matchChatsToCycles(cycles, chats){
    var byCycle = {};
    var compiled = cycles.map(function(c){
      byCycle[c.id] = [];
      return { cycle: c, re: compileRegex(c.matchRegex) };
    });
    chats.forEach(function(ch){
      var titleOnly = String(ch.title || "");
      var hay = titleOnly + " " + String(ch.summary || "");
      var matched = null;
      // Match title first so e.g. "Game sim (Unity)" routes to Game Sim instead of a secondary keyword in summary
      for (var t = 0; t < compiled.length; t++) {
        if (compiled[t].re && compiled[t].re.test(titleOnly)) { matched = compiled[t].cycle; break; }
      }
      if (!matched) {
        for (var i = 0; i < compiled.length; i++) {
          if (compiled[i].re && compiled[i].re.test(hay)) { matched = compiled[i].cycle; break; }
        }
      }
      if (!matched && ch.sysId) {
        for (var j = 0; j < compiled.length; j++) {
          if (compiled[j].cycle.systemId === ch.sysId) { matched = compiled[j].cycle; break; }
        }
      }
      if (matched) { byCycle[matched.id].push(ch); }
    });
    Object.keys(byCycle).forEach(function(cid){
      byCycle[cid].sort(function(a, b){
        var ar = a.running ? 0 : (a.bucket === "decision" ? 1 : (a.bucket === "stalled" ? 2 : 3));
        var br = b.running ? 0 : (b.bucket === "decision" ? 1 : (b.bucket === "stalled" ? 2 : 3));
        if (ar !== br) { return ar - br; }
        return (b.subCount || 0) - (a.subCount || 0);
      });
    });
    return byCycle;
  }

  function ensureDefaultExpansion(state, systems, cycles, chatsByCycle){
    if (!state.expandedSystems) { state.expandedSystems = {}; }
    if (!state.expandedCycles) { state.expandedCycles = {}; }
    if (state.cyclesBootstrapped) { return; }
    state.cyclesBootstrapped = true;
    var bestSys = systems[0] ? systems[0].id : "world";
    var bestCycle = cycles[0] ? cycles[0].id : "";
    var bestScore = -1;
    cycles.forEach(function(c){
      var list = chatsByCycle[c.id] || [];
      var run = list.filter(function(x){ return x.running; }).length;
      var score = run * 10 + list.length + (c.measured ? 2 : 0);
      if (score > bestScore) { bestScore = score; bestSys = c.systemId; bestCycle = c.id; }
    });
    state.expandedSystems[bestSys] = true;
    if (bestCycle) { state.expandedCycles[bestCycle] = true; }
  }

  function summarizeSystem(sys, sysCycles, chatsByCycle){
    var run = 0, stall = 0, dec = 0, totalChats = 0;
    var minLoop = 1e9, maxLoop = 0;
    sysCycles.forEach(function(c){
      if (c.avgLoopSec > 0 && c.avgLoopSec < minLoop) { minLoop = c.avgLoopSec; }
      if (c.avgLoopSec > maxLoop) { maxLoop = c.avgLoopSec; }
      (chatsByCycle[c.id] || []).forEach(function(ch){
        totalChats++;
        if (ch.running) { run++; }
        else if (ch.bucket === "decision") { dec++; stall++; }
        else if (ch.bucket === "stalled") { stall++; }
      });
    });
    var loopRange = minLoop <= maxLoop
      ? (Math.abs(maxLoop - minLoop) < 2 ? fmtDurShort(minLoop) : (fmtDurShort(minLoop) + " – " + fmtDurShort(maxLoop)))
      : "--";
    return { run: run, stall: stall, dec: dec, totalChats: totalChats, loopRange: loopRange };
  }

  function buildGraph(model, state){
    var cat = getCatalog(state);
    var systems = cat.systems, cycles = cat.cycles;
    var chats = collectAllChats(model, state);
    var chatsByCycle = matchChatsToCycles(cycles, chats);
    ensureDefaultExpansion(state, systems, cycles, chatsByCycle);

    var focusCycleId = (state.cycleId && state.cycleId !== "all") ? state.cycleId : "";
    var focusedCycle = focusCycleId ? cycles.filter(function(c){ return c.id === focusCycleId; })[0] : null;
    var shownSystems = focusedCycle
      ? systems.filter(function(s){ return s.id === focusedCycle.systemId; })
      : (state.sysId && state.sysId !== "all" ? systems.filter(function(s){ return s.id === state.sysId; }) : systems);
    if (!shownSystems.length) { shownSystems = systems; }

    var nodes = [], edges = [];
    var totRun = 0, totStall = 0, totDec = 0;
    var curY = 82;

    shownSystems.forEach(function(sys){
      var sysCycles = cycles.filter(function(c){ return c.systemId === sys.id; });
      if (focusedCycle) { sysCycles = sysCycles.filter(function(c){ return c.id === focusedCycle.id; }); }
      var stats = summarizeSystem(sys, sysCycles, chatsByCycle);
      totRun += stats.run; totStall += stats.stall; totDec += stats.dec;

      var isExpanded = focusedCycle ? true : !!state.expandedSystems[sys.id];
      var sysNode = {
        id: "gsys:" + sys.id, kind: "cycle-system", sysId: sys.id,
        x: 56, y: curY, w: 310, h: 92,
        tone: stats.run > 0 ? "tone-running" : (stats.stall > 0 ? "tone-decision" : "tone-capture"),
        bucket: stats.run > 0 ? "running" : (stats.stall > 0 ? "stalled" : "idle"),
        icon: sys.icon || "unity", brand: "Game System", title: sys.label,
        description: sys.description || "",
        expanded: isExpanded,
        cycleCount: sysCycles.length,
        sysStats: stats,
        sysCycles: sysCycles,
        statusText: stats.run > 0 ? (stats.run + " AI running") : (sysCycles.length + " dev cycle" + (sysCycles.length === 1 ? "" : "s")),
        statusClass: stats.run > 0 ? "running" : (stats.stall > 0 ? "waiting" : "capture")
      };
      nodes.push(sysNode);
      curY += sysNode.h + (isExpanded ? 18 : 16);

      if (!isExpanded) { return; }

      sysCycles.forEach(function(cyc){
        var cChats = chatsByCycle[cyc.id] || [];
        var cRun = cChats.filter(function(x){ return x.running; }).length;
        var cStall = cChats.filter(function(x){ return x.bucket === "stalled" || x.bucket === "decision"; }).length;
        var cycExpanded = focusedCycle ? true : (state.expandedCycles[cyc.id] !== false);
        var hasSubs = Array.isArray(cyc.subSystems) && cyc.subSystems.length > 0;
        var cycNode = {
          id: "gcyc:" + cyc.id, kind: "cycle-header", sysId: sys.id, cycleId: cyc.id,
          x: 112, y: curY, w: hasSubs ? 286 : 268, h: hasSubs ? 186 : 112,
          tone: cRun > 0 ? "tone-running" : (cStall > 0 ? "tone-decision" : "tone-claude"),
          bucket: cRun > 0 ? "running" : (cStall > 0 ? "stalled" : "idle"),
          icon: cyc.icon || sys.icon || "claude", brand: cyc.env || "Cycle", title: cyc.name,
          expanded: cycExpanded, cycle: cyc, matchedChats: cChats,
          statusText: cyc.lastStatus || (cRun > 0 ? (cRun + " running") : "Ready"),
          statusClass: cRun > 0 ? "running" : (cStall > 0 ? "waiting" : "capture")
        };
        nodes.push(cycNode);
        edges.push({
          from: sysNode, to: cycNode, treeEdge: true,
          color: cRun > 0 ? "#34d399" : "#a78bfa",
          marker: cRun > 0 ? "pg-arr-green" : "pg-arr-purple",
          active: cRun > 0
        });

        if (!cycExpanded) {
          curY += cycNode.h + 18;
          return;
        }

        var stepX = 434, stepW = 248, stepGap = 40;
        var stepNodes = [];
        var aiStepNode = null, loopFromNode = null;
        var maxStepH = cycNode.h;

        (cyc.steps || []).forEach(function(st, idx){
          var isAi = st.kind === "ai-chats";
          var hasLive = isAi && cRun > 0;
          var estH = isAi ? (138 + Math.min(3, cChats.length) * 26) : (128 + Math.min(3, (st.scripts || []).length) * 18);
          if (estH > maxStepH) { maxStepH = estH; }
          var sNode = {
            id: "gstep:" + cyc.id + ":" + st.id, kind: "cycle-step",
            sysId: sys.id, cycleId: cyc.id, stepIdx: idx,
            x: stepX + idx * (stepW + stepGap), y: curY, w: stepW, h: estH,
            tone: hasLive ? "tone-running" : (st.kind === "verify" ? "tone-review" : (st.kind === "land" ? "tone-capture" : "tone-subagent")),
            bucket: hasLive ? "running" : (isAi && cStall > 0 ? "stalled" : "idle"),
            icon: st.icon || cyc.icon || "claude",
            brand: "Step " + (idx + 1) + " · " + (st.tool || st.kind),
            title: st.label,
            step: st, cycle: cyc, matchedChats: isAi ? cChats : [],
            statusText: "Avg " + (st.avgText || fmtDurShort(st.avgSec)),
            statusClass: hasLive ? "running" : (st.measured ? "review" : "capture")
          };
          nodes.push(sNode);
          stepNodes.push(sNode);
          if (isAi && !aiStepNode) { aiStepNode = sNode; }
          if (st.loopsBack) { loopFromNode = sNode; }

          var prev = idx === 0 ? cycNode : stepNodes[idx - 1];
          edges.push({
            from: prev, to: sNode,
            color: cRun > 0 ? "#34d399" : (st.kind === "verify" ? "#a78bfa" : "#38bdf8"),
            marker: cRun > 0 ? "pg-arr-green" : (st.kind === "verify" ? "pg-arr-purple" : "pg-arr-cyan"),
            active: cRun > 0
          });
        });

        if (aiStepNode && loopFromNode && aiStepNode !== loopFromNode) {
          edges.push({
            from: loopFromNode, to: aiStepNode, loopEdge: true, dashed: true,
            color: cRun > 0 ? "#34d399" : "#a78bfa",
            marker: cRun > 0 ? "pg-arr-green" : "pg-arr-purple",
            active: cRun > 0,
            loopLabel: "\u21ba Loop avg " + (cyc.loopSpeedText || fmtDurShort(cyc.avgLoopSec)) + (cyc.measured ? " (measured)" : " (est)")
          });
        }
        curY += maxStepH + 58;
      });
      curY += 12;
    });

    var headerLabel = focusedCycle
      ? (focusedCycle.name + " \u00b7 " + focusedCycle.env)
      : (state.sysId && state.sysId !== "all" && shownSystems[0] ? shownSystems[0].label : "Game Systems & Development Cycles");

    return {
      isSystems: true,
      nodes: nodes,
      edges: edges,
      sys: { id: state.sysId || "all", label: headerLabel, icon: focusedCycle ? focusedCycle.icon : "antigravity" },
      counts: { run: totRun, stall: totStall, dec: totDec },
      systems: systems,
      cycles: cycles,
      chatsByCycle: chatsByCycle
    };
  }

  function packLayout(nodesHost, graph, customPos){
    if (!nodesHost || !graph || !graph.nodes.length) { return; }
    var els = {};
    nodesHost.querySelectorAll("[data-pg-node]").forEach(function(c){ els[c.getAttribute("data-pg-node")] = c; });
    graph.nodes.forEach(function(n){
      var c = els[n.id];
      if (c && c.offsetHeight > 0) { n.h = c.offsetHeight; }
    });

    // Re-pack rows cleanly using actual rendered DOM heights so expanded rows never overlap
    var rows = [];
    var rowMap = {};
    graph.nodes.forEach(function(n){
      var rk = n.kind === "cycle-system" ? ("sys:" + n.sysId) : ("cyc:" + n.cycleId);
      if (!rowMap[rk]) { rowMap[rk] = { kind: n.kind, nodes: [] }; rows.push(rowMap[rk]); }
      rowMap[rk].nodes.push(n);
    });
    var y = 82;
    rows.forEach(function(r){
      var maxH = 0;
      r.nodes.forEach(function(n){ if (n.h > maxH) { maxH = n.h; } });
      r.nodes.forEach(function(n){
        n.y = y;
        if (els[n.id]) { els[n.id].style.top = y + "px"; }
      });
      var hasSteps = r.nodes.some(function(n){ return n.kind === "cycle-step"; });
      y += maxH + (hasSteps ? 56 : 16);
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

  window.__orchPlaygroundCycles = {
    getCatalog: getCatalog,
    collectAllChats: collectAllChats,
    matchChatsToCycles: matchChatsToCycles,
    buildGraph: buildGraph,
    packLayout: packLayout,
    fmtDurShort: fmtDurShort
  };
})();
'@
}
