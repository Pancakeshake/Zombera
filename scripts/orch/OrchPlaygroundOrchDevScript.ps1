# OrchPlaygroundOrchDevScript.ps1 - Dedicated "Orchestrator Dev (Antigravity)" chat group controller.
# Displays live transcript of the pinned Antigravity conversation, routes prompts directly via
# /api/orch-dev/chat/send, syncs live across LAN teammates via SSE, and allows rebinding the target ID.
# Pure DOM nodes only, zero external URLs. Windows PowerShell 5.1 only.

function Get-OrchPlaygroundOrchDevScript {
@'
(function(){
  "use strict";
  var dState = {
    conversationId: "dd01e7a9-865f-4e68-b230-f7bfdd2328e4",
    shortId: "dd01e7a9",
    label: "Orchestrator Dev (Antigravity)",
    mode: "accept-edits",
    agyAvailable: true,
    busy: false,
    busyActor: "",
    busyPrompt: "",
    busyElapsedSec: 0,
    lastError: "",
    messages: [],
    recentConversations: [],
    loaded: false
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
    var h = Math.round(m / 60);
    return h < 48 ? (h + "h ago") : (Math.round(h / 24) + "d ago");
  }

  function fetchOrchDev(){
    var tok = getToken();
    if (!tok) { return Promise.resolve(); }
    return fetch("/api/orch-dev/chat?limit=24", { cache: "no-store", headers: { "X-Orch-Token": tok } })
      .then(function(r){ return r.ok ? r.json() : null; })
      .then(function(j){
        if (!j || !j.ok) { return; }
        dState.conversationId = j.conversationId || dState.conversationId;
        dState.shortId = j.shortId || dState.conversationId.slice(0, 8);
        dState.label = j.label || dState.label;
        dState.mode = j.mode || "accept-edits";
        dState.agyAvailable = !!j.agyAvailable;
        dState.busy = !!j.busy;
        dState.busyActor = j.busyActor || "";
        dState.busyPrompt = j.busyPrompt || "";
        dState.busyElapsedSec = Number(j.busyElapsedSec || 0);
        dState.lastError = j.lastError || "";
        dState.messages = Array.isArray(j.messages) ? j.messages : [];
        dState.recentConversations = Array.isArray(j.recentConversations) ? j.recentConversations : [];
        dState.loaded = true;
        if (typeof window.__orchPlaygroundRefresh === "function") { window.__orchPlaygroundRefresh(); }
      })
      .catch(function(){ });
  }

  function sendOrchDev(text, statusEl, onDone){
    var tok = getToken();
    var clean = String(text || "").trim();
    if (!clean) { if (statusEl) { statusEl.className = "pg-ins-status err"; statusEl.textContent = "Type a message first."; } return; }
    if (!tok) { if (statusEl) { statusEl.className = "pg-ins-status err"; statusEl.textContent = "Open via Hub to route to Antigravity."; } return; }
    if (statusEl) { statusEl.className = "pg-ins-status"; statusEl.textContent = "Routing to Antigravity (" + dState.shortId + ")..."; }
    fetch("/api/orch-dev/chat/send", {
      method: "POST",
      headers: { "Content-Type": "application/json", "X-Orch-Token": tok },
      body: JSON.stringify({ text: clean })
    }).then(function(r){ return r.json().then(function(j){ return { ok: r.ok && j && j.ok !== false, data: j || {} }; }); })
      .then(function(res){
        if (statusEl) {
          statusEl.className = "pg-ins-status " + (res.ok ? "ok" : "err");
          statusEl.textContent = res.ok ? (res.data.message || "Sent to Antigravity.") : (res.data.error || "Send failed.");
        }
        if (res.ok) { fetchOrchDev(); if (onDone) { onDone(); } }
      }).catch(function(err){
        if (statusEl) { statusEl.className = "pg-ins-status err"; statusEl.textContent = String(err); }
      });
  }

  function injectNode(nodes, edges, leadNode, sys, pgState){
    if (!sys || (sys.id !== "orch-dev" && sys.id !== "all")) { return; }
    if (sys.id === "all" && pgState.filter !== "all") { return; }
    var lastMsg = dState.messages.length ? dState.messages[dState.messages.length - 1] : null;
    var preview = dState.busy
      ? ("Working on prompt from " + (dState.busyActor || "User") + " (" + dState.busyElapsedSec + "s): " + dState.busyPrompt)
      : (lastMsg ? ((lastMsg.author || lastMsg.role) + ": " + String(lastMsg.text || "").slice(0, 140)) : "Direct link to current Antigravity chat.");
    var nd = {
      id: "orch-dev:chat",
      col: 2,
      x: 348,
      y: 82,
      w: 274,
      h: 162,
      kind: "orch-dev-chat",
      bucket: dState.busy ? "running" : "capture",
      tone: dState.busy ? "tone-running" : "tone-claude",
      icon: "antigravity",
      brand: "Antigravity Direct",
      title: "Orchestrator Dev (" + dState.shortId + ")",
      statusText: dState.busy ? ("Working (" + dState.busyElapsedSec + "s)") : (dState.agyAvailable ? ("Pinned \u00b7 " + dState.shortId) : "agy.exe missing"),
      statusClass: dState.busy ? "running" : (dState.agyAvailable ? "review" : "stalled"),
      summary: preview,
      sysId: "orch-dev",
      thread: "orch-dev",
      owner: "Antigravity Chat"
    };
    if (sys.id === "orch-dev") {
      for (var i = nodes.length - 1; i >= 0; i--) {
        if (nodes[i].kind === "idle") { nodes.splice(i, 1); }
      }
      nodes.push(nd);
      if (leadNode) {
        leadNode.thread = "orch-dev";
        leadNode.brand = "Antigravity";
        leadNode.icon = "antigravity";
        edges.push({ from: leadNode, to: nd, color: "#a78bfa", marker: "pg-arr-purple", active: dState.busy });
      }
    } else {
      nodes.push(nd);
      if (leadNode) {
        edges.push({ from: leadNode, to: nd, color: "#a78bfa", marker: "pg-arr-purple", active: dState.busy });
      }
    }
  }

  function renderCard(nd, pgState, cbs){
    var card = el("div", "pg-node " + (nd.tone || "tone-claude"));
    if (pgState.selectedId === nd.id) { card.classList.add("selected"); }
    card.style.left = Math.round(nd.x) + "px";
    card.style.top = Math.round(nd.y) + "px";
    card.style.width = nd.w + "px";
    card.style.minHeight = nd.h + "px";
    card.setAttribute("tabindex", "0");
    card.setAttribute("data-pg-node", nd.id);

    var head = el("div", "pg-node-head");
    var left = el("div", "pg-node-brand");
    left.appendChild(el("span", "pg-note-tag handoff", "ANTIGRAVITY"));
    left.appendChild(el("span", "pg-note-area-pill", dState.shortId));
    head.appendChild(left);
    head.appendChild(el("span", "pg-note-row-top", dState.messages.length + " msgs"));
    card.appendChild(head);

    card.appendChild(el("div", "pg-node-title", nd.title));
    var st = el("div", "pg-node-status " + (nd.statusClass || "review"));
    st.appendChild(el("span", "dot"));
    st.appendChild(el("span", "", nd.statusText));
    card.appendChild(st);
    card.appendChild(el("div", "pg-node-box", nd.summary));

    var pick = function(){ if (cbs.wasDragged && cbs.wasDragged()) { return; } cbs.onSelectNode(nd); };
    card.addEventListener("click", pick);
    card.addEventListener("keydown", function(ev){ if (ev.key === "Enter" || ev.key === " ") { ev.preventDefault(); cbs.onSelectNode(nd); } });
    return card;
  }

  function renderInspector(nd, pgState, aside, titleEl, iconEl, body){
    aside.hidden = false;
    if (titleEl) { titleEl.textContent = "Orchestrator Dev · Antigravity"; }
    if (iconEl) { iconEl.textContent = ""; iconEl.appendChild(el("span", "pg-note-tag handoff", "LIVE")); }
    body.textContent = "";

    var stPill = el("div", "pg-node-status " + (dState.busy ? "running" : "review"));
    stPill.appendChild(el("span", "dot"));
    stPill.appendChild(el("span", "", dState.busy
      ? ("Working on " + (dState.busyActor || "User") + "'s message (" + dState.busyElapsedSec + "s)")
      : ("Routed to chat " + dState.conversationId)));
    body.appendChild(stPill);

    if (dState.lastError) {
      var al = el("div", "pg-ins-alert");
      al.appendChild(el("strong", "", "Last Bridge Error: "));
      al.appendChild(document.createTextNode(dState.lastError));
      body.appendChild(al);
    }

    body.appendChild(el("div", "pg-rail-label", "Live Antigravity Chat Feed (" + dState.messages.length + ")"));
    var feed = el("div", "pg-ins-feed");
    if (!dState.messages.length) {
      feed.appendChild(el("div", "pg-job-sub", "No messages loaded yet for " + dState.shortId + "."));
    } else {
      dState.messages.slice(-14).forEach(function(m){
        var row = el("div", "pg-ins-msg");
        var meta = el("div", "pg-ins-msg-meta");
        meta.appendChild(el("span", "", (m.author || m.role || "msg") + (m.role === "assistant" && m.model ? (" \u00b7 " + m.model) : "")));
        meta.appendChild(el("span", "", relTime(m.utc)));
        row.appendChild(meta);
        row.appendChild(el("div", "pg-ins-msg-txt", String(m.text || "").slice(0, 420)));
        feed.appendChild(row);
      });
    }
    body.appendChild(feed);
    window.setTimeout(function(){ feed.scrollTop = feed.scrollHeight; }, 10);

    var statusLine = el("div", "pg-ins-status");
    var form = el("div", "pg-ins-form");
    form.appendChild(el("label", "pg-rail-label", "Message Current Antigravity Chat"));
    var ta = el("textarea");
    ta.placeholder = "Ask or instruct this Antigravity chat (" + dState.shortId + ")... (Ctrl+Enter to send)";
    ta.disabled = !pgState.canAct || dState.busy;
    form.appendChild(ta);
    var btnRow = el("div", "pg-ins-row-btns");
    var sendBtn = el("button", "pg-cmd-send", dState.busy ? "Antigravity Working..." : "Send to Antigravity");
    sendBtn.type = "button"; sendBtn.disabled = !pgState.canAct || dState.busy;
    var doSend = function(){ sendOrchDev(ta.value, statusLine, function(){ ta.value = ""; }); };
    sendBtn.addEventListener("click", doSend);
    ta.addEventListener("keydown", function(ev){ if ((ev.ctrlKey || ev.metaKey) && ev.key === "Enter") { ev.preventDefault(); doSend(); } });
    var refBtn = el("button", "btn", "Refresh Feed"); refBtn.type = "button";
    refBtn.addEventListener("click", fetchOrchDev);
    btnRow.appendChild(sendBtn); btnRow.appendChild(refBtn);
    form.appendChild(btnRow);
    form.appendChild(statusLine);
    body.appendChild(form);

    /* Route configuration: switch pinned Antigravity chat ID or execution mode */
    var cfgBox = el("div", "pg-ins-form");
    cfgBox.appendChild(el("div", "pg-rail-label", "Antigravity Route Target"));
    var recSel = el("select", "pg-cmd-route");
    var curOpt = el("option", "", "Pinned: " + dState.shortId + " (current)");
    curOpt.value = dState.conversationId;
    recSel.appendChild(curOpt);
    (dState.recentConversations || []).forEach(function(rc){
      if (!rc || !rc.id || rc.id === dState.conversationId) { return; }
      var o = el("option", "", rc.id.slice(0, 8) + " \u00b7 " + (rc.title || "Chat"));
      o.value = rc.id;
      recSel.appendChild(o);
    });
    var idIn = el("input"); idIn.type = "text"; idIn.className = "pg-rail-search";
    idIn.value = dState.conversationId; idIn.placeholder = "Antigravity conversation ID";
    recSel.addEventListener("change", function(){ idIn.value = recSel.value; });

    var modeSel = el("select", "pg-cmd-route");
    [["accept-edits","Mode: accept-edits"],["auto","Mode: auto"],["plan","Mode: plan"]].forEach(function(p){
      var o = el("option", "", p[1]); o.value = p[0];
      if (p[0] === dState.mode) { o.selected = true; }
      modeSel.appendChild(o);
    });
    var saveCfg = el("button", "btn", "Update Route"); saveCfg.type = "button"; saveCfg.disabled = !pgState.canAct;
    saveCfg.addEventListener("click", function(){
      var tok = getToken();
      if (!tok) { return; }
      fetch("/api/orch-dev/chat/config", {
        method: "POST",
        headers: { "Content-Type": "application/json", "X-Orch-Token": tok },
        body: JSON.stringify({ conversationId: String(idIn.value || "").trim(), mode: modeSel.value })
      }).then(function(r){ return r.json(); }).then(function(j){
        statusLine.className = "pg-ins-status " + (j && j.ok ? "ok" : "err");
        statusLine.textContent = (j && j.ok) ? ("Pinned to " + String(j.conversationId || "").slice(0, 8)) : ((j && j.error) || "Update failed");
        if (j && j.ok) { fetchOrchDev(); }
      }).catch(function(e){ statusLine.className = "pg-ins-status err"; statusLine.textContent = String(e); });
    });
    cfgBox.appendChild(recSel);
    cfgBox.appendChild(idIn);
    var cfgRow = el("div", "pg-ins-row-btns");
    cfgRow.appendChild(modeSel); cfgRow.appendChild(saveCfg);
    cfgBox.appendChild(cfgRow);
    body.appendChild(cfgBox);
  }

  window.__orchDevChatSync = fetchOrchDev;
  window.__orchDevGetStatus = function(){ return dState; };
  window.__orchDevInjectNode = injectNode;
  window.__orchDevRenderCard = renderCard;
  window.__orchDevInspect = renderInspector;

  fetchOrchDev();
  window.setInterval(function(){
    var panel = document.getElementById("panel-chat");
    if (dState.busy && panel && !panel.hidden && document.visibilityState === "visible") { fetchOrchDev(); }
  }, 5000);
})();
'@
}
