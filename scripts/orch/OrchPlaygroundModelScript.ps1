# OrchPlaygroundModelScript.ps1 - Live work & stalled-blocker data fusion + helpers.
# Classifies processes (with subagent parent-session inheritance), active/waiting threads,
# Unity slot waiters, open user decisions, failed/review runs, and capture highlights.
# Pure DOM-free JS, zero innerHTML, zero external URLs. Windows PowerShell 5.1 only.

function Get-OrchPlaygroundModelJs {
@'
  function fmtDur(sec){
    var n = Number(sec || 0);
    if (!isFinite(n) || n <= 0) { return ""; }
    if (n < 60) { return Math.round(n) + "s"; }
    if (n < 3600) { return Math.floor(n / 60) + "m"; }
    return Math.floor(n / 3600) + "h " + Math.floor((n % 3600) / 60) + "m";
  }
  function fmtAge(iso){
    var t = Date.parse(iso || "");
    if (!isFinite(t)) { return { sec: -1, text: "", clock: "" }; }
    var d = new Date(t);
    var clk = String(d.getHours()).padStart(2, "0") + ":" + String(d.getMinutes()).padStart(2, "0") + ":" + String(d.getSeconds()).padStart(2, "0");
    var sec = Math.max(0, Math.round((Date.now() - t) / 1000));
    return { sec: sec, text: sec < 60 ? "just now" : (fmtDur(sec) + " ago"), clock: clk };
  }
  function guessIcon(text, icons, fallback){
    if (icons && icons.length) { return String(icons[0]).toLowerCase(); }
    var s = String(text || "").toLowerCase();
    if (s.indexOf("blender") >= 0) { return "blender"; }
    if (s.indexOf("unity") >= 0 || s.indexOf("editor") >= 0 || s.indexOf("seed") >= 0) { return "unity"; }
    if (s.indexOf("codex") >= 0) { return "codex"; }
    if (s.indexOf("deepseek") >= 0) { return "deepseek"; }
    if (s.indexOf("antigravity") >= 0) { return "antigravity"; }
    return fallback || "claude";
  }
  function classifySystem(text, catalog){
    var s = String(text || "");
    if (/wb-par|wb-opt|worldbuilder|cityphases/i.test(s)) { return "world"; }
    if (/prop-conversion|condran_game_ready|catalog-coverage/i.test(s)) { return "props"; }
    if (/house-kit|building sheet/i.test(s)) { return "buildings"; }
    for (var i = 0; i < catalog.length; i++) {
      if (catalog[i].re && catalog[i].re.test(s)) { return catalog[i].id; }
    }
    return "orch";
  }
  function matchesFilter(job, filter, search){
    if (filter === "running" && job.bucket !== "running") { return false; }
    if (filter === "stalled" && job.bucket !== "stalled" && job.bucket !== "decision") { return false; }
    if (filter === "decision" && job.bucket !== "decision") { return false; }
    if (search) {
      var hay = (job.title + " " + job.summary + " " + (job.stallReason || "") + " " + job.brand + " " + (job.thread || "")).toLowerCase();
      if (hay.indexOf(search) < 0) { return false; }
    }
    return true;
  }

  function buildModel(){
    var d = getData();
    var pg = (d.controlCentre && d.controlCentre.playground) ? d.controlCentre.playground : {};
    var rawSys = (pg.systems && pg.systems.length) ? pg.systems : [
      { id:"orch-dev", label:"Orchestrator Dev (Antigravity)", icon:"antigravity", keywords:"orch-dev|orchestrator-dev|orch-hub|zomberaorchhub" },
      { id:"world", label:"World gen, roads & terrain", icon:"unity", keywords:"wb-par|wb-opt|world|seed|road|terrain|lot|city|town|cliff" },
      { id:"props", label:"Prop conversion & assets", icon:"blender", keywords:"prop-conversion|prop|asset|bush|sofa|blender|fbx|mesh|catalog" },
      { id:"buildings", label:"Buildings & base building", icon:"unity", keywords:"house-kit|building|house|warehouse|substation|floor" },
      { id:"characters", label:"Characters, garments & UMA", icon:"blender", keywords:"character|garment|shirt|uma|rig" },
      { id:"gameplay", label:"Combat, stealth & AI", icon:"claude", keywords:"combat|stealth|weapon|ai|vehicle|hud" },
      { id:"testing", label:"Testing, audits & perf", icon:"codex", keywords:"test|audit|bench|soak|perf|check" },
      { id:"orch", label:"Orchestration & tooling", icon:"antigravity", keywords:"orch|fleet|bridge|chat|slot|playground" }
    ];
    var catalog = rawSys.map(function(s){
      var re = null;
      try { re = new RegExp(s.keywords || "", "i"); } catch (e) { }
      return { id: s.id, label: s.label, icon: s.icon || "claude", re: re };
    });
    var systems = [{ id:"all", label:"All systems \u00b7 Zombera", icon:"antigravity", re:null }].concat(catalog);
    var sysById = {}; systems.forEach(function(s){ sysById[s.id] = s; });

    var jobs = [], events = [], seenKeys = {};
    var chatRows = [];
    ((d.chat && d.chat.sidebar) || []).forEach(function(g){
      if (g && Array.isArray(g.rows)) { chatRows = chatRows.concat(g.rows); }
      else if (g && g.name) { chatRows.push(g); }
    });
    var threadByTitle = {};
    chatRows.forEach(function(r){ if (r && r.name) { threadByTitle[String(r.title || r.name).toLowerCase()] = r.name; } });

    /* Map parent session UUID -> system so spawned subagents inherit their parent system */
    var sessionSys = {}, sessionTitle = {};
    (d.processes || []).forEach(function(p){
      if (!p || !p.path) { return; }
      var pm = String(p.path).match(/([0-9a-f]{8}-[0-9a-f-]{27})\.jsonl$/i);
      if (pm) {
        var txt = (p.title || "") + " " + (p.label || "") + " " + (p.note || "") + " " + (p.summary || "");
        sessionSys[pm[1].toLowerCase()] = classifySystem(txt, catalog);
        sessionTitle[pm[1].toLowerCase()] = String(p.title || "Session").slice(0, 42);
      }
    });

    /* 0. Live Claude Desktop Sessions (direct tail scan with live plan checklist & active tool) */
    var liveSessions = (state.liveSessions && state.liveSessions.length) ? state.liveSessions : (pg.sessions || []);
    var seenSessionIds = {};
    liveSessions.forEach(function(s){
      if (!s || !s.id) { return; }
      if (s.status === "Completed" && !s.running) { return; }
      var title = String(s.title || ("Claude " + String(s.id).slice(0, 8)));
      var text = title + " " + (s.summary || "") + " " + (s.activeTool || "");
      var sysId = classifySystem(text, catalog);
      var isWait = s.status === "Waiting";
      var bucket = isWait ? "stalled" : (s.running ? "running" : "stalled");
      var badge = isWait ? "Waiting" : (s.running ? "Running" : (s.status || "Idle"));
      var age = fmtAge(s.lastUtc);
      var sid = String(s.id).toLowerCase();
      seenSessionIds[sid] = true;
      seenKeys[title.toLowerCase()] = true;
      var key = "sess:" + sid;
      jobs.push({
        id: key, sysId: sysId, kind: "claude-session", bucket: bucket,
        subKind: isWait ? "waiting" : "live", icon: s.provider || "claude",
        brand: s.activeSubagents > 0 ? ((s.provider === "antigravity" ? "Antigravity" : (s.provider === "codex" ? "Codex" : "Claude")) + " \u00b7 +" + s.activeSubagents + " sub") : (s.provider === "antigravity" ? "Antigravity" : (s.provider === "codex" ? "Codex" : "Claude")),
        pcOwner: s.owner || state.hostOwner || "", pcMachine: s.machine || state.hostMachine || "", isRemote: !!s.isRemote,
        title: title.slice(0, 68), badge: badge,
        statusClass: isWait ? "waiting" : (bucket === "running" ? "running" : "stalled"),
        summary: String(s.summary || s.activeTool || badge),
        stallReason: isWait ? String(s.summary || s.activeTool || "Waiting on CPU/lock") : "",
        activeTool: String(s.activeTool || ""),
        activeSubagents: Number(s.activeSubagents || 0),
        checklist: Array.isArray(s.checklist) ? s.checklist : [],
        elapsed: age.text, ageText: age.text,
        thread: threadByTitle[title.toLowerCase()] || "", owner: "Claude Desktop", prio: isWait ? 1 : 0
      });
      if (age.clock) {
        events.push({ ts: Date.parse(s.lastUtc || "") || 0, clock: age.clock, icon: "claude", text: title.slice(0, 46) + " \u00b7 " + (s.activeTool || badge).slice(0, 40), sysId: sysId, nodeId: key });
      }
    });

    /* 1. Running, Waiting/Silent, Over-time & Failed Processes */
    (d.processes || []).forEach(function(p, idx){
      if (!p) { return; }
      var st = String(p.status || "");
      if (st === "Completed" && !p.running) { return; }
      if (p.id && seenSessionIds[String(p.id).toLowerCase()]) { return; }
      var title = String(p.title || p.label || p.id || "Worker");
      if (seenKeys[title.toLowerCase()]) { return; }
      var text = title + " " + (p.label || "") + " " + (p.note || "") + " " + (p.summary || "") + " " + (p.sub || "") + " " + (p.path || "");
      var subMatch = String(p.path || "").match(/([0-9a-f]{8}-[0-9a-f-]{27})[\\\/]subagents[\\\/]/i);
      var parentId = subMatch ? subMatch[1].toLowerCase() : "";
      var sysId = (parentId && sessionSys[parentId]) ? sessionSys[parentId] : classifySystem(text, catalog);
      var age = fmtAge(p.lastEvent);
      var isFailed = /fail|stop|error/i.test(st);
      var isSilent = p.running && st === "Waiting" && age.sec > 900;
      var isStalled = isFailed || !!p.over || !!p.overRed || isSilent;
      var bucket = isStalled ? "stalled" : (p.running || st === "Running" ? "running" : "stalled");
      var badge = isFailed ? "Failed" : (p.over ? "Over budget" : (isSilent ? "Silent / waiting" : (st || "Running")));
      var reason = isFailed ? (p.label || p.note || "Finished with failure") : (p.over ? ("Over time budget (" + fmtDur(p.elapsedSeconds) + ")") : (isSilent ? ("Waiting with no recent output (" + age.text + ")") : ""));
      var th = threadByTitle[title.toLowerCase()] || "";
      var key = "proc:" + (p.id || idx);
      seenKeys[title.toLowerCase()] = true;
      var brand = parentId ? ("Subagent \u00b7 " + (sessionTitle[parentId] || "worker")) : String(p.owner || p.kind || "Worker");
      jobs.push({
        id: key, sysId: sysId, kind: parentId ? "subagent" : (p.kind || "process"), bucket: bucket,
        subKind: isFailed ? "failed" : (isStalled ? "silent" : (parentId ? "subagent" : "live")),
        icon: guessIcon(text, p.icons, "claude"),
        brand: brand.slice(0, 40), title: title.slice(0, 68),
        badge: badge, statusClass: isFailed ? "failed" : (bucket === "stalled" ? "stalled" : "running"),
        summary: String(p.note || p.label || p.summary || p.sub || st),
        stallReason: reason, elapsed: fmtDur(p.elapsedSeconds),
        ageText: age.text, thread: th, folder: p.folder || "", owner: p.owner || "", prio: isFailed ? 0 : (isStalled ? 1 : 2)
      });
      if (age.clock) {
        events.push({ ts: Date.parse(p.lastEvent || "") || 0, clock: age.clock, icon: guessIcon(text, p.icons, "claude"), text: title.slice(0, 52) + " \u00b7 " + badge, sysId: sysId, nodeId: key });
      }
    });

    /* 2. Active / Waiting Chat Threads */
    chatRows.forEach(function(r){
      if (!r || !r.name || r.isArchived) { return; }
      var active = r.state === "running" || r.state === "activity" || !!r.pending;
      var waiting = !!(r.waitingOn && String(r.waitingOn).trim());
      if (!active && !waiting) { return; }
      var title = String(r.title || r.name);
      if (seenKeys[title.toLowerCase()]) { return; }
      var text = title + " " + r.name + " " + (r.waitingOn || "");
      var sysId = classifySystem(text, catalog);
      var age = fmtAge(r.lastActivityUtc || r.lastUtc);
      var bucket = waiting ? "stalled" : "running";
      jobs.push({
        id: "chat:" + r.name, sysId: sysId, kind: "chat", bucket: bucket,
        subKind: waiting ? "waiting" : "live", icon: guessIcon(r.carrier || r.driver, null, "claude"),
        brand: String(r.carrier || r.driver || "chat"), title: title.slice(0, 68),
        badge: waiting ? "Waiting" : (r.stateWord || "Running"),
        statusClass: waiting ? "waiting" : "running",
        summary: waiting ? ("Waiting on: " + r.waitingOn) : String(r.lastText || r.statusLabel || "Active chat session"),
        stallReason: waiting ? ("Thread waiting on " + r.waitingOn) : "",
        ageText: age.text, thread: r.name, owner: r.driver || "chat", prio: waiting ? 1 : 2
      });
    });

    /* 3. Unity Slot Queue Waiters (live from events.jsonl via slots / orch.queueActive) */
    var queueRows = [], seenBook = {};
    var cancelledMap = (state && state.cancelledBookings) || {};
    ((d.slots && d.slots.rows) || []).forEach(function(s){
      if (!s || (s.state !== "booked" && s.state !== "waiting")) { return; }
      var bid = String(s.bookingId || s.id || s.name || "");
      if (cancelledMap[bid] || seenBook[bid]) { return; } seenBook[bid] = true;
      queueRows.push({ id: bid, title: String(s.name || bid), rank: s.rank || queueRows.length + 1, holder: s.holder || "", waitSec: s.waitSeconds || 0, owner: s.owner || "Unity queue" });
    });
    ((d.orch && d.orch.queueActive) || []).forEach(function(b){
      if (!b || b.state !== "booked") { return; }
      var bid = String(b.id || "");
      if (cancelledMap[bid] || seenBook[bid]) { return; } seenBook[bid] = true;
      queueRows.push({ id: bid, title: String(b.owner || bid), rank: queueRows.length + 1, holder: "", waitSec: b.waitSeconds || 0, owner: b.owner || "Unity slot" });
    });
    queueRows.forEach(function(q){
      var text = q.id + " " + q.title + " " + q.owner;
      var sysId = classifySystem(text, catalog);
      jobs.push({
        id: "slot:" + q.id, sysId: sysId, kind: "slot", bucket: "stalled", subKind: "queued",
        icon: "unity", brand: "Unity Slot Queue", title: q.title.slice(0, 64),
        badge: "Queued #" + q.rank, statusClass: "queued",
        summary: "Booking " + q.id + (q.waitSec ? (" \u00b7 waited " + fmtDur(q.waitSec)) : ""),
        stallReason: "Blocked waiting for exclusive Unity Editor slot (rank #" + q.rank + (q.holder ? (", held by " + q.holder) : "") + ").",
        bookingId: q.id, owner: q.owner, prio: 3
      });
    });

    /* 4. Open User Decisions (Real Blockers!) */
    var decs = (d.decisions && d.decisions.length) ? d.decisions : ((d.chat && d.chat.orch && d.chat.orch.decisions) || []);
    decs.forEach(function(dec, idx){
      if (!dec || !dec.question) { return; }
      var did = String(dec.id || "");
      if (did && state.closedDecisions && state.closedDecisions[did]) { return; }
      var q = String(dec.question);
      var sysId = classifySystem(q + " " + did, catalog);
      var shortTitle = q.split(/[.:?]/)[0].slice(0, 56);
      jobs.push({
        id: "dec:" + (did || idx), sysId: sysId, kind: "decision", bucket: "decision", subKind: "decision",
        icon: "claude", brand: "User Decision", title: shortTitle || "Decision required",
        badge: "Decision", statusClass: "decision",
        summary: q, stallReason: q, decisionId: did,
        options: Array.isArray(dec.options) ? dec.options : [], owner: "Awaiting user", prio: 1
      });
    });

    /* 5. Recent Failed Runs + Reviewer Runs */
    var reviews = [], failedAdded = 0;
    (d.runs || []).forEach(function(r){
      if (!r) { return; }
      var brief = String(r.brief || r.folder || "");
      var sysId = classifySystem(brief + " " + (r.kind || ""), catalog);
      var st = String(r.status || "").toLowerCase();
      var prov = String(r.provider || "codex").toLowerCase();
      if ((st === "failed" || st === "error") && failedAdded < 10) {
        failedAdded++;
        jobs.push({
          id: "run:" + r.folder, sysId: sysId, kind: "run", bucket: "stalled", subKind: "failed",
          icon: guessIcon(prov + " " + brief, null, "codex"), brand: prov, title: brief.slice(0, 64),
          badge: "Failed run", statusClass: "failed", summary: "Run " + r.folder + " failed after " + fmtDur(r.elapsed),
          stallReason: "Run failed (" + r.folder + "). Click Retry Run to requeue.", folder: r.folder, owner: prov, prio: 1
        });
      }
      if (/review|check|audit|verify|visual|sheet|inspect|judge/i.test(brief) || prov === "codex") {
        reviews.push({
          sysId: sysId, icon: guessIcon(prov, null, "codex"), brand: prov === "codex" ? "Codex" : prov,
          title: brief.slice(0, 66), statusText: st === "running" ? "Running check" : "Latest check",
          summary: brief, folder: r.folder || "", owner: prov, status: st
        });
      }
    });

    jobs.sort(function(a, b){ return (a.prio - b.prio) || a.title.localeCompare(b.title); });

    /* 6. Live Captures from highlights.json (+ live /api/highlights) */
    var hlSrc = (state.liveHighlights && state.liveHighlights.length) ? state.liveHighlights : (pg.highlights || []);
    var captures = [], seenCap = {};
    hlSrc.forEach(function(h){
      if (!h) { return; }
      var age = fmtAge(h.utc);
      var hText = (h.thread || "") + " " + (h.sentence || "");
      var hSys = classifySystem(hText, catalog);
      if (h.sentence) {
        events.push({ ts: Date.parse(h.utc || "") || 0, clock: age.clock || "recent", icon: guessIcon(hText, null, "unity"), text: String(h.sentence).slice(0, 74), sysId: hSys, thread: h.thread || "" });
      }
      (h.images || []).forEach(function(im){
        if (!im || !im.id || seenCap[im.id]) { return; }
        var nm = String(im.alt || h.thread || "capture.png");
        if (nm.toLowerCase().indexOf("grand-orchestrator-playground") >= 0) { return; }
        seenCap[im.id] = true;
        var cSys = classifySystem(nm + " " + (im.caption || "") + " " + hText, catalog);
        captures.push({
          id: im.id, url: "/media/" + im.id, name: nm,
          caption: String(im.caption || h.sentence || ""),
          thread: String(h.thread || ""), timeShort: age.clock || "",
          sysId: cSys
        });
      });
    });
    if (state.isServer && d.controlCentre && d.controlCentre.world && Array.isArray(d.controlCentre.world.seeds)) {
      d.controlCentre.world.seeds.slice(0, 2).forEach(function(sd){
        if (!sd || !sd.id) { return; }
        captures.push({
          id: "seed-map-" + sd.id, url: "/api/control-media?kind=chain-map&id=" + encodeURIComponent(sd.id),
          name: sd.id + "-chain-map.png", caption: "2D Seed chain map (" + sd.id + ")",
          thread: "grandplan", timeShort: "2D map", sysId: "world"
        });
      });
    }
    events.sort(function(a, b){ return (b.ts || 0) - (a.ts || 0); });

    return { systems: systems, sysById: sysById, jobs: jobs, captures: captures, reviews: reviews, events: events };
  }
'@
}
