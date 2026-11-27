# OrchPlaygroundNotesScript.ps1 - Client controller for shared user-to-user Area Notes in Chat Flow.
# Loads/saves persistent notes via /api/flow-notes, renders draggable sticky cards in the flow graph,
# syncs live across LAN teammates via SSE, and provides an inline reply thread inside #pg-inspector.
# Pure DOM nodes only, zero external URLs. Windows PowerShell 5.1 only.

function Get-OrchPlaygroundNotesScript {
@'
(function(){
  "use strict";
  var AREA_LABELS = {
    all: "General", "orch-dev": "Orch Dev", world: "World", props: "Props", buildings: "Buildings",
    characters: "Characters", gameplay: "Gameplay", testing: "Testing", orch: "Orch"
  };
  var KIND_COLORS = {
    note: { hex: "#38bdf8", marker: "pg-arr-cyan", tone: "tone-note", label: "NOTE" },
    handoff: { hex: "#a78bfa", marker: "pg-arr-purple", tone: "tone-note-handoff", label: "HANDOFF" },
    blocker: { hex: "#f87171", marker: "pg-arr-red", tone: "tone-note-blocker", label: "BLOCKER" },
    idea: { hex: "#34d399", marker: "pg-arr-green", tone: "tone-note-idea", label: "IDEA" }
  };

  var nState = {
    notes: [],
    byArea: {},
    openCount: 0,
    onlineUsers: [],
    currentUser: "",
    showResolved: false,
    composerKind: "note",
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
  function areaLabel(a){ return AREA_LABELS[String(a || "all").toLowerCase()] || String(a || "General"); }
  function kindInfo(k){ return KIND_COLORS[String(k || "note").toLowerCase()] || KIND_COLORS.note; }

  function apiReq(method, url, body){
    var tok = getToken();
    var headers = { "X-Orch-Token": tok };
    var opts = { method: method, headers: headers };
    if (body !== undefined) {
      headers["Content-Type"] = "application/json";
      opts.body = JSON.stringify(body);
    }
    return fetch(url, opts).then(function(r){
      return r.json().then(function(j){ return { ok: r.ok && j && j.ok !== false, status: r.status, data: j || {} }; });
    });
  }

  function filteredNotes(sysId, includeRes){
    var target = String(sysId || "all").toLowerCase();
    return nState.notes.filter(function(n){
      if (!includeRes && n.resolved) { return false; }
      if (target === "all") { return true; }
      return n.area === target || n.area === "all";
    });
  }

  function updateDatalist(){
    var dl = document.getElementById("pg-nc-users");
    if (!dl) { return; }
    dl.textContent = "";
    var seen = Object.create(null);
    (nState.onlineUsers || []).forEach(function(u){
      var nm = u && u.displayName ? String(u.displayName) : "";
      if (nm && !seen[nm]) { seen[nm] = true; var o = el("option"); o.value = nm; dl.appendChild(o); }
    });
    nState.notes.forEach(function(n){
      [n.author, n.forUser].forEach(function(nm){
        if (nm && !seen[nm]) { seen[nm] = true; var o = el("option"); o.value = nm; dl.appendChild(o); }
      });
    });
  }

  function syncTopBadge(){
    var cnt = document.getElementById("pg-cnt-notes");
    if (cnt) { cnt.textContent = String(nState.openCount || 0); }
    var addBtn = document.getElementById("pg-add-note-btn");
    if (addBtn) { addBtn.disabled = !getToken(); }
  }

  function fetchNotes(){
    var tok = getToken();
    if (!tok) { syncTopBadge(); return Promise.resolve(); }
    return fetch("/api/flow-notes?includeResolved=1", { cache: "no-store", headers: { "X-Orch-Token": tok } })
      .then(function(r){ return r.ok ? r.json() : null; })
      .then(function(j){
        if (!j || !j.ok) { return; }
        nState.notes = Array.isArray(j.notes) ? j.notes : [];
        nState.byArea = j.byArea || {};
        nState.openCount = Number(j.openCount || 0);
        nState.onlineUsers = Array.isArray(j.onlineUsers) ? j.onlineUsers : [];
        nState.currentUser = j.currentUser || "";
        nState.loaded = true;
        syncTopBadge();
        updateDatalist();
        if (typeof window.__orchPlaygroundRefresh === "function") { window.__orchPlaygroundRefresh(); }
      })
      .catch(function(){ });
  }

  function openComposer(defaultArea){
    var dlg = document.getElementById("pg-note-composer");
    if (!dlg) { return; }
    var areaSel = document.getElementById("pg-nc-area");
    var txt = document.getElementById("pg-nc-text");
    var st = document.getElementById("pg-nc-status");
    if (areaSel && defaultArea) { areaSel.value = defaultArea; }
    if (st) { st.className = "pg-ins-status"; st.textContent = ""; }
    updateDatalist();
    dlg.hidden = false;
    if (txt) { txt.focus(); }
  }

  function closeComposer(){
    var dlg = document.getElementById("pg-note-composer");
    if (dlg) { dlg.hidden = true; }
  }

  function submitComposer(){
    var areaSel = document.getElementById("pg-nc-area");
    var forIn = document.getElementById("pg-nc-for");
    var txt = document.getElementById("pg-nc-text");
    var st = document.getElementById("pg-nc-status");
    var btn = document.getElementById("pg-nc-submit");
    if (!txt || !st) { return; }
    var bodyTxt = String(txt.value || "").trim();
    if (!bodyTxt) { st.className = "pg-ins-status err"; st.textContent = "Write a note first."; txt.focus(); return; }
    if (!getToken()) { st.className = "pg-ins-status err"; st.textContent = "Open via Hub to save notes."; return; }
    if (btn) { btn.disabled = true; }
    st.className = "pg-ins-status"; st.textContent = "Posting...";
    apiReq("POST", "/api/flow-notes", {
      area: areaSel ? areaSel.value : "all",
      kind: nState.composerKind,
      text: bodyTxt,
      forUser: forIn ? String(forIn.value || "").trim() : ""
    }).then(function(res){
      if (btn) { btn.disabled = false; }
      if (!res.ok) { st.className = "pg-ins-status err"; st.textContent = res.data.error || "Could not post note."; return; }
      txt.value = "";
      if (forIn) { forIn.value = ""; }
      closeComposer();
      fetchNotes();
    }).catch(function(err){
      if (btn) { btn.disabled = false; }
      st.className = "pg-ins-status err"; st.textContent = String(err);
    });
  }

  function injectGraphNodes(nodes, edges, leadNode, sys, pgState){
    var showRes = nState.showResolved || pgState.filter === "notes";
    var list = filteredNotes(sys ? sys.id : "all", showRes);
    if (!list.length) { return; }
    var showList = (pgState.filter === "notes" ? list : list.slice(0, 8));
    var maxY = 420;
    nodes.forEach(function(n){ var b = (n.y || 0) + (n.h || 140); if (b > maxY) { maxY = b; } });
    var startY = maxY + 34;
    showList.forEach(function(note, idx){
      var ki = kindInfo(note.kind);
      var colIdx = idx % 4;
      var rowIdx = Math.floor(idx / 4);
      var defX = 56 + colIdx * 282;
      var defY = startY + rowIdx * 168;
      var hasPos = typeof note.x === "number" && isFinite(note.x) && typeof note.y === "number" && isFinite(note.y);
      var nd = {
        id: "note:" + note.id,
        noteId: note.id,
        col: 0,
        x: hasPos ? note.x : defX,
        y: hasPos ? note.y : defY,
        w: 262,
        h: 138,
        kind: "team-note",
        bucket: "notes",
        tone: ki.tone + (note.resolved ? " is-resolved" : ""),
        icon: "antigravity",
        brand: ki.label,
        title: (note.author || "User") + " · " + areaLabel(note.area),
        statusText: note.resolved ? "Resolved" : ki.label,
        statusClass: note.kind === "blocker" ? "stalled" : (note.kind === "handoff" ? "review" : "running"),
        summary: note.text,
        sysId: note.area,
        note: note
      };
      nodes.push(nd);
      if (leadNode) {
        edges.push({ from: leadNode, to: nd, color: ki.hex, marker: ki.marker, dashed: true, noteEdge: true });
      }
    });
  }

  function renderNoteCard(nd, pgState, cbs){
    var note = nd.note || {};
    var ki = kindInfo(note.kind);
    var card = el("div", "pg-node " + (nd.tone || "tone-note"));
    if (pgState.selectedId === nd.id) { card.classList.add("selected"); }
    if (pgState.highlightStalled && note.kind !== "blocker") { card.classList.add("pg-dim"); }
    card.style.left = Math.round(nd.x) + "px";
    card.style.top = Math.round(nd.y) + "px";
    card.style.width = nd.w + "px";
    card.style.minHeight = nd.h + "px";
    card.setAttribute("tabindex", "0");
    card.setAttribute("data-pg-node", nd.id);

    var head = el("div", "pg-node-head");
    var left = el("div", "pg-node-brand");
    left.appendChild(el("span", "pg-note-tag " + (note.kind || "note"), note.resolved ? "RESOLVED" : ki.label));
    left.appendChild(el("span", "pg-note-area-pill", areaLabel(note.area)));
    head.appendChild(left);
    head.appendChild(el("span", "pg-note-row-top", relTime(note.updatedUtc || note.createdUtc)));
    card.appendChild(head);

    card.appendChild(el("div", "pg-note-body", note.text || ""));

    var foot = el("div", "pg-note-foot");
    var who = el("span", "");
    who.appendChild(document.createTextNode(note.author || "User"));
    if (note.forUser) {
      who.appendChild(document.createTextNode(" \u2192 "));
      who.appendChild(el("span", "pg-note-for", "@" + note.forUser));
    }
    foot.appendChild(who);
    var rc = Array.isArray(note.replies) ? note.replies.length : 0;
    foot.appendChild(el("span", "", rc > 0 ? (rc + (rc === 1 ? " reply" : " replies")) : "Click to reply"));
    card.appendChild(foot);

    var pick = function(){ if (cbs.wasDragged && cbs.wasDragged()) { return; } cbs.onSelectNode(nd); };
    card.addEventListener("click", pick);
    card.addEventListener("keydown", function(ev){ if (ev.key === "Enter" || ev.key === " ") { ev.preventDefault(); cbs.onSelectNode(nd); } });
    return card;
  }

  function renderNoteInspector(nd, pgState, aside, titleEl, iconEl, body, cbs){
    var liveNote = nState.notes.filter(function(x){ return x.id === nd.noteId; })[0] || nd.note;
    if (!liveNote) { aside.hidden = true; return; }
    var ki = kindInfo(liveNote.kind);
    aside.hidden = false;
    if (titleEl) { titleEl.textContent = (liveNote.author || "User") + " · " + areaLabel(liveNote.area) + " Note"; }
    if (iconEl) { iconEl.textContent = ""; iconEl.appendChild(el("span", "pg-note-tag " + (liveNote.kind || "note"), ki.label)); }
    body.textContent = "";

    var stLine = el("div", "pg-ins-status");
    var controlsRow = el("div", "pg-nc-grid");
    var areaLbl = el("label", "pg-nc-field"); areaLbl.appendChild(el("span", "", "Area"));
    var areaSel = el("select");
    Object.keys(AREA_LABELS).forEach(function(k){
      var o = el("option", "", AREA_LABELS[k]); o.value = k;
      if (k === liveNote.area) { o.selected = true; }
      areaSel.appendChild(o);
    });
    areaSel.disabled = !pgState.canAct;
    areaSel.addEventListener("change", function(){
      apiReq("PATCH", "/api/flow-notes/" + encodeURIComponent(liveNote.id), { area: areaSel.value }).then(fetchNotes);
    });
    areaLbl.appendChild(areaSel);

    var kindLbl = el("label", "pg-nc-field"); kindLbl.appendChild(el("span", "", "Kind"));
    var kindSel = el("select");
    [["note","Note"],["handoff","Handoff"],["blocker","Blocker"],["idea","Idea"]].forEach(function(pair){
      var o = el("option", "", pair[1]); o.value = pair[0];
      if (pair[0] === liveNote.kind) { o.selected = true; }
      kindSel.appendChild(o);
    });
    kindSel.disabled = !pgState.canAct;
    kindSel.addEventListener("change", function(){
      apiReq("PATCH", "/api/flow-notes/" + encodeURIComponent(liveNote.id), { kind: kindSel.value }).then(fetchNotes);
    });
    kindLbl.appendChild(kindSel);
    controlsRow.appendChild(areaLbl); controlsRow.appendChild(kindLbl);
    body.appendChild(controlsRow);

    var dl = el("dl", "pg-ins-kv");
    [["Author", liveNote.author], ["For", liveNote.forUser || "Anyone"], ["Updated", relTime(liveNote.updatedUtc || liveNote.createdUtc)],
      ["Status", liveNote.resolved ? ("Resolved by " + (liveNote.resolvedBy || "user")) : "Open"]].forEach(function(p){
      dl.appendChild(el("dt", "", p[0])); dl.appendChild(el("dd", "", String(p[1] || "-")));
    });
    body.appendChild(dl);

    var editTa = el("textarea", "pg-nc-text");
    editTa.rows = 3; editTa.value = liveNote.text || ""; editTa.disabled = !pgState.canAct;
    body.appendChild(editTa);

    var actRow = el("div", "pg-ins-actions");
    var saveBtn = el("button", "btn", "Save Edit"); saveBtn.type = "button"; saveBtn.disabled = !pgState.canAct;
    saveBtn.addEventListener("click", function(){
      var t = String(editTa.value || "").trim();
      if (!t) { stLine.className = "pg-ins-status err"; stLine.textContent = "Note text cannot be empty."; return; }
      apiReq("PATCH", "/api/flow-notes/" + encodeURIComponent(liveNote.id), { text: t }).then(function(r){
        stLine.className = "pg-ins-status " + (r.ok ? "ok" : "err");
        stLine.textContent = r.ok ? "Note updated." : (r.data.error || "Update failed.");
        if (r.ok) { fetchNotes(); }
      });
    });
    var resBtn = el("button", "btn", liveNote.resolved ? "Reopen" : "Resolve"); resBtn.type = "button"; resBtn.disabled = !pgState.canAct;
    resBtn.addEventListener("click", function(){
      apiReq("PATCH", "/api/flow-notes/" + encodeURIComponent(liveNote.id), { resolved: !liveNote.resolved }).then(fetchNotes);
    });
    var sendAiBtn = el("button", "btn", "Send to AI Chat"); sendAiBtn.type = "button"; sendAiBtn.disabled = !pgState.canAct;
    sendAiBtn.addEventListener("click", function(){
      var prefix = "[Team " + ki.label + " on " + areaLabel(liveNote.area) + " from " + liveNote.author + "] ";
      cbs.onAction({ action: "chat-send", name: pgState.activeThread || "grandplan", text: prefix + liveNote.text, route: "auto" }, stLine);
    });
    var delBtn = el("button", "btn pg-btn-danger", "Delete"); delBtn.type = "button"; delBtn.disabled = !pgState.canAct;
    delBtn.addEventListener("click", function(){
      apiReq("DELETE", "/api/flow-notes/" + encodeURIComponent(liveNote.id)).then(function(r){
        if (r.ok) { pgState.selectedId = null; fetchNotes(); }
      });
    });
    actRow.appendChild(saveBtn); actRow.appendChild(resBtn); actRow.appendChild(sendAiBtn); actRow.appendChild(delBtn);
    body.appendChild(actRow);
    body.appendChild(stLine);

    body.appendChild(el("div", "pg-rail-label", "Teammate Replies (" + (liveNote.replies ? liveNote.replies.length : 0) + ")"));
    var repBox = el("div", "pg-note-replies");
    var reps = Array.isArray(liveNote.replies) ? liveNote.replies : [];
    if (!reps.length) {
      repBox.appendChild(el("div", "pg-job-sub", "No replies yet. Add a reply below for teammates."));
    } else {
      reps.forEach(function(rp){
        var rRow = el("div", "pg-note-reply");
        var meta = el("div", "pg-note-reply-meta");
        meta.appendChild(el("span", "", rp.author || "User"));
        meta.appendChild(el("span", "", relTime(rp.createdUtc)));
        rRow.appendChild(meta);
        rRow.appendChild(el("div", "pg-note-reply-txt", rp.text || ""));
        repBox.appendChild(rRow);
      });
    }
    body.appendChild(repBox);

    var rBar = el("div", "pg-note-reply-bar");
    var rIn = el("input"); rIn.type = "text"; rIn.placeholder = "Reply to " + (liveNote.author || "teammate") + "...";
    rIn.disabled = !pgState.canAct;
    var rBtn = el("button", "pg-cmd-send", "Reply"); rBtn.type = "button"; rBtn.disabled = !pgState.canAct;
    function sendReply(){
      var txt = String(rIn.value || "").trim();
      if (!txt) { return; }
      rBtn.disabled = true;
      apiReq("POST", "/api/flow-notes/" + encodeURIComponent(liveNote.id) + "/reply", { text: txt }).then(function(r){
        rBtn.disabled = false;
        if (r.ok) { rIn.value = ""; fetchNotes(); }
        else { stLine.className = "pg-ins-status err"; stLine.textContent = r.data.error || "Reply failed."; }
      }).catch(function(){ rBtn.disabled = false; });
    }
    rBtn.addEventListener("click", sendReply);
    rIn.addEventListener("keydown", function(ev){ if (ev.key === "Enter") { ev.preventDefault(); sendReply(); } });
    rBar.appendChild(rIn); rBar.appendChild(rBtn);
    body.appendChild(rBar);
  }

  function renderRailNotes(sysId, selectedId, onSelectNote){
    var host = document.getElementById("pg-area-notes-list");
    var cntEl = document.getElementById("pg-area-notes-count");
    if (!host) { return; }
    var list = filteredNotes(sysId, nState.showResolved);
    if (cntEl) { cntEl.textContent = String(list.length); }
    host.textContent = "";
    if (!list.length) {
      host.appendChild(el("div", "pg-job-sub", "No team notes on " + areaLabel(sysId) + ". Click + Note."));
      return;
    }
    list.slice(0, 18).forEach(function(n){
      var row = el("button", "pg-note-row kind-" + (n.kind || "note") + (n.resolved ? " resolved" : ""));
      row.type = "button";
      row.setAttribute("aria-current", selectedId === ("note:" + n.id) ? "true" : "false");
      var top = el("div", "pg-note-row-top");
      top.appendChild(el("span", "", (n.author || "User") + (n.forUser ? (" \u2192 @" + n.forUser) : "")));
      var rc = Array.isArray(n.replies) ? n.replies.length : 0;
      top.appendChild(el("span", "", (rc ? (rc + "r \u00b7 ") : "") + relTime(n.updatedUtc || n.createdUtc)));
      row.appendChild(top);
      row.appendChild(el("div", "pg-note-row-txt", n.text || ""));
      row.addEventListener("click", function(){ if (onSelectNote) { onSelectNote("note:" + n.id); } });
      host.appendChild(row);
    });
  }

  function saveDraggedPosition(noteId, x, y){
    if (!noteId || !getToken()) { return; }
    var local = nState.notes.filter(function(n){ return n.id === noteId; })[0];
    if (local) { local.x = Math.round(x); local.y = Math.round(y); }
    apiReq("PATCH", "/api/flow-notes/" + encodeURIComponent(noteId), { x: Math.round(x), y: Math.round(y) }).catch(function(){ });
  }

  function bindComposerUi(){
    var addBtn = document.getElementById("pg-add-note-btn");
    if (addBtn) {
      addBtn.addEventListener("click", function(){
        var ws = document.getElementById("pg-workspace");
        openComposer(ws ? (ws.getAttribute("data-pg-sys") || "all") : "all");
      });
    }
    var railAdd = document.getElementById("pg-rail-add-note");
    if (railAdd) {
      railAdd.addEventListener("click", function(){
        var ws = document.getElementById("pg-workspace");
        openComposer(ws ? (ws.getAttribute("data-pg-sys") || "all") : "all");
      });
    }
    var resChk = document.getElementById("pg-notes-show-resolved");
    if (resChk) {
      resChk.addEventListener("change", function(){
        nState.showResolved = !!resChk.checked;
        if (typeof window.__orchPlaygroundRefresh === "function") { window.__orchPlaygroundRefresh(); }
      });
    }
    var closeBtn = document.getElementById("pg-nc-close"), cancelBtn = document.getElementById("pg-nc-cancel");
    if (closeBtn) { closeBtn.addEventListener("click", closeComposer); }
    if (cancelBtn) { cancelBtn.addEventListener("click", closeComposer); }
    var subBtn = document.getElementById("pg-nc-submit");
    if (subBtn) { subBtn.addEventListener("click", submitComposer); }
    var txt = document.getElementById("pg-nc-text");
    if (txt) {
      txt.addEventListener("keydown", function(ev){
        if ((ev.ctrlKey || ev.metaKey) && ev.key === "Enter") { ev.preventDefault(); submitComposer(); }
        else if (ev.key === "Escape") { closeComposer(); }
      });
    }
    var kindsHost = document.getElementById("pg-nc-kinds");
    if (kindsHost) {
      kindsHost.querySelectorAll("[data-kind]").forEach(function(b){
        b.addEventListener("click", function(){
          nState.composerKind = b.getAttribute("data-kind") || "note";
          kindsHost.querySelectorAll("[data-kind]").forEach(function(x){ x.setAttribute("aria-pressed", x === b ? "true" : "false"); });
        });
      });
    }
  }

  window.__orchFlowNotesSync = fetchNotes;
  window.__orchFlowNotesOpenComposer = openComposer;
  window.__orchFlowNotesGetCounts = function(){ return { openCount: nState.openCount, byArea: nState.byArea }; };
  window.__orchFlowNotesInject = injectGraphNodes;
  window.__orchFlowNotesCard = renderNoteCard;
  window.__orchFlowNotesInspect = renderNoteInspector;
  window.__orchFlowNotesRenderRail = renderRailNotes;
  window.__orchFlowNotesDragEnd = saveDraggedPosition;

  bindComposerUi();
  fetchNotes();
  var tabChat = document.getElementById("tab-chat");
  if (tabChat) { tabChat.addEventListener("click", fetchNotes); }
})();
'@
}
