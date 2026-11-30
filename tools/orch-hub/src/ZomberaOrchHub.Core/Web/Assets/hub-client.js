(function(){
  "use strict";
  var user = window.__ORCH_USER__ || null;
  var ctrl = window.__ORCH_CTRL__ || null;
  if (!user || !ctrl || !ctrl.token) { return; }

  function el(tag, cls, txt){
    var n = document.createElement(tag);
    if (cls) { n.className = cls; }
    if (txt !== undefined && txt !== null) { n.textContent = String(txt); }
    return n;
  }

  /* Inject compact styling for LAN presence pill & team toasts */
  var css = [
    ".hub-pres-wrap{position:relative;display:inline-flex;align-items:center}",
    ".hub-pres-btn{display:inline-flex;align-items:center;gap:6px;padding:4px 10px;border-radius:999px;border:1px solid rgba(52,211,153,.4);background:rgba(52,211,153,.1);color:#34d399;font:inherit;font-size:11.5px;font-weight:700;cursor:pointer;white-space:nowrap}",
    ".hub-pres-btn:hover{border-color:#a78bfa;color:#eef1f8}",
    ".hub-pres-dot{width:7px;height:7px;border-radius:50%;background:#34d399;box-shadow:0 0 8px #34d399}",
    ".hub-pres-pop{position:absolute;right:0;top:calc(100% + 8px);width:310px;z-index:110;background:#131620;color:#eef1f8;border:1px solid #2a3040;border-radius:12px;box-shadow:0 20px 50px rgba(0,0,0,.6);padding:12px;display:flex;flex-direction:column;gap:10px}",
    ".hub-pres-pop[hidden]{display:none!important}",
    ".hub-pres-head{display:flex;align-items:center;justify-content:space-between;font-size:11px;font-weight:700;text-transform:uppercase;letter-spacing:.07em;color:#949db2}",
    ".hub-pres-list{display:flex;flex-direction:column;gap:6px;max-height:180px;overflow:auto}",
    ".hub-pres-row{display:flex;align-items:center;justify-content:space-between;gap:8px;padding:6px 8px;border-radius:8px;background:#171b26;border:1px solid #2a3040;font-size:12px}",
    ".hub-pres-tag{font-size:10px;padding:1px 6px;border-radius:999px;background:rgba(167,139,250,.18);color:#c4b5fd;font-weight:700}",
    ".hub-pres-url{font-family:Consolas,monospace;font-size:11.5px;padding:6px 8px;border-radius:7px;background:#0c0e14;border:1px solid #2a3040;color:#c4b5fd;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}",
    ".hub-pres-actions{display:flex;gap:6px;flex-wrap:wrap}",
    ".hub-pres-actions button{flex:1;padding:6px 9px;border-radius:7px;border:1px solid #2a3040;background:#1a1f2e;color:#eef1f8;font:inherit;font-size:11.5px;font-weight:600;cursor:pointer}",
    ".hub-pres-actions button:hover{border-color:#a78bfa}",
    ".hub-toast-host{position:fixed;right:16px;bottom:16px;z-index:130;display:flex;flex-direction:column;gap:8px;pointer-events:none}",
    ".hub-toast{pointer-events:auto;max-width:340px;padding:9px 13px;border-radius:10px;background:#171b26;color:#eef1f8;border:1px solid rgba(167,139,250,.55);box-shadow:0 12px 32px rgba(0,0,0,.55);font-size:12px;line-height:1.4}",
    ".hub-godot-btn{display:inline-flex;align-items:center;gap:6px;padding:4px 10px;margin-right:6px;border-radius:999px;border:1px solid rgba(217,43,58,.5);background:rgba(217,43,58,.14);color:#f7f5ee;font:inherit;font-size:11.5px;font-weight:700;cursor:pointer;white-space:nowrap}",
    ".hub-godot-btn:hover{border-color:#f14d54;background:rgba(217,43,58,.28)}",
    ".hub-godot-btn.is-live{border-color:rgba(57,168,105,.55);background:rgba(57,168,105,.14);color:#6ce09c}",
    ".hub-godot-dot{width:7px;height:7px;border-radius:50%;background:#d92b3a}",
    ".hub-godot-btn.is-live .hub-godot-dot{background:#39a869;box-shadow:0 0 8px #39a869}"
  ].join("");
  var st = document.createElement("style");
  st.textContent = css;
  document.head.appendChild(st);

  var toastHost = el("div", "hub-toast-host");
  document.body.appendChild(toastHost);
  function showToast(msg){
    if (!msg) { return; }
    var t = el("div", "hub-toast", msg);
    toastHost.appendChild(t);
    window.setTimeout(function(){ if (t.parentNode) { t.parentNode.removeChild(t); } }, 4500);
  }

  /* Mount Presence Pill into Top Bar Row 1 (.nav-right or .top-head) */
  var wrap = el("div", "hub-pres-wrap");
  var pill = el("button", "hub-pres-btn");
  pill.type = "button";
  pill.setAttribute("aria-expanded", "false");
  pill.appendChild(el("span", "hub-pres-dot"));
  var pillLbl = el("span", "", "1 online \u00b7 " + user.displayName);
  pill.appendChild(pillLbl);
  var pop = el("div", "hub-pres-pop");
  pop.hidden = true;

  var hd = el("div", "hub-pres-head");
  hd.appendChild(el("span", "", "LAN Hub Teammates"));
  var cntEl = el("span", "", "1");
  hd.appendChild(cntEl);
  pop.appendChild(hd);

  var listEl = el("div", "hub-pres-list");
  pop.appendChild(listEl);

  if (user.lanUrl) {
    pop.appendChild(el("div", "hub-pres-url", user.lanUrl));
  }
  var actRow = el("div", "hub-pres-actions");
  if (user.lanUrl) {
    var cpBtn = el("button", "", "Copy LAN URL");
    cpBtn.type = "button";
    cpBtn.addEventListener("click", function(){
      if (navigator.clipboard && navigator.clipboard.writeText) {
        navigator.clipboard.writeText(user.lanUrl).then(function(){ showToast("Copied " + user.lanUrl); });
      } else { showToast("LAN URL: " + user.lanUrl); }
    });
    actRow.appendChild(cpBtn);
  }
  if (user.httpsUrl) {
    var certBtn = el("button", "", "HTTPS Cert");
    certBtn.type = "button";
    certBtn.addEventListener("click", function(){ window.location.href = "/hub/cert.cer"; });
    actRow.appendChild(certBtn);
  }
  if (!user.isHost) {
    var outBtn = el("button", "", "Sign Out");
    outBtn.type = "button";
    outBtn.addEventListener("click", function(){
      fetch("/auth/logout", { method: "POST" }).finally(function(){ window.location.replace("/login"); });
    });
    actRow.appendChild(outBtn);
  }
  if (actRow.childNodes.length) { pop.appendChild(actRow); }
  wrap.appendChild(pill);
  wrap.appendChild(pop);

  pill.addEventListener("click", function(ev){
    ev.stopPropagation();
    pop.hidden = !pop.hidden;
    pill.setAttribute("aria-expanded", pop.hidden ? "false" : "true");
  });
  document.addEventListener("click", function(ev){
    if (!pop.hidden && !wrap.contains(ev.target)) {
      pop.hidden = true;
      pill.setAttribute("aria-expanded", "false");
    }
  });

  /* Godot 4 desktop launcher button + live FPS/running pill */
  var godotBtn = el("button", "hub-godot-btn");
  godotBtn.type = "button";
  godotBtn.title = "Launch Godot 4.7.2 desktop client (bridge :8794)";
  godotBtn.appendChild(el("span", "hub-godot-dot"));
  var godotLbl = el("span", "", "Launch Godot 4");
  godotBtn.appendChild(godotLbl);

  function renderGodotStatus(d){
    var live = Boolean(d && d.running);
    godotBtn.classList.toggle("is-live", live);
    if (live) {
      var st = d.state || {};
      var fps = typeof st.fps === "number" ? (st.fps.toFixed(1) + " FPS") : "LIVE";
      godotLbl.textContent = "Godot 4 \u00b7 " + fps;
      godotBtn.title = "Godot 4 running on :8794" + (st.clock ? (" \u00b7 Day " + (st.day || 1) + " " + st.clock) : "") + (st.drawCalls ? (" \u00b7 " + st.drawCalls + " DC") : "");
    } else {
      godotLbl.textContent = "Launch Godot 4";
      godotBtn.title = d && d.launcherAvailable === false ? "Run-GodotSpike.cmd not found" : "Launch Godot 4.7.2 desktop client (:8794)";
    }
  }

  function pollGodotStatus(){
    if (document.visibilityState === "hidden") { return; }
    fetch("/api/godot/status", { cache: "no-store" })
      .then(function(r){ return r.ok ? r.json() : null; })
      .then(function(j){ if (j && j.ok) { renderGodotStatus(j); } })
      .catch(function(){ });
  }

  godotBtn.addEventListener("click", function(){
    godotBtn.disabled = true;
    fetch("/api/godot/launch", {
      method: "POST",
      headers: { "Content-Type": "application/json", "X-Orch-Token": ctrl.token }
    }).then(function(r){ return r.json(); })
      .then(function(j){
        if (j && j.alreadyRunning) { showToast("Godot 4 is already running (:8794)"); }
        else if (j && j.launched) { showToast("Launching Godot 4 desktop client..."); }
        else { showToast((j && j.error) ? ("Godot 4: " + j.error) : "Could not launch Godot 4"); }
        window.setTimeout(pollGodotStatus, 1500);
      })
      .catch(function(){ showToast("Failed to reach /api/godot/launch"); })
      .finally(function(){ godotBtn.disabled = false; });
  });

  function mountPill(){
    var host = document.querySelector(".top-right") || document.querySelector(".nav-right") || document.querySelector(".top-head");
    if (host && !godotBtn.parentNode) { host.insertBefore(godotBtn, host.firstChild); }
    if (host && !wrap.parentNode) { host.insertBefore(wrap, godotBtn.nextSibling); }
  }
  mountPill();
  window.setTimeout(mountPill, 300);
  pollGodotStatus();
  window.setInterval(pollGodotStatus, 5000);

  function renderPresence(users){
    var arr = Array.isArray(users) ? users : [];
    var n = Math.max(1, arr.length);
    pillLbl.textContent = n + " online \u00b7 " + user.displayName;
    cntEl.textContent = String(n);
    listEl.textContent = "";
    arr.forEach(function(u){
      var row = el("div", "hub-pres-row");
      row.appendChild(el("span", "", u.displayName + (u.activeSystem && u.activeSystem !== "all" ? (" (" + u.activeSystem + ")") : "")));
      row.appendChild(el("span", "hub-pres-tag", u.isHost ? "Host" : "LAN"));
      listEl.appendChild(row);
    });
  }

  function currentTab(){ return (window.location.hash || "#chat").replace(/^#/, "") || "chat"; }
  function currentSystem(){
    var sel = document.getElementById("pg-system-select");
    return sel ? (sel.value || "all") : "all";
  }

  function sendHeartbeat(){
    if (document.visibilityState === "hidden") { return; }
    fetch("/api/presence", {
      method: "POST",
      headers: { "Content-Type": "application/json", "X-Orch-Token": ctrl.token },
      body: JSON.stringify({ tab: currentTab(), system: currentSystem() })
    }).then(function(r){ return r.ok ? r.json() : null; })
      .then(function(j){ if (j && j.users) { renderPresence(j.users); } })
      .catch(function(){ });
  }
  sendHeartbeat();
  window.setInterval(sendHeartbeat, 20000);
  window.addEventListener("hashchange", sendHeartbeat);

  /* Real-time Server-Sent Events stream */
  var es = null;
  var refreshTimer = null;
  function scheduleSoftRefresh(){
    if (refreshTimer) { return; }
    refreshTimer = window.setTimeout(function(){
      refreshTimer = null;
      var refBtn = document.getElementById("refresh-now");
      if (window.__orchHubTriggerLive) { window.__orchHubTriggerLive(); }
      else if (window.__orchPlaygroundSync && window.__orchPlaygroundData) { window.__orchPlaygroundSync(window.__orchPlaygroundData); }
      else if (refBtn && document.visibilityState === "visible") { /* passive */ }
    }, 220);
  }

  function connectSse(){
    if (typeof window.EventSource !== "function") { return; }
    try {
      es = new EventSource("/api/events");
      es.addEventListener("presence-updated", function(ev){
        try { var p = JSON.parse(ev.data); if (p && p.data && p.data.users) { renderPresence(p.data.users); } } catch (e) { }
      });
      es.addEventListener("decision-updated", function(ev){
        try {
          var p = JSON.parse(ev.data);
          if (p && p.data && p.data.actor && p.data.actor !== user.displayName) {
            showToast(p.data.actor + " updated decision " + (p.data.id || ""));
          }
        } catch (e) { }
        scheduleSoftRefresh();
      });
      es.addEventListener("toast", function(ev){
        try {
          var p = JSON.parse(ev.data);
          if (p && p.data && p.data.message && p.data.actor !== user.displayName) {
            showToast(p.data.message);
          }
        } catch (e) { }
      });
      es.addEventListener("flow-notes-updated", function(){
        if (typeof window.__orchFlowNotesSync === "function") { window.__orchFlowNotesSync(); }
      });
      es.addEventListener("orch-dev-updated", function(){
        if (typeof window.__orchDevChatSync === "function") { window.__orchDevChatSync(); }
      });
      es.addEventListener("prototype-updated", function(){
        if (typeof window.__orchProtoSync === "function") { window.__orchProtoSync(); }
      });
      es.addEventListener("holds-updated", function(ev){
        try {
          var p = JSON.parse(ev.data);
          if (p && p.data && Array.isArray(p.data.holds) && typeof window.__orchSyncLiveHolds === "function") {
            window.__orchSyncLiveHolds(p.data.holds);
          }
        } catch (e) { }
      });
      ["state-changed", "live-changed", "sessions-changed", "highlights-changed", "thread-updated"].forEach(function(evt){
        es.addEventListener(evt, scheduleSoftRefresh);
      });
      es.onerror = function(){
        if (es && es.readyState === 2) { window.setTimeout(connectSse, 4000); }
      };
    } catch (e) { }
  }
  connectSse();
})();
