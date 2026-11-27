# OrchPlaygroundInspectorScript.ps1 - Right Workflow Controller & Node Inspector Drawer.
# Renders live node status, stall diagnosis, live Claude plan checklist, capture preview,
# decision resolve + 1-click dismiss, lifecycle controls, and inline live thread feed.
# Pure DOM (zero innerHTML), zero external URLs. Windows PowerShell 5.1 only.

function Get-OrchPlaygroundInspectorJs {
@'
  function postPgAction(payload, statusEl, onSuccess, onError, attempt){
    ctrl = getCtrl();
    state.canAct = !!(ctrl && ctrl.token);
    if (!state.canAct) {
      if (statusEl) { statusEl.className = "pg-ins-status err"; statusEl.textContent = "Start orch serve to enable workflow actions."; }
      if (onError) { onError("Read-only mode"); }
      return;
    }
    var tries = Number(attempt || 0);
    if (statusEl) { statusEl.className = "pg-ins-status"; statusEl.textContent = tries ? "Retrying..." : "Sending..."; }
    var hdrs = { "Content-Type": "application/json", "X-Orch-Token": ctrl.token };
    try { if (window.__ORCH_HUB__ && window.__ORCH_HUB__.csrfToken) { hdrs["X-CSRF-Token"] = window.__ORCH_HUB__.csrfToken; } } catch (e) { }
    fetch("/api/action", {
      method: "POST",
      headers: hdrs,
      body: JSON.stringify(payload)
    }).then(function(r){ return r.json().catch(function(){ return {}; }).then(function(j){ return { status: r.status, ok: r.ok && j && j.ok !== false, data: j || {} }; }); })
      .then(function(res){
        if (!res.ok && res.status === 409 && res.data && res.data.retry && tries < 2) {
          window.setTimeout(function(){ postPgAction(payload, statusEl, onSuccess, onError, tries + 1); }, 450 * (tries + 1));
          return;
        }
        if (statusEl) {
          statusEl.className = "pg-ins-status " + (res.ok ? "ok" : "err");
          statusEl.textContent = res.ok ? (res.data.message || res.data.text || res.data.note || "Done.") : (res.data.error || res.data.message || "Action rejected.");
        }
        if (res.ok) { if (onSuccess) { onSuccess(res.data); } }
        else if (onError) { onError(res.data.error || res.data.message || ("HTTP " + res.status)); }
      }).catch(function(err){
        var msg = "Request failed: " + String(err && err.message || err);
        if (statusEl) { statusEl.className = "pg-ins-status err"; statusEl.textContent = msg; }
        if (onError) { onError(msg); }
      });
  }

  function syncToolbarControls(){
    var liveOn = !!(state.canAct || state.isServer);
    var livePill = document.getElementById("pg-live-pill");
    if (livePill) {
      livePill.classList.toggle("on", liveOn);
      var lbl = livePill.querySelector("span:last-child");
      if (lbl) { lbl.textContent = liveOn ? "Live" : "Static"; }
    }
    ["pg-refresh-btn", "pg-proto-btn", "pg-add-note-btn"].forEach(function(id){
      var b = document.getElementById(id);
      if (b && !b.getAttribute("data-busy")) { b.disabled = !state.canAct; }
    });
    var holdBtn = document.getElementById("pg-fleet-hold");
    if (!holdBtn || holdBtn.getAttribute("data-busy") === "true") { return; }
    var d = getData();
    if (!state.liveHoldsApplied && Array.isArray(window.__ORCH_LIVE_HOLDS__)) {
      state.liveHoldsApplied = true;
      if (d) { d.holds = window.__ORCH_LIVE_HOLDS__; window.__orchPlaygroundData = d; }
    }
    var holds = Array.isArray(d.holds) ? d.holds : [];
    var paused = (state.fleetOverride && Date.now() < state.fleetOverride.until)
      ? !!state.fleetOverride.paused
      : holds.length > 0;
    holdBtn.textContent = paused ? "Resume Fleet" : "Pause Fleet";
    holdBtn.classList.toggle("paused", paused);
    holdBtn.setAttribute("data-held", paused ? "true" : "false");
    holdBtn.disabled = !state.canAct;
  }

  window.__orchPlaygroundSyncHolds = function(nextHolds){
    if (!Array.isArray(nextHolds)) { return; }
    var d = getData();
    if (d) { d.holds = nextHolds; window.__orchPlaygroundData = d; }
    state.fleetOverride = { paused: nextHolds.length > 0, until: Date.now() + 25000 };
    syncToolbarControls();
  };

  function handleFleetHoldClick(holdBtn){
    if (!holdBtn || holdBtn.getAttribute("data-busy") === "true") { return; }
    var wasPaused = holdBtn.getAttribute("data-held") === "true";
    var act = wasPaused ? "resume" : "pause";
    var topSt = document.getElementById("refresh-status");
    holdBtn.setAttribute("data-busy", "true");
    holdBtn.disabled = true;
    holdBtn.textContent = act === "pause" ? "Pausing..." : "Resuming...";
    if (topSt) { topSt.textContent = act === "pause" ? "Pausing fleet..." : "Resuming fleet..."; }
    postPgAction({ action: act }, null, function(data){
      holdBtn.removeAttribute("data-busy");
      var nextHolds = (data && Array.isArray(data.holds)) ? data.holds : (act === "pause" ? [{ name: "bridge-launch", actor: "user-dashboard" }] : []);
      if (window.__orchSyncLiveHolds) { window.__orchSyncLiveHolds(nextHolds); }
      else { window.__orchPlaygroundSyncHolds(nextHolds); }
      var nextPaused = nextHolds.length > 0;
      if (topSt) {
        topSt.textContent = nextPaused
          ? (data && data.keptText ? ("Kept hold: " + data.keptText) : "Fleet paused.")
          : "Fleet resumed.";
      }
      if (data && data.keptText) { holdBtn.title = "Non-dashboard hold still active: " + data.keptText; }
      else { holdBtn.title = nextPaused ? "Resume fleet execution" : "Pause fleet execution"; }
    }, function(errMsg){
      holdBtn.removeAttribute("data-busy");
      syncToolbarControls();
      if (topSt) { topSt.textContent = "Fleet toggle failed: " + errMsg; }
    });
  }

  function handleToolbarRefreshClick(refBtn, onDone){
    if (!refBtn || refBtn.getAttribute("data-busy") === "true") { return; }
    refBtn.setAttribute("data-busy", "true");
    refBtn.disabled = true;
    refBtn.textContent = "Refreshing...";
    postPgAction({ action: "refresh" }, null, function(){
      refBtn.removeAttribute("data-busy");
      refBtn.textContent = "\u21bb Refresh";
      refBtn.disabled = !state.canAct;
      if (onDone) { onDone(); }
    }, function(){
      refBtn.removeAttribute("data-busy");
      refBtn.textContent = "\u21bb Refresh";
      refBtn.disabled = !state.canAct;
    });
  }

  function loadInlineThread(threadName, feedEl){
    if (!feedEl || !state.isServer) { return; }
    fetch("/api/thread?name=" + encodeURIComponent(threadName) + "&last=8")
      .then(function(r){ return r.ok ? r.json() : null; })
      .then(function(j){
        if (!feedEl || !feedEl.isConnected) { return; }
        feedEl.textContent = "";
        var msgs = (j && Array.isArray(j.messages)) ? j.messages.slice(-6) : [];
        if (!msgs.length) { feedEl.appendChild(el("div", "pg-job-sub", "No recent messages on " + threadName + ".")); return; }
        msgs.forEach(function(m){
          var row = el("div", "pg-ins-msg");
          var meta = el("div", "pg-ins-msg-meta");
          meta.appendChild(el("span", "", String(m.from || m.route || "msg")));
          var ag = fmtAge(m.sourceUtc || m.utc);
          meta.appendChild(el("span", "", ag.clock || ag.text || ""));
          row.appendChild(meta);
          row.appendChild(el("div", "pg-ins-msg-txt", String(m.text || "").slice(0, 260)));
          feedEl.appendChild(row);
        });
        feedEl.scrollTop = feedEl.scrollHeight;
      }).catch(function(){
        if (feedEl && feedEl.isConnected) { feedEl.textContent = ""; feedEl.appendChild(el("div", "pg-job-sub", "Thread feed unavailable.")); }
      });
  }

  function renderPlanList(items){
    var wrap = el("div", "pg-plan-list");
    (items || []).forEach(function(it){
      if (!it || !it.content) { return; }
      var st = String(it.status || "pending").toLowerCase();
      var cls = st === "completed" || st === "done" ? "done" : (st === "in_progress" ? "active" : "pending");
      var ico = cls === "done" ? "\u2713" : (cls === "active" ? "\u25cf" : "\u25cb");
      var row = el("div", "pg-plan-step " + cls);
      row.appendChild(el("span", "pg-plan-ico", ico));
      row.appendChild(el("span", "", String(it.content)));
      wrap.appendChild(row);
    });
    return wrap;
  }

  function renderInspector(nd, state, callbacks){
    var aside = document.getElementById("pg-inspector");
    var titleEl = document.getElementById("pg-ins-title");
    var iconEl = document.getElementById("pg-ins-icon");
    var body = document.getElementById("pg-ins-body");
    if (!aside || !body) { return; }
    if (!nd) { aside.hidden = true; return; }
    if (nd.kind === "team-note" && window.__orchFlowNotesInspect) {
      window.__orchFlowNotesInspect(nd, state, aside, titleEl, iconEl, body, callbacks);
      return;
    }
    if (nd.kind === "orch-dev-chat" && window.__orchDevInspect) {
      window.__orchDevInspect(nd, state, aside, titleEl, iconEl, body);
      return;
    }
    if (nd.kind === "codex-prototype" && window.__orchProtoInspect) {
      window.__orchProtoInspect(nd, state, aside, titleEl, iconEl, body);
      return;
    }
    if ((nd.kind === "cycle-system" || nd.kind === "cycle-header" || nd.kind === "cycle-step") && window.__orchPlaygroundCyclesRender) {
      window.__orchPlaygroundCyclesRender.renderInspector(nd, state, aside, titleEl, iconEl, body, makeMark, callbacks);
      return;
    }
    aside.hidden = false;
    if (titleEl) { titleEl.textContent = nd.title || nd.brand || "Node"; }
    if (iconEl) { iconEl.textContent = ""; iconEl.appendChild(makeMark(nd.icon, 18)); }
    body.textContent = "";

    var pill = el("div", "pg-node-status " + (nd.statusClass || "capture"));
    pill.appendChild(el("span", "dot"));
    pill.appendChild(el("span", "", nd.statusText + (nd.elapsed ? (" \u00b7 " + nd.elapsed) : "")));
    body.appendChild(pill);

    if (nd.bucket === "stalled" || nd.bucket === "decision") {
      var al = el("div", "pg-ins-alert" + (nd.bucket === "decision" || nd.subKind === "queued" ? " warn" : ""));
      al.appendChild(el("strong", "", nd.bucket === "decision" ? "Open Decision Blocker: " : "Stall Diagnosis: "));
      al.appendChild(document.createTextNode(nd.stallReason || nd.summary || "Needs attention."));
      body.appendChild(al);
    } else if (nd.summary) {
      body.appendChild(el("div", "pg-node-box", nd.summary));
    }

    if (nd.checklist && nd.checklist.length) {
      body.appendChild(el("div", "pg-rail-label", "Live Plan Steps"));
      body.appendChild(renderPlanList(nd.checklist));
    }
    if (nd.activeSubagents > 0) {
      body.appendChild(el("div", "pg-sub-pill", "\u25cf " + nd.activeSubagents + " subagent" + (nd.activeSubagents > 1 ? "s" : "") + " working"));
    }

    if (nd.capture && nd.capture.url) {
      var im = el("img", "pg-ins-img");
      im.src = nd.capture.url; im.alt = nd.capture.name || "Capture preview";
      im.title = "Click to open full-screen annotator";
      im.width = 300; im.height = 180; im.loading = "lazy";
      im.addEventListener("click", function(){
        if (window.__orchPlaygroundAnnotate) { window.__orchPlaygroundAnnotate(nd.capture, nd.sysId); }
      });
      body.appendChild(im);
      var annBtn = el("button", "btn", "\u270e Annotate & Mark Bugs for AI"); annBtn.type = "button";
      annBtn.addEventListener("click", function(){
        if (window.__orchPlaygroundAnnotate) { window.__orchPlaygroundAnnotate(nd.capture, nd.sysId); }
      });
      body.appendChild(annBtn);
    }

    var dl = el("dl", "pg-ins-kv");
    var pcLabel = nd.pcOwner ? (nd.pcOwner + (nd.pcMachine ? (" \u00b7 " + nd.pcMachine) : "") + (nd.isRemote ? " (Remote)" : " (Host)")) : "";
    [["PC / User", pcLabel], ["System", nd.sysId], ["Owner", nd.owner || nd.brand], ["Active Tool", nd.activeTool], ["Thread", nd.thread], ["Booking", nd.bookingId], ["Run", nd.folder], ["Activity", nd.ageText]].forEach(function(pair){
      if (!pair[1]) { return; }
      dl.appendChild(el("dt", "", pair[0]));
      dl.appendChild(el("dd", "", String(pair[1])));
    });
    if (dl.childNodes.length) { body.appendChild(dl); }

    var statusLine = el("div", "pg-ins-status");
    if (nd.decisionId) {
      var form = el("div", "pg-ins-form");
      form.appendChild(el("label", "pg-rail-label", "Resolve Decision"));
      var ta = el("textarea"); ta.placeholder = "Type your decision for the orchestrator...";
      form.appendChild(ta);
      var chips = el("div", "pg-ins-actions");
      var opts = (nd.options && nd.options.length) ? nd.options : ["Proceed with recommended", "Hold / defer", "Keep as is"];
      opts.slice(0, 3).forEach(function(o){
        var ob = el("button", "pg-chip", String(o)); ob.type = "button";
        ob.addEventListener("click", function(){ ta.value = String(o); ta.focus(); });
        chips.appendChild(ob);
      });
      form.appendChild(chips);
      var btnRow = el("div", "pg-ins-row-btns");
      var sub = el("button", "btn", "Submit Decision"); sub.type = "button"; sub.disabled = !state.canAct;
      sub.addEventListener("click", function(){
        var w = String(ta.value || "").trim();
        if (!w) { statusLine.className = "pg-ins-status err"; statusLine.textContent = "Type your decision words before submitting."; return; }
        callbacks.onAction({ action: "decide-answer", id: nd.decisionId, words: w }, statusLine, function(){ callbacks.onDecisionClosed(nd.decisionId); });
      });
      var disBtn = el("button", "btn pg-btn-danger", "Dismiss / Close"); disBtn.type = "button"; disBtn.disabled = !state.canAct;
      disBtn.addEventListener("click", function(){
        callbacks.onAction({ action: "chat-ask-close", id: nd.decisionId }, statusLine, function(){ callbacks.onDecisionClosed(nd.decisionId); });
      });
      btnRow.appendChild(sub); btnRow.appendChild(disBtn);
      form.appendChild(btnRow);
      body.appendChild(form);
    }

    var acts = el("div", "pg-ins-actions");
    if (nd.kind === "slot" && nd.bookingId) {
      var cbBtn = el("button", "btn pg-btn-danger", "Cancel Booking"); cbBtn.type = "button"; cbBtn.disabled = !state.canAct;
      cbBtn.addEventListener("click", function(){
        callbacks.onAction({ action: "queue-cancel", id: nd.bookingId }, statusLine, function(){
          if (callbacks.onBookingCancelled) { callbacks.onBookingCancelled(nd.bookingId); }
        });
      });
      acts.appendChild(cbBtn);
    }
    if (nd.folder && (nd.bucket === "stalled" || nd.subKind === "failed")) {
      var retryBtn = el("button", "btn", "Retry Run"); retryBtn.type = "button"; retryBtn.disabled = !state.canAct;
      retryBtn.addEventListener("click", function(){ callbacks.onAction({ action: "retry", run: nd.folder }, statusLine); });
      acts.appendChild(retryBtn);
    }
    if (nd.thread && nd.thread !== "grandplan" && nd.bucket === "running") {
      var pBtn = el("button", "btn", "Pause Thread"); pBtn.type = "button"; pBtn.disabled = !state.canAct;
      pBtn.addEventListener("click", function(){ callbacks.onAction({ action: "chat-pause", name: nd.thread }, statusLine); });
      acts.appendChild(pBtn);
    }
    if (nd.thread && nd.thread !== "grandplan" && nd.bucket === "stalled") {
      var rBtn = el("button", "btn", "Resume Thread"); rBtn.type = "button"; rBtn.disabled = !state.canAct;
      rBtn.addEventListener("click", function(){ callbacks.onAction({ action: "chat-resume", name: nd.thread }, statusLine); });
      acts.appendChild(rBtn);
    }
    if (nd.thread) {
      var hBtn = el("button", "btn", "Request Handoff"); hBtn.type = "button"; hBtn.disabled = !state.canAct;
      hBtn.addEventListener("click", function(){ callbacks.onAction({ action: "chat-handoff", name: nd.thread }, statusLine); });
      acts.appendChild(hBtn);
    }
    var dBtn = el("button", "btn", "Send Digest"); dBtn.type = "button"; dBtn.disabled = !state.canAct;
    dBtn.addEventListener("click", function(){
      var kind = nd.sysId === "world" ? "world-seed" : (nd.sysId === "buildings" ? "building-check" : "cli-slowdown");
      callbacks.onAction({ action: "control-send-digest", kind: kind, targetId: nd.title || nd.id, agent: "auto" }, statusLine);
    });
    acts.appendChild(dBtn);
    var nBtn = el("button", "btn", "+ Area Note"); nBtn.type = "button"; nBtn.disabled = !state.canAct;
    nBtn.addEventListener("click", function(){
      if (window.__orchFlowNotesOpenComposer) { window.__orchFlowNotesOpenComposer(nd.sysId || state.sysId || "all"); }
    });
    acts.appendChild(nBtn);
    body.appendChild(acts);
    body.appendChild(statusLine);

    var targetThread = nd.thread || "grandplan";
    var feedWrap = el("div", "pg-ins-form");
    feedWrap.appendChild(el("div", "pg-rail-label", "Live Thread \u00b7 " + targetThread));
    var feed = el("div", "pg-ins-feed");
    feed.appendChild(el("div", "pg-job-sub", state.isServer ? "Loading latest thread messages..." : "Static snapshot (start orch serve for live feed)."));
    feedWrap.appendChild(feed);
    var msgTa = el("textarea"); msgTa.placeholder = "Send direct instruction to " + targetThread + "...";
    feedWrap.appendChild(msgTa);
    var sendRow = el("div", "pg-ins-row-btns");
    var sendMsgBtn = el("button", "btn", "Send to " + targetThread); sendMsgBtn.type = "button"; sendMsgBtn.disabled = !state.canAct;
    sendMsgBtn.addEventListener("click", function(){
      var txt = String(msgTa.value || "").trim();
      if (!txt) { statusLine.className = "pg-ins-status err"; statusLine.textContent = "Type an instruction first."; return; }
      callbacks.onAction({ action: "chat-send", name: targetThread, text: txt, route: "auto" }, statusLine, function(){
        msgTa.value = "";
        callbacks.onLoadThread(targetThread, feed);
      });
    });
    sendRow.appendChild(sendMsgBtn);
    feedWrap.appendChild(sendRow);
    body.appendChild(feedWrap);
    if (state.isServer) { callbacks.onLoadThread(targetThread, feed); }
  }
'@
}
