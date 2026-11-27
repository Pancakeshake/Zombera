# OrchPlaygroundCyclesRender.ps1 - Pure-DOM renderers for Collapsible Game System cards,
# Development Cycle headers, Pipeline Step cards (with live AI chats, scripts & avg speeds),
# Left-Rail Development Cycles list, and Right-Rail Cycle/Step Inspector.
# Pure DOM (zero innerHTML), zero external URLs. Windows PowerShell 5.1 only.

function Get-OrchPlaygroundCyclesRenderScript {
@'
(function(){
  "use strict";
  function el(tag, cls, txt){
    var n = document.createElement(tag);
    if (cls) { n.className = cls; }
    if (txt !== undefined && txt !== null) { n.textContent = String(txt); }
    return n;
  }

  function renderCard(nd, state, callbacks, makeMark){
    var card = el("div", "pg-node pg-cyc-node pg-kind-" + nd.kind + " " + (nd.tone || ""));
    if (state.selectedId === nd.id) { card.classList.add("selected"); }
    card.style.left = nd.x + "px";
    card.style.top = nd.y + "px";
    card.style.width = nd.w + "px";
    card.style.minHeight = nd.h + "px";
    card.setAttribute("tabindex", "0");
    card.setAttribute("data-pg-node", nd.id);

    if (nd.kind === "cycle-system") {
      renderSystemCard(card, nd, state, callbacks, makeMark);
    } else if (nd.kind === "cycle-header") {
      renderCycleHeaderCard(card, nd, state, callbacks, makeMark);
    } else if (nd.kind === "cycle-step") {
      renderStepCard(card, nd, state, callbacks, makeMark);
    }

    card.addEventListener("click", function(){
      if (callbacks.wasDragged && callbacks.wasDragged()) { return; }
      callbacks.onSelectNode(nd);
    });
    return card;
  }

  function renderSystemCard(card, nd, state, callbacks, makeMark){
    var head = el("div", "pg-cyc-head");
    var left = el("div", "pg-node-brand");
    left.appendChild(makeMark(nd.icon, 16));
    left.appendChild(el("span", "pg-cyc-sys-title", nd.title));
    var chev = el("button", "pg-cyc-toggle", nd.expanded ? "\u25be" : "\u25b8");
    chev.type = "button";
    chev.title = nd.expanded ? "Collapse development cycles" : "Expand development cycles";
    chev.setAttribute("aria-expanded", nd.expanded ? "true" : "false");
    chev.addEventListener("click", function(ev){
      ev.stopPropagation();
      if (callbacks.onToggleSystem) { callbacks.onToggleSystem(nd.sysId); }
    });
    head.appendChild(left);
    head.appendChild(chev);
    card.appendChild(head);

    if (nd.description) { card.appendChild(el("div", "pg-cyc-desc", nd.description)); }

    var metrics = el("div", "pg-cyc-pills");
    var st = nd.sysStats || {};
    metrics.appendChild(el("span", "pg-cyc-pill", nd.cycleCount + " cycle" + (nd.cycleCount === 1 ? "" : "s")));
    if (st.run > 0) { metrics.appendChild(el("span", "pg-cyc-pill run", "\u25cf " + st.run + " AI live")); }
    else if (st.totalChats > 0) { metrics.appendChild(el("span", "pg-cyc-pill", st.totalChats + " chat" + (st.totalChats === 1 ? "" : "s"))); }
    if (st.stall > 0) { metrics.appendChild(el("span", "pg-cyc-pill warn", "\u26a0 " + st.stall)); }
    metrics.appendChild(el("span", "pg-cyc-pill spd", "\u27f3 " + (st.loopRange || "--")));
    card.appendChild(metrics);
  }

  function renderCycleHeaderCard(card, nd, state, callbacks, makeMark){
    var cyc = nd.cycle || {};
    var head = el("div", "pg-cyc-head");
    var left = el("div", "pg-node-brand");
    left.appendChild(makeMark(nd.icon, 15));
    left.appendChild(el("span", "", cyc.env || "Cycle"));
    var chev = el("button", "pg-cyc-toggle", nd.expanded ? "\u25be" : "\u25b8");
    chev.type = "button";
    chev.title = nd.expanded ? "Collapse pipeline steps" : "Expand pipeline steps";
    chev.setAttribute("aria-expanded", nd.expanded ? "true" : "false");
    chev.addEventListener("click", function(ev){
      ev.stopPropagation();
      if (callbacks.onToggleCycle) { callbacks.onToggleCycle(cyc.id); }
    });
    head.appendChild(left);
    head.appendChild(chev);
    card.appendChild(head);

    card.appendChild(el("div", "pg-node-title", cyc.name || nd.title));

    var pills = el("div", "pg-cyc-pills");
    pills.appendChild(el("span", "pg-cyc-pill spd", "\u27f3 Loop " + (cyc.loopSpeedText || "--")));
    pills.appendChild(el("span", "pg-cyc-pill" + (cyc.measured ? " meas" : ""), cyc.measured ? ("measured (" + (cyc.sampleCount || 1) + ")") : "baseline"));
    if (cyc.gate) { pills.appendChild(el("span", "pg-cyc-pill gate", cyc.gate)); }
    card.appendChild(pills);

    if (cyc.lastStatus) {
      var stRow = el("div", "pg-node-status " + (nd.statusClass || "capture"));
      stRow.appendChild(el("span", "dot"));
      stRow.appendChild(el("span", "", cyc.lastStatus));
      card.appendChild(stRow);
    }
    if (Array.isArray(cyc.subSystems) && cyc.subSystems.length) {
      var subWrap = el("div", "pg-cyc-subsys-wrap");
      cyc.subSystems.forEach(function(sub){ subWrap.appendChild(el("span", "pg-cyc-subsys-chip", sub)); });
      card.appendChild(subWrap);
    }
  }

  function renderStepCard(card, nd, state, callbacks, makeMark){
    var st = nd.step || {};
    var head = el("div", "pg-cyc-head");
    var left = el("div", "pg-node-brand");
    left.appendChild(makeMark(nd.icon, 14));
    left.appendChild(el("span", "", nd.brand || "Step"));
    var spd = el("span", "pg-cyc-step-spd" + (st.measured ? " meas" : ""), "\u23f1 " + (st.avgText || "--"));
    spd.title = st.measured ? "Average speed measured from on-disk run artifacts" : "Estimated baseline step duration";
    head.appendChild(left);
    head.appendChild(spd);
    card.appendChild(head);

    card.appendChild(el("div", "pg-node-title", st.label || nd.title));

    if (st.kind === "ai-chats") {
      var chats = nd.matchedChats || [];
      var list = el("div", "pg-cyc-chat-list");
      if (!chats.length) {
        list.appendChild(el("div", "pg-cyc-muted", "No active AI chats on this cycle."));
      } else {
        chats.slice(0, 3).forEach(function(ch){
          var btn = el("button", "pg-cyc-chat-chip" + (ch.running ? " live" : ""));
          btn.type = "button";
          btn.title = ch.title + (ch.summary ? (" — " + ch.summary) : "");
          btn.appendChild(el("span", "pg-cyc-dot" + (ch.running ? " on" : "")));
          var lbl = ch.title.slice(0, 26) + (ch.subCount > 0 ? (" (+" + ch.subCount + ")") : "");
          btn.appendChild(el("span", "pg-cyc-chat-txt", lbl));
          btn.addEventListener("click", function(ev){
            ev.stopPropagation();
            if (callbacks.onPickChat) { callbacks.onPickChat(ch); }
          });
          list.appendChild(btn);
        });
        if (chats.length > 3) {
          list.appendChild(el("div", "pg-cyc-muted", "+ " + (chats.length - 3) + " more chat(s) in Inspector"));
        }
      }
      card.appendChild(list);
    } else {
      var scWrap = el("div", "pg-cyc-scripts");
      (st.scripts || []).slice(0, 3).forEach(function(sc){
        scWrap.appendChild(el("code", "pg-cyc-script", sc));
      });
      card.appendChild(scWrap);
    }
    if (st.detail) { card.appendChild(el("div", "pg-cyc-detail", st.detail)); }
  }

  function renderCyclesLeftRail(sysHost, model, state, makeMark, onPickCycle){
    if (!sysHost || !window.__orchPlaygroundCycles) { return; }
    var api = window.__orchPlaygroundCycles;
    var cat = api.getCatalog(state);
    var chats = api.collectAllChats(model, state);
    var byCycle = api.matchChatsToCycles(cat.cycles, chats);
    var sysById = {};
    cat.systems.forEach(function(s){ sysById[s.id] = s; });

    var totRun = 0, totStall = 0;
    chats.forEach(function(c){ if (c.running) { totRun++; } else if (c.bucket === "stalled" || c.bucket === "decision") { totStall++; } });

    sysHost.textContent = "";
    var activeCycle = state.cycleId || "all";

    // Top overview item: All Game Systems
    var allBtn = el("button", "pg-sys-btn"); allBtn.type = "button"; allBtn.setAttribute("role", "listitem");
    allBtn.setAttribute("aria-current", activeCycle === "all" && state.sysId === "all" ? "true" : "false");
    var aTop = el("div", "pg-sys-row");
    aTop.appendChild(makeMark("antigravity", 14));
    aTop.appendChild(el("span", "pg-sys-name", "All Game Systems (" + cat.systems.length + ")"));
    allBtn.appendChild(aTop);
    var aBdg = el("div", "pg-sys-badges");
    aBdg.appendChild(el("span", "pg-badge cap", cat.cycles.length + " dev cycles"));
    if (totRun) { aBdg.appendChild(el("span", "pg-badge run", "\u25cf " + totRun)); }
    if (totStall) { aBdg.appendChild(el("span", "pg-badge stall", "\u26a0 " + totStall)); }
    allBtn.appendChild(aBdg);
    allBtn.addEventListener("click", function(){ onPickCycle("all", "all"); });
    sysHost.appendChild(allBtn);

    // Collapsible Game System groups in Box 1 (click system header to expand/collapse its cycles)
    if (!state.railExpandedSystems) { state.railExpandedSystems = {}; }
    var searching = !!(state.search && state.search.length > 0);
    cat.systems.forEach(function(sys){
      var sysCycles = cat.cycles.filter(function(c){ return c.systemId === sys.id; });
      if (!sysCycles.length) { return; }
      var sysRun = 0, sysStall = 0, sysDec = 0;
      var matchedCycles = sysCycles.filter(function(cyc){
        var list = byCycle[cyc.id] || [];
        var rC = list.filter(function(x){ return x.running; }).length;
        var sC = list.filter(function(x){ return x.bucket === "stalled" || x.bucket === "decision"; }).length;
        var dC = list.filter(function(x){ return x.bucket === "decision"; }).length;
        sysRun += rC; sysStall += sC; sysDec += dC;
        if (!searching) { return true; }
        var subs = Array.isArray(cyc.subSystems) ? cyc.subSystems.join(" ") : "";
        var hay = (sys.label + " " + cyc.name + " " + cyc.env + " " + subs + " " + (cyc.entryCommand || "")).toLowerCase();
        return hay.indexOf(state.search) >= 0;
      });
      if (searching && !matchedCycles.length) { return; }

      if (state.railExpandedSystems[sys.id] === undefined) {
        state.railExpandedSystems[sys.id] = (sysRun > 0 || state.sysId === sys.id);
      }
      var isOpen = searching || state.sysId === sys.id || !!state.railExpandedSystems[sys.id];
      var grp = el("div", "pg-rail-grp");
      var hd = el("button", "pg-rail-grp-hd"); hd.type = "button";
      hd.setAttribute("aria-expanded", isOpen ? "true" : "false");
      hd.setAttribute("aria-current", state.sysId === sys.id && activeCycle === "all" ? "true" : "false");
      var hTop = el("div", "pg-sys-row");
      hTop.appendChild(el("span", "pg-rail-grp-chev", isOpen ? "\u25be" : "\u25b8"));
      hTop.appendChild(makeMark(sys.icon || "unity", 14));
      hTop.appendChild(el("span", "pg-sys-name", sys.label));
      hd.appendChild(hTop);
      var hBdg = el("div", "pg-sys-badges");
      hBdg.appendChild(el("span", "pg-badge cap", sysCycles.length + " cyc"));
      if (sysRun) { hBdg.appendChild(el("span", "pg-badge run", "\u25cf " + sysRun)); }
      if (sysStall) { hBdg.appendChild(el("span", "pg-badge stall", "\u26a0 " + sysStall)); }
      if (sysDec) { hBdg.appendChild(el("span", "pg-badge dec", "? " + sysDec)); }
      hd.appendChild(hBdg);
      hd.addEventListener("click", function(){
        var nextOpen = !isOpen;
        state.railExpandedSystems[sys.id] = nextOpen;
        if (nextOpen) { onPickCycle("all", sys.id); }
        else { onPickCycle("all", "all"); }
      });
      grp.appendChild(hd);

      var kids = el("div", "pg-rail-grp-kids");
      kids.hidden = !isOpen;
      matchedCycles.forEach(function(cyc){
        var list = byCycle[cyc.id] || [];
        var rCnt = list.filter(function(x){ return x.running; }).length;
        var sCnt = list.filter(function(x){ return x.bucket === "stalled" || x.bucket === "decision"; }).length;
        var dCnt = list.filter(function(x){ return x.bucket === "decision"; }).length;
        var btn = el("button", "pg-sys-btn pg-rail-cyc"); btn.type = "button"; btn.setAttribute("role", "listitem");
        btn.setAttribute("aria-current", activeCycle === cyc.id ? "true" : "false");
        var top = el("div", "pg-sys-row");
        top.appendChild(makeMark(cyc.icon || "claude", 13));
        top.appendChild(el("span", "pg-sys-name", cyc.name));
        btn.appendChild(top);
        var subLine = cyc.env + (Array.isArray(cyc.subSystems) && cyc.subSystems.length ? (" \u00b7 " + cyc.subSystems.length + " subsystems") : "");
        btn.appendChild(el("div", "pg-rail-cyc-sub", subLine));
        var bdg = el("div", "pg-sys-badges");
        bdg.appendChild(el("span", "pg-badge cyc-spd", "\u27f3 " + (cyc.loopSpeedText || "--")));
        if (rCnt) { bdg.appendChild(el("span", "pg-badge run", "\u25cf " + rCnt)); }
        if (sCnt) { bdg.appendChild(el("span", "pg-badge stall", "\u26a0 " + sCnt)); }
        if (dCnt) { bdg.appendChild(el("span", "pg-badge dec", "? " + dCnt)); }
        btn.appendChild(bdg);
        btn.addEventListener("click", function(){
          state.railExpandedSystems[sys.id] = true;
          onPickCycle(cyc.id, cyc.systemId);
        });
        kids.appendChild(btn);
      });
      grp.appendChild(kids);
      sysHost.appendChild(grp);
    });
  }

  function renderInspector(nd, state, aside, titleEl, iconEl, body, makeMark, callbacks){
    aside.hidden = false;
    if (titleEl) { titleEl.textContent = nd.title || nd.brand || "Cycle"; }
    if (iconEl) { iconEl.textContent = ""; iconEl.appendChild(makeMark(nd.icon, 18)); }
    body.textContent = "";

    if (nd.kind === "cycle-system") {
      if (nd.description) { body.appendChild(el("div", "pg-node-box", nd.description)); }
      var toggleB = el("button", "btn", nd.expanded ? "Collapse System Cycles" : "Expand System Cycles");
      toggleB.type = "button";
      toggleB.addEventListener("click", function(){ if (callbacks.onToggleSystem) { callbacks.onToggleSystem(nd.sysId); } });
      body.appendChild(toggleB);

      body.appendChild(el("div", "pg-rail-label", "Development Cycles (" + (nd.sysCycles || []).length + ")"));
      (nd.sysCycles || []).forEach(function(c){
        var row = el("div", "pg-ins-cyc-row");
        row.appendChild(el("strong", "", c.name));
        row.appendChild(el("div", "pg-job-sub", c.env + " \u00b7 Loop avg " + c.loopSpeedText + (c.measured ? " (measured)" : " (baseline)")));
        row.addEventListener("click", function(){ if (callbacks.onPickCycle) { callbacks.onPickCycle(c.id, c.systemId); } });
        body.appendChild(row);
      });
      return;
    }

    var cyc = nd.cycle || {};
    var st = nd.step || null;
    var pill = el("div", "pg-node-status " + (nd.statusClass || "capture"));
    pill.appendChild(el("span", "dot"));
    pill.appendChild(el("span", "", st ? ("Step avg " + st.avgText + " · Loop avg " + cyc.loopSpeedText) : ("Avg Loop " + cyc.loopSpeedText + " · " + (cyc.lastStatus || "Ready"))));
    body.appendChild(pill);

    if (st && st.detail) { body.appendChild(el("div", "pg-node-box", st.detail)); }

    var dl = el("dl", "pg-ins-kv");
    [["Cycle", cyc.name], ["Environment", cyc.env], ["Gate", cyc.gate], ["Avg Loop Speed", (cyc.loopSpeedText || "--") + (cyc.measured ? (" (measured, " + cyc.sampleCount + " runs)") : " (baseline est.)")], ["Last Status", cyc.lastStatus], ["Doc", cyc.docPath]].forEach(function(pair){
      if (!pair[1]) { return; }
      dl.appendChild(el("dt", "", pair[0]));
      dl.appendChild(el("dd", "", String(pair[1])));
    });
    body.appendChild(dl);

    if (cyc.entryCommand) {
      body.appendChild(el("div", "pg-rail-label", "Entry Command"));
      body.appendChild(el("code", "pg-cyc-cmd", cyc.entryCommand));
    }

    if (Array.isArray(cyc.subSystems) && cyc.subSystems.length) {
      body.appendChild(el("div", "pg-rail-label", "Interacting Subsystems (" + cyc.subSystems.length + ")"));
      var subBox = el("div", "pg-cyc-subsys-wrap");
      cyc.subSystems.forEach(function(sub){ subBox.appendChild(el("span", "pg-cyc-subsys-chip", sub)); });
      body.appendChild(subBox);
    }

    body.appendChild(el("div", "pg-rail-label", "Step Speed Breakdown"));
    (cyc.steps || []).forEach(function(s, i){
      var row = el("div", "pg-ins-step-row" + (st && st.id === s.id ? " active" : ""));
      row.appendChild(el("span", "", (i + 1) + ". " + s.label + (s.loopsBack ? " \u21ba" : "")));
      row.appendChild(el("strong", "", s.avgText));
      body.appendChild(row);
    });

    var scripts = st ? (st.scripts || []) : [];
    if (scripts.length) {
      body.appendChild(el("div", "pg-rail-label", "Scripts / Tools in Step"));
      scripts.forEach(function(sc){ body.appendChild(el("code", "pg-cyc-cmd", sc)); });
    }

    var chats = nd.matchedChats || [];
    if (chats.length) {
      body.appendChild(el("div", "pg-rail-label", "AI Chats in Cycle (" + chats.length + ")"));
      chats.forEach(function(ch){
        var row = el("div", "pg-ins-cyc-row");
        row.appendChild(el("strong", "", (ch.running ? "\u25cf " : "") + ch.title));
        row.appendChild(el("div", "pg-job-sub", ch.status + (ch.summary ? (" — " + ch.summary) : "")));
        row.addEventListener("click", function(){ if (callbacks.onPickChat) { callbacks.onPickChat(ch); } });
        body.appendChild(row);
      });
    }

    if (cyc.neverDo && cyc.neverDo.length) {
      body.appendChild(el("div", "pg-rail-label", "Pipeline Guardrails (Never Do)"));
      var ul = el("div", "pg-cyc-never");
      cyc.neverDo.slice(0, 6).forEach(function(n){ ul.appendChild(el("div", "pg-job-sub", "\u2022 " + n)); });
      body.appendChild(ul);
    }
  }

  var aiMenuHideTimer = null;
  function renderAiViewDropdown(modeWrap, state, onChange){
    var lastAi = state.lastAiMode === "columns" ? "columns" : "pyramid";
    var curAi = state.layoutMode === "columns" ? "columns" : (state.layoutMode === "pyramid" ? "pyramid" : lastAi);
    var isAiActive = state.layoutMode === "pyramid" || state.layoutMode === "columns";
    var trigLbl = (curAi === "columns" ? "\u2630 AI Flow" : "\u25b2 AI Pyramid") + " \u25be";
    var trig = el("button", "pg-tree-pill pg-ai-dd-btn", trigLbl);
    trig.type = "button";
    trig.id = "pg-ai-view-btn";
    trig.setAttribute("aria-haspopup", "menu");
    trig.setAttribute("aria-expanded", "false");
    trig.setAttribute("aria-pressed", isAiActive ? "true" : "false");
    trig.title = "Hover to switch between AI Pyramid and AI Flow";

    var menu = document.getElementById("pg-ai-view-menu");
    if (menu && menu.parentNode) { menu.parentNode.removeChild(menu); }
    menu = el("div", "pg-ai-menu");
    menu.id = "pg-ai-view-menu";
    menu.setAttribute("role", "menu");
    menu.hidden = true;

    function openMenu(){
      if (aiMenuHideTimer) { clearTimeout(aiMenuHideTimer); aiMenuHideTimer = null; }
      var r = trig.getBoundingClientRect();
      menu.style.left = Math.max(8, Math.round(r.left)) + "px";
      menu.style.top = Math.round(r.bottom + 4) + "px";
      menu.hidden = false;
      trig.setAttribute("aria-expanded", "true");
    }
    function scheduleClose(){
      if (aiMenuHideTimer) { clearTimeout(aiMenuHideTimer); }
      aiMenuHideTimer = setTimeout(function(){ menu.hidden = true; trig.setAttribute("aria-expanded", "false"); }, 160);
    }
    function pickMode(mode){
      if (aiMenuHideTimer) { clearTimeout(aiMenuHideTimer); aiMenuHideTimer = null; }
      menu.hidden = true;
      trig.setAttribute("aria-expanded", "false");
      state.lastAiMode = mode;
      state.layoutMode = mode;
      state.nodePos = {};
      onChange(true);
    }

    [["pyramid", "\u25b2 AI Pyramid", "Lead \u2192 Sub-Chats \u2192 Subagents"], ["columns", "\u2630 AI Flow", "4-column live pipeline view"]].forEach(function(item){
      var opt = el("button", "pg-ai-opt"); opt.type = "button";
      opt.setAttribute("role", "menuitemradio");
      opt.setAttribute("data-ai-mode", item[0]);
      opt.setAttribute("aria-checked", state.layoutMode === item[0] ? "true" : "false");
      opt.appendChild(el("span", "pg-ai-opt-lbl", item[1] + (state.layoutMode === item[0] ? " \u2713" : "")));
      opt.appendChild(el("span", "pg-ai-opt-sub", item[2]));
      opt.addEventListener("click", function(ev){ ev.stopPropagation(); pickMode(item[0]); });
      menu.appendChild(opt);
    });

    trig.addEventListener("mouseenter", openMenu);
    trig.addEventListener("focus", openMenu);
    trig.addEventListener("mouseleave", scheduleClose);
    trig.addEventListener("click", function(){ pickMode(curAi); });
    menu.addEventListener("mouseenter", function(){ if (aiMenuHideTimer) { clearTimeout(aiMenuHideTimer); aiMenuHideTimer = null; } });
    menu.addEventListener("mouseleave", scheduleClose);

    document.body.appendChild(menu);
    modeWrap.appendChild(trig);
  }

  window.__orchPlaygroundCyclesRender = {
    renderCard: renderCard,
    renderCyclesLeftRail: renderCyclesLeftRail,
    renderInspector: renderInspector,
    renderAiViewDropdown: renderAiViewDropdown
  };
})();
'@
}
