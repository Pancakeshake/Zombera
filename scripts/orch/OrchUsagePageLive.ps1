# OrchUsagePageLive.ps1 - the in-page 5 s live refresh (T13r).
# The returned script is appended inside the page's existing IIFE, so it can reuse DATA
# and the render* functions. It only runs in server mode (a token is present).
. (Join-Path $PSScriptRoot 'OrchUsageRunningLive.ps1')

function Get-OrchUsageLiveScript {
    $liveScript = @'
/* T13r live refresh: poll only while visible; redraw only the sections that changed. */
var LIVE_MS = 5000;
var liveSeq = Number(DATA.liveSeq || 0), codexRevision = String(DATA.codexRevision || ""), liveTimer = null, liveBusy = false;
function liveVisible(){ return document.visibilityState === "visible"; }
function liveSnapshot(){
  var v = { scrollY: (window.pageYOffset || document.documentElement.scrollTop || 0), values: [], details: [], scrolls: [], focus: null };
  var nodes = document.querySelectorAll("input,textarea,select");
  for (var i = 0; i < nodes.length; i++) {
    var n = nodes[i];
    v.values.push({ id: n.id || "", idx: i, value: n.value, checked: !!n.checked, sel: (n.selectionStart === undefined ? null : n.selectionStart) });
  }
  nodes = document.querySelectorAll("details");
  for (var j = 0; j < nodes.length; j++) { v.details.push(!!nodes[j].open); }
  nodes = document.querySelectorAll(".table-scroll");
  for (var k = 0; k < nodes.length; k++) { v.scrolls.push({ top: nodes[k].scrollTop, left: nodes[k].scrollLeft }); }
  var a = document.activeElement;
  if (a && (a.id || a.tagName === "TEXTAREA" || a.tagName === "INPUT")) {
    v.focus = { id: a.id || "", tag: a.tagName, start: (a.selectionStart === undefined ? null : a.selectionStart), end: (a.selectionEnd === undefined ? null : a.selectionEnd) };
  }
  return v;
}
function liveRestore(v){
  var nodes = document.querySelectorAll("input,textarea,select");
  for (var i = 0; i < v.values.length; i++) {
    var s = v.values[i], n = null;
    if (s.id) { n = document.getElementById(s.id); }
    if (!n && i < nodes.length) { n = nodes[i]; }
    if (!n) { continue; }
    if (n.type === "checkbox" || n.type === "radio") { n.checked = s.checked; } else { n.value = s.value; }
    if (s.sel !== null && s.sel !== undefined && n.setSelectionRange) { try { n.setSelectionRange(s.sel, s.sel); } catch (e) { } }
  }
  nodes = document.querySelectorAll("details");
  for (var j = 0; j < v.details.length && j < nodes.length; j++) { nodes[j].open = v.details[j]; }
  nodes = document.querySelectorAll(".table-scroll");
  for (var k = 0; k < v.scrolls.length && k < nodes.length; k++) { nodes[k].scrollTop = v.scrolls[k].top; nodes[k].scrollLeft = v.scrolls[k].left; }
  if (v.focus) {
    var f = null;
    if (v.focus.id) { f = document.getElementById(v.focus.id); }
    if (f && f.focus) {
      f.focus();
      if (v.focus.start !== null && f.setSelectionRange) { try { f.setSelectionRange(v.focus.start, v.focus.end); } catch (e) { } }
    }
  }
  if (window.scrollTo) { window.scrollTo(0, v.scrollY); }
}
function liveRedraw(c, deferCodex){
  function runOrMark(tab, fn){ if (typeof markTabOrRender === "function") { markTabOrRender(tab, fn); } else if (fn) { fn(); } }
  if (c.generatedUtc) { acceptCompletedRefresh(c.generatedUtc); }
  var refreshTokens = false;
  var codexRedraw = false;
  if (c.tokens !== undefined) { DATA.tokens = c.tokens; refreshTokens = true; }
  if (c.planUsage !== undefined) { DATA.planUsage = c.planUsage; }
  if (c.codexUsage !== undefined) { DATA.codexUsage = c.codexUsage; refreshTokens = true; }
  if (c.antigravityUsage !== undefined) { DATA.antigravityUsage = c.antigravityUsage; refreshTokens = true; }
  if (c.split !== undefined) { DATA.split = c.split; }
  if (c.activity !== undefined) { DATA.activity = c.activity; }
  if (c.days !== undefined) { DATA.days = c.days; runOrMark("usage", function(){ renderChart("claude", "chart-claude"); if (!deferCodex) { renderChart("codex", "chart-codex"); } renderChart("deepseek", "chart-deepseek"); renderChart("antigravity", "chart-antigravity"); }); }
  if (c.processes !== undefined) { DATA.processes = c.processes; renderRunningAgents(); }
  if (c.sessions !== undefined) { DATA.sessions = c.sessions; runOrMark("agents", renderSessions); }
  if (c.runs !== undefined || c.runStats !== undefined || c.runLabel !== undefined) {
    if (c.runs !== undefined) { DATA.runs = c.runs; }
    if (c.runStats !== undefined) { DATA.runStats = c.runStats; }
    if (c.runLabel !== undefined) { DATA.runLabel = c.runLabel; }
    runOrMark("agents", renderRuns);
  }
  if (c.chats !== undefined) { DATA.chats = c.chats; codexRedraw = true; }
  if (c.codexChats !== undefined) { DATA.codexChats = c.codexChats; codexRedraw = true; }
  if (c.bookings !== undefined) { DATA.bookings = c.bookings; }
  if (c.calls !== undefined) { DATA.calls = c.calls; runOrMark("jobs", renderCalls); }
  if (c.results !== undefined) { DATA.results = c.results; runOrMark("testing", renderResults); }
  if (c.checks !== undefined) { DATA.checks = c.checks; runOrMark("testing", renderChecks); }
  if (c.decisions !== undefined) { DATA.decisions = c.decisions; }
  if (c.holds !== undefined) { DATA.holds = c.holds; updateHoldState(); }
  if (c.dispatch !== undefined) { DATA.dispatch = c.dispatch; updateInbox(c.dispatch ? c.dispatch.inboxNew : 0); }
  ["spend", "agents", "testHealth", "cli", "fleet", "mail", "resources", "prices"].forEach(function (k) { if (c[k] !== undefined) { DATA[k] = c[k]; } });
  if (c.chat !== undefined) {
    DATA.chat = c.chat;
    if (window.__orchChatLive) { window.__orchChatLive(c.chat); }
    codexRedraw = true;
  }
  if (codexRedraw) { runOrMark("agents", renderCodexChats); }
  if (c.planUsage !== undefined || c.antigravityUsage !== undefined) { runOrMark("usage", renderPlanUsage); }
  if (refreshTokens && !deferCodex) { runOrMark("usage", renderUsageTiles); }
  if (window.__orchPlaygroundSync) { window.__orchPlaygroundSync(DATA); }
  markStale();
}
function liveCodexRedraw(c){
  if (!c) { return; }
  var days = [], oldDays = DATA.days || [];
  for (var i = 0; i < oldDays.length; i++) { if (String(oldDays[i].provider || "").toLowerCase() !== "codex") { days.push(oldDays[i]); } }
  DATA.days = days.concat(c.days || []);
  DATA.tokens = DATA.tokens || {};
  if (c.today !== undefined) { DATA.tokens.todayCodex = c.today; }
  if (c.week !== undefined) { DATA.tokens.weekCodex = c.week; }
  if (c.codexUsage !== undefined) { DATA.codexUsage = c.codexUsage; }
  markTabOrRender("usage", function(){ renderChart("codex", "chart-codex"); renderUsageTiles(); renderTokenTotals(); });
}
function livePoll(){
  if (!actionsOn() || !liveVisible() || liveBusy) { return; }
  liveBusy = true;
  fetch("/api/live?since=" + encodeURIComponent(String(liveSeq)) + "&codexSince=" + encodeURIComponent(codexRevision), { headers: { "X-Orch-Token": CTRL.token } })
    .then(function (r) { if (!r.ok) { throw new Error("HTTP " + r.status); } return r.json(); })
    .then(function (j) {
      liveBusy = false;
      if (!j) { return; }
      if (j.seq !== undefined) { liveSeq = Number(j.seq); }
      if (j.codexRevision !== undefined) { codexRevision = String(j.codexRevision); }
      if (Number(j.seq)>0 && j.generatedUtc) { acceptCompletedRefresh(j.generatedUtc); }
      var c = j.changed || {};
      if (Object.keys(c).length || j.codex) { var st = liveSnapshot(); if (Object.keys(c).length) { liveRedraw(c, !!j.codex); } if (j.codex) { liveCodexRedraw(j.codex); } liveRestore(st); }
      else { markStale(); }
    })
    .catch(function () { liveBusy = false; });
}
function liveStop(){ if (liveTimer) { clearInterval(liveTimer); liveTimer = null; } }
function liveStart(){
  if (!actionsOn() || !liveVisible()) { return; }
  liveStop();
  livePoll();
  liveTimer = setInterval(livePoll, LIVE_MS);
}
document.addEventListener("visibilitychange", function () { if (liveVisible()) { liveStart(); } else { liveStop(); } });
liveStart();
'@
    return (Get-OrchUsageRunningLiveScript) + "`n" + $liveScript
}
