# OrchTopBarPromptScript.ps1 - Fullscreen simplified AI Prompt Builder controller.
# Auto-triggers detection & live connection sync whenever the task changes, gates Copy/Send
# until fresh connections are synced, and refreshes connections right before Copy or Send.
# Pure DOM (zero innerHTML), zero external URLs. Windows PowerShell 5.1 only.

function Get-OrchTopBarPromptScript {
@'
(function(){
  "use strict";
  var openBtn = document.getElementById("orch-prompt-btn");
  var modal = document.getElementById("orch-prompt-modal");
  if (!openBtn || !modal) { return; }

  function el(tag, cls, txt){
    var n = document.createElement(tag);
    if (cls) { n.className = cls; }
    if (txt !== undefined && txt !== null) { n.textContent = String(txt); }
    return n;
  }
  function q(id){ return document.getElementById(id); }
  function getToken(){
    try { if (window.__ORCH_CTRL__ && window.__ORCH_CTRL__.token) { return String(window.__ORCH_CTRL__.token); } } catch (e) { }
    try { var s = q("orch-control"); var j = s ? JSON.parse(s.textContent || "{}") : null; return (j && j.token) ? String(j.token) : ""; } catch (e) { return ""; }
  }

  var catalog = null;
  var recentImages = [];
  var stagedImages = [];
  var manualOverride = false;
  var userPickedTarget = false;
  var userEditedOutput = false;
  var detectGen = 0;
  var lastSyncedGen = -1;
  var lastSyncedAt = 0;
  var lastConfidence = "";
  var inFlight = false;
  var debounceTimer = null;

  var sysSel = q("opb-sys"), cycSel = q("opb-cyc"), taskEl = q("opb-task");
  var outEl = q("opb-output"), targetSel = q("opb-target"), statusEl = q("opb-status");
  var sendBtn = q("opb-send"), copyBtn = q("opb-copy"), syncPill = q("opb-sync-pill");
  var recentToggle = q("opb-recent-toggle"), recentDrawer = q("opb-recent-drawer");
  var stagedStrip = q("opb-staged-strip"), uploadBtn = q("opb-upload-btn"), fileIn = q("opb-file-in");

  function setStatus(txt, cls){
    if (!statusEl) { return; }
    statusEl.textContent = txt || "";
    statusEl.className = "opb-status" + (cls ? (" " + cls) : "");
  }

  function setActionReady(ready, syncText, busy){
    var hasTask = !!(taskEl && taskEl.value.trim().length > 0);
    var hasPrompt = !!(outEl && outEl.value.trim().length > 0);
    var canUse = ready && hasTask && hasPrompt && !inFlight;
    if (copyBtn) { copyBtn.disabled = !canUse; }
    if (sendBtn) { sendBtn.disabled = !canUse; }
    if (syncPill) {
      syncPill.textContent = syncText || (canUse ? "Synced" : (hasTask ? "Detecting..." : "Type task"));
      syncPill.className = "opb-sync" + (busy ? " busy" : (canUse ? " ok" : ""));
    }
  }

  function populateCycles(sysId, keepCycleId){
    if (!cycSel || !catalog) { return; }
    cycSel.textContent = "";
    var oA = el("option", "", "Auto cycle"); oA.value = "";
    cycSel.appendChild(oA);
    (catalog.cycles || []).forEach(function(c){
      if (sysId && sysId !== "auto" && c.systemId !== sysId) { return; }
      var o = el("option", "", c.name); o.value = c.id;
      if (keepCycleId && keepCycleId === c.id) { o.selected = true; }
      cycSel.appendChild(o);
    });
  }

  function populateSelectors(){
    if (!catalog) { return; }
    if (sysSel && !sysSel.options.length) {
      var oA = el("option", "", "Auto-detect system"); oA.value = "auto";
      sysSel.appendChild(oA);
      (catalog.systems || []).forEach(function(s){
        var o = el("option", "", s.label); o.value = s.id;
        sysSel.appendChild(o);
      });
    }
    populateCycles(sysSel ? sysSel.value : "auto", "");
    if (targetSel && !targetSel.options.length) {
      (catalog.targets || []).forEach(function(t){
        var o = el("option", "", t.label); o.value = t.id;
        targetSel.appendChild(o);
      });
    }
  }

  function updateSendLabel(){
    if (!sendBtn || !targetSel) { return; }
    if (targetSel.value === "clipboard") { sendBtn.textContent = "Copy Prompt"; return; }
    var opt = targetSel.options[targetSel.selectedIndex];
    sendBtn.textContent = "Send -> " + (opt ? opt.textContent : "AI");
  }

  function applyResult(res, preserveUserEdits){
    lastConfidence = res.confidence || "high";
    var isLow = lastConfidence === "low";
    var sysPill = q("opb-sys-pill"), recPill = q("opb-rec-pill"), connPill = q("opb-conn-pill");
    var secList = Array.isArray(res.secondarySystems) ? res.secondarySystems : [];
    if (sysPill) {
      if (isLow) {
        sysPill.textContent = "\u26a0 Low confidence \u2014 pick a Game System";
        sysPill.className = "opb-pill low";
      } else {
        var cross = secList.length ? (" + " + secList[0].systemLabel) : "";
        sysPill.textContent = res.systemLabel + (res.cycleName ? (" \u00b7 " + res.cycleName) : "") + cross;
        sysPill.className = "opb-pill sys";
      }
    }
    if (sysSel) { sysSel.classList.toggle("opb-need-pick", isLow); }
    var recT = (res.targets || []).filter(function(t){ return t.id === res.recommendedTargetId; })[0];
    if (recPill) {
      recPill.textContent = isLow ? "Target: Select system first" : ("Recommended: " + (recT ? recT.label : res.recommendedTargetId));
      recPill.title = res.recommendedReason || "";
    }
    var liveConflicts = (res.conflicts || []).filter(function(c){ return c.severity === "critical"; }).length;
    if (connPill) {
      if (isLow) {
        connPill.textContent = "Clarify task or choose system";
        connPill.className = "opb-pill low";
      } else {
        connPill.textContent = (res.files || []).length + " files \u00b7 " + (res.conflicts || []).length + " conflicts" + (liveConflicts ? (" (" + liveConflicts + " live!)") : "") + (secList.length ? " \u00b7 cross-sys" : "");
        connPill.className = "opb-pill " + (liveConflicts ? "warn" : "ok");
      }
    }

    if (!manualOverride && sysSel && cycSel) {
      sysSel.value = isLow ? "auto" : (res.systemId || "auto");
      populateCycles(sysSel.value, isLow ? "" : (res.cycleId || ""));
    }
    if (targetSel && !userPickedTarget && res.recommendedTargetId) {
      targetSel.value = res.recommendedTargetId;
      updateSendLabel();
    }
    if (outEl && !preserveUserEdits) { outEl.value = res.promptMarkdown || ""; }
    var tokEl = q("opb-tok-info");
    if (tokEl) {
      var curLen = (outEl ? outEl.value.length : 0);
      tokEl.textContent = "~" + Math.max(1, Math.ceil(curLen / 4)) + " tokens \u00b7 " + curLen + " chars";
    }
  }

  function renderStagedStrip(){
    if (!stagedStrip) { return; }
    stagedStrip.textContent = "";
    stagedImages.forEach(function(im, idx){
      var chip = el("div", "opb-staged-chip");
      var th = el("img"); th.src = im.url; th.alt = im.name; th.loading = "lazy";
      chip.appendChild(th);
      chip.appendChild(el("span", "opb-staged-name", im.name));
      if (im.markCount > 0) { chip.appendChild(el("span", "opb-staged-marks", im.markCount + " mark" + (im.markCount === 1 ? "" : "s"))); }
      var dbg = el("button", "opb-dbg-btn", im.markCount > 0 ? "Re-Debug" : "Debug");
      dbg.type = "button";
      dbg.title = "Open full-screen Circle / Bug / Pin annotator on this picture";
      dbg.addEventListener("click", function(){ openDebugOnStaged(idx); });
      chip.appendChild(dbg);
      var rm = el("button", "opb-rm-btn", "\u00d7"); rm.type = "button"; rm.title = "Remove picture";
      rm.addEventListener("click", function(){
        stagedImages.splice(idx, 1);
        renderStagedStrip();
        renderRecentDrawer();
        if (taskEl && taskEl.value.trim()) { runDetectNow(false); }
      });
      chip.appendChild(rm);
      stagedStrip.appendChild(chip);
    });
  }

  function renderRecentDrawer(){
    if (!recentDrawer) { return; }
    recentDrawer.textContent = "";
    if (!recentImages.length) { recentDrawer.appendChild(el("div", "opb-status", "No recent captures found yet.")); return; }
    recentImages.forEach(function(im){
      var isStaged = stagedImages.some(function(s){ return s.key === im.key; });
      var card = el("button", "opb-rec-card" + (isStaged ? " staged" : ""));
      card.type = "button";
      card.title = im.name + " (" + im.source + ") — click to " + (isStaged ? "unstage" : "stage");
      var th = el("img"); th.src = im.url; th.alt = im.name; th.loading = "lazy";
      card.appendChild(th);
      card.appendChild(el("div", "opb-rec-name", im.name));
      card.appendChild(el("div", "opb-rec-src", isStaged ? "Staged \u2713" : im.source));
      card.addEventListener("click", function(){
        var at = -1;
        for (var i = 0; i < stagedImages.length; i++) { if (stagedImages[i].key === im.key) { at = i; break; } }
        if (at >= 0) { stagedImages.splice(at, 1); }
        else { stagedImages.push({ key: im.key, name: im.name, url: im.url, diskPath: im.diskPath, notes: [], markCount: 0 }); }
        renderStagedStrip();
        renderRecentDrawer();
        if (taskEl && taskEl.value.trim()) { runDetectNow(false); }
      });
      recentDrawer.appendChild(card);
    });
  }

  function loadRecentImages(){
    fetch("/api/prompt-context/recent-images?limit=20", { headers: { "X-Orch-Token": getToken() } })
      .then(function(r){ return r.ok ? r.json() : null; })
      .then(function(j){
        if (j && j.ok && Array.isArray(j.images)) { recentImages = j.images; renderRecentDrawer(); }
      }).catch(function(){ });
  }

  function openDebugOnStaged(idx){
    var im = stagedImages[idx];
    if (!im || typeof window.__orchPlaygroundAnnotate !== "function") {
      setStatus("Debug annotator is unavailable.", "err");
      return;
    }
    var sysLbl = (q("opb-sys-pill") && q("opb-sys-pill").textContent) || "Prompt";
    window.__orchPlaygroundAnnotate({
      name: im.name,
      url: im.url,
      onApply: function(res){
        if (!res) { return; }
        stagedImages[idx] = {
          key: res.id || im.key,
          name: res.name || im.name,
          url: res.url || im.url,
          diskPath: res.diskPath || im.diskPath,
          notes: res.notes || [],
          markCount: Number(res.markCount || 0)
        };
        renderStagedStrip();
        setStatus("Applied " + (res.markCount || 0) + " debug mark(s) to staged picture!", "ok");
        if (taskEl && taskEl.value.trim()) { runDetectNow(false); }
      }
    }, sysLbl);
  }

  function uploadRawFile(file){
    if (!file) { return; }
    var reader = new FileReader();
    reader.onload = function(){
      var dataUrl = String(reader.result || "");
      var parts = dataUrl.split(",");
      var b64 = parts[1] || "";
      var mime = file.type || "image/png";
      setStatus("Staging picture...", "");
      fetch("/api/chat-media", {
        method: "POST",
        headers: { "Content-Type": "application/json", "X-Orch-Token": getToken() },
        body: JSON.stringify({ name: file.name || "pasted-capture.png", mime: mime, data: b64 })
      }).then(function(r){ return r.json().then(function(j){ return { ok: r.ok && j && j.ok, data: j }; }); })
        .then(function(up){
          if (!up.ok || !up.data.media) { setStatus("Picture upload failed.", "err"); return; }
          var m = up.data.media;
          stagedImages.push({
            key: m.id,
            name: m.alt || file.name || "capture.png",
            url: m.url || ("/media/" + m.id),
            diskPath: "artifacts/orch/media/chat/blobs/" + m.id + "." + (m.ext || "png"),
            notes: [], markCount: 0
          });
          renderStagedStrip();
          loadRecentImages();
          setStatus("Picture staged — click Debug to mark areas.", "ok");
          if (taskEl && taskEl.value.trim()) { runDetectNow(false); }
        }).catch(function(){ setStatus("Picture upload error.", "err"); });
    };
    reader.readAsDataURL(file);
  }

  function runDetectNow(preserveUserEdits){
    var myGen = ++detectGen;
    var taskText = taskEl ? taskEl.value.trim() : "";
    if (!taskText) {
      inFlight = false;
      if (outEl && !preserveUserEdits) { outEl.value = ""; }
      setActionReady(false, "Type task", false);
      return Promise.resolve(null);
    }
    inFlight = true;
    setActionReady(false, "Detecting live connections...", true);
    var body = {
      systemId: manualOverride && sysSel ? sysSel.value : "auto",
      cycleId: manualOverride && cycSel ? cycSel.value : "",
      task: taskText,
      forceRefresh: true,
      stagedImages: stagedImages.map(function(s){ return { path: s.diskPath, label: s.name, notes: s.notes || [] }; })
    };
    return fetch("/api/prompt-context/build", {
      method: "POST",
      headers: { "Content-Type": "application/json", "X-Orch-Token": getToken() },
      body: JSON.stringify(body)
    }).then(function(r){ return r.ok ? r.json() : null; })
      .then(function(res){
        if (myGen !== detectGen) { return null; }
        inFlight = false;
        if (!res || !res.ok) {
          setActionReady(false, "Detect failed", false);
          setStatus("Could not reach Hub to detect live connections.", "err");
          return null;
        }
        lastSyncedGen = myGen;
        lastSyncedAt = Date.now();
        applyResult(res, preserveUserEdits);
        if (res.confidence === "low") {
          setActionReady(false, "Low confidence \u2014 pick a system above", false);
          setStatus(res.lowConfidenceReason || "Pick a Game System above to unlock Copy / Send.", "err");
        } else {
          setActionReady(true, "Live connections synced \u00b7 " + (res.detectedUtc || "now"), false);
          if (statusEl && statusEl.className.indexOf("err") >= 0) { setStatus("", ""); }
        }
        return res;
      }).catch(function(){
        if (myGen === detectGen) { inFlight = false; setActionReady(false, "Offline", false); }
        return null;
      });
  }

  function ensureFreshBeforeAction(){
    if (lastConfidence === "low") {
      setStatus("Pick a Game System above (or add system detail) before Copy / Send.", "err");
      return Promise.resolve(false);
    }
    var stale = (lastSyncedGen !== detectGen) || ((Date.now() - lastSyncedAt) > 5000);
    if (!stale && !inFlight && outEl && outEl.value.trim()) { return Promise.resolve(true); }
    setStatus("Refreshing live connections before action...", "");
    return runDetectNow(userEditedOutput).then(function(res){ return !!(res && res.ok && res.confidence !== "low"); });
  }

  function copyTextNow(txt){
    if (navigator.clipboard && navigator.clipboard.writeText) {
      return navigator.clipboard.writeText(txt).then(function(){
        setStatus("Copied fresh prompt to clipboard!", "ok");
      }).catch(function(){ fallbackCopy(txt); });
    }
    fallbackCopy(txt);
    return Promise.resolve();
  }
  function fallbackCopy(txt){
    try {
      outEl.focus(); outEl.select(); document.execCommand("copy");
      setStatus("Copied fresh prompt to clipboard!", "ok");
    } catch (e) { setStatus("Copy blocked; press Ctrl+A then Ctrl+C.", "err"); }
  }

  function handleCopy(){
    window.clearTimeout(debounceTimer);
    ensureFreshBeforeAction().then(function(ok){
      if (!ok || !outEl || !outEl.value.trim()) { return; }
      copyTextNow(outEl.value);
    });
  }

  function handleSend(){
    window.clearTimeout(debounceTimer);
    ensureFreshBeforeAction().then(function(ok){
      if (!ok || !outEl || !outEl.value.trim()) { return; }
      var targetId = targetSel ? targetSel.value : "clipboard";
      if (targetId === "clipboard") { copyTextNow(outEl.value); return; }
      var tok = getToken();
      if (!tok) { setStatus("Read-only mode — use Copy Prompt.", "err"); return; }
      sendBtn.disabled = true; copyBtn.disabled = true;
      setStatus("Sending to " + targetId + "...", "");
      fetch("/api/prompt-context/send", {
        method: "POST",
        headers: { "Content-Type": "application/json", "X-Orch-Token": tok },
        body: JSON.stringify({ targetId: targetId, prompt: outEl.value.trim() })
      }).then(function(r){ return r.json().then(function(j){ return { ok: r.ok && j && j.ok !== false, data: j }; }); })
        .then(function(res){
          setActionReady(true, "Sent", false);
          if (res.ok) { setStatus(res.data.message || "Sent cleanly!", "ok"); }
          else { setStatus((res.data && res.data.error) || "Send failed.", "err"); }
        }).catch(function(){ setActionReady(true, "Error", false); setStatus("Send request failed.", "err"); });
    });
  }

  function scheduleAutoDetect(){
    userEditedOutput = false;
    setActionReady(false, "Detecting...", true);
    window.clearTimeout(debounceTimer);
    debounceTimer = window.setTimeout(function(){ runDetectNow(false); }, 260);
  }

  function openModal(){
    modal.hidden = false;
    setStatus("", "");
    manualOverride = false;
    userPickedTarget = false;
    userEditedOutput = false;
    renderStagedStrip();
    loadRecentImages();
    if (!catalog) {
      fetch("/api/prompt-context/catalog", { headers: { "X-Orch-Token": getToken() } })
        .then(function(r){ return r.ok ? r.json() : null; })
        .then(function(j){
          if (j && j.ok) { catalog = j; populateSelectors(); }
          if (taskEl && taskEl.value.trim()) { runDetectNow(false); } else { setActionReady(false, "Type task", false); }
        }).catch(function(){ setActionReady(false, "Type task", false); });
    } else {
      if (sysSel) { sysSel.value = "auto"; populateCycles("auto", ""); }
      if (taskEl && taskEl.value.trim()) { runDetectNow(false); } else { setActionReady(false, "Type task", false); }
    }
    if (taskEl) { window.setTimeout(function(){ taskEl.focus(); }, 30); }
  }

  function closeModal(){ modal.hidden = true; }

  openBtn.addEventListener("click", openModal);
  if (q("opb-close")) { q("opb-close").addEventListener("click", closeModal); }
  modal.addEventListener("click", function(ev){ if (ev.target === modal) { closeModal(); } });
  if (taskEl) { taskEl.addEventListener("input", scheduleAutoDetect); }
  if (sysSel) {
    sysSel.addEventListener("change", function(){
      manualOverride = (sysSel.value !== "auto");
      userPickedTarget = false; userEditedOutput = false;
      populateCycles(sysSel.value, "");
      if (taskEl && taskEl.value.trim()) { runDetectNow(false); }
    });
  }
  if (cycSel) {
    cycSel.addEventListener("change", function(){
      manualOverride = !!(cycSel.value || (sysSel && sysSel.value !== "auto"));
      userPickedTarget = false; userEditedOutput = false;
      if (taskEl && taskEl.value.trim()) { runDetectNow(false); }
    });
  }
  if (targetSel) { targetSel.addEventListener("change", function(){ userPickedTarget = true; updateSendLabel(); }); }
  if (copyBtn) { copyBtn.addEventListener("click", handleCopy); }
  if (sendBtn) { sendBtn.addEventListener("click", handleSend); }
  if (recentToggle && recentDrawer) {
    recentToggle.addEventListener("click", function(){
      var open = recentDrawer.hidden;
      recentDrawer.hidden = !open;
      recentToggle.setAttribute("aria-expanded", open ? "true" : "false");
      if (open) { loadRecentImages(); }
    });
  }
  if (uploadBtn && fileIn) {
    uploadBtn.addEventListener("click", function(){ fileIn.value = ""; fileIn.click(); });
    fileIn.addEventListener("change", function(){ if (fileIn.files && fileIn.files[0]) { uploadRawFile(fileIn.files[0]); } });
  }
  modal.addEventListener("paste", function(ev){
    if (modal.hidden || !ev.clipboardData || !ev.clipboardData.items) { return; }
    for (var i = 0; i < ev.clipboardData.items.length; i++) {
      var it = ev.clipboardData.items[i];
      if (it && it.type && it.type.indexOf("image/") === 0) {
        ev.preventDefault();
        uploadRawFile(it.getAsFile());
        return;
      }
    }
  });
  if (outEl) {
    outEl.addEventListener("input", function(){
      userEditedOutput = true;
      var tokEl = q("opb-tok-info");
      if (tokEl) { tokEl.textContent = "~" + Math.max(1, Math.ceil(outEl.value.length / 4)) + " tokens \u00b7 " + outEl.value.length + " chars"; }
    });
  }
  document.addEventListener("keydown", function(ev){
    if (ev.altKey && (ev.key === "p" || ev.key === "P")) { ev.preventDefault(); if (modal.hidden) { openModal(); } else { closeModal(); } }
    else if (ev.key === "Escape" && !modal.hidden) { closeModal(); }
  });
  window.__orchOpenPromptBuilder = openModal;
})();
'@
}
