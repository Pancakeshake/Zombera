# OrchTopBarBugScript.ps1 - Top-bar "Mark bug in Orchestrator UI" button controller.
# Captures the current live Orchestrator view via:
#   1) Desktop Hub WebView2 native CapturePreviewAsync (window.chrome.webview bridge - instant, zero prompt, captures WebGL & iframes)
#   2) Browser Tab Capture (navigator.mediaDevices.getDisplayMedia with preferCurrentTab)
#   3) Fallback popover with Ctrl+V clipboard paste (Win+Shift+S) or image file picker
# Opens the full-page Image Annotator pre-targeted to orch-dev (Orchestrator Dev / Antigravity).
# Pure DOM (zero innerHTML), zero external URLs. Windows PowerShell 5.1 only.

function Get-OrchTopBarBugScript {
@'
(function(){
  "use strict";
  var btn = document.getElementById("orch-bug-btn");
  if (!btn) { return; }

  var pending = {};
  var popEl = null;
  var fileInput = null;
  var pasteActive = false;
  var capturing = false;

  function el(tag, cls, txt){
    var n = document.createElement(tag);
    if (cls) { n.className = cls; }
    if (txt !== undefined && txt !== null) { n.textContent = String(txt); }
    return n;
  }

  function currentViewMeta(){
    var activeTab = document.querySelector('#orch-nav-shell [role="tab"][aria-selected="true"]');
    var tabId = activeTab ? String(activeTab.getAttribute("data-tab") || "chat") : "chat";
    var crumbEl = document.getElementById("nav-crumb");
    var tabLabel = crumbEl ? String(crumbEl.textContent || "").trim() : tabId;
    var theme = document.documentElement.getAttribute("data-theme") || "dark";
    var sysTitle = "";
    if (tabId === "chat") {
      var ct = document.getElementById("pg-canvas-title");
      if (ct) { sysTitle = String(ct.textContent || "").trim(); }
    }
    var viewLabel = sysTitle ? (tabLabel + " \u2014 " + sysTitle) : tabLabel;
    var safeSlug = tabId.replace(/[^a-z0-9_-]/gi, "-").toLowerCase() || "view";
    return {
      tabId: tabId,
      tabLabel: viewLabel || "Orchestrator",
      hash: String(window.location.hash || ("#" + tabId)),
      theme: theme,
      viewport: window.innerWidth + "x" + window.innerHeight,
      fileName: "orch-ui-" + safeSlug + ".png"
    };
  }

  function openInAnnotator(dataUrl, meta){
    closeFallbackPop();
    if (!dataUrl || typeof window.__orchPlaygroundAnnotate !== "function") { return; }
    var m = meta || currentViewMeta();
    window.__orchPlaygroundAnnotate({
      name: m.fileName,
      url: dataUrl,
      thread: "orch-dev",
      route: "antigravity",
      orchUi: true,
      tabId: m.tabId,
      tabLabel: m.tabLabel,
      hash: m.hash,
      theme: m.theme,
      viewport: m.viewport
    }, "Orchestrator UI \u00b7 " + m.tabLabel);
  }

  function hasWebViewBridge(){
    return !!(window.chrome && window.chrome.webview && typeof window.chrome.webview.postMessage === "function");
  }

  if (hasWebViewBridge() && typeof window.chrome.webview.addEventListener === "function") {
    window.chrome.webview.addEventListener("message", function(ev){
      var msg = ev && ev.data;
      if (typeof msg === "string") {
        try { msg = JSON.parse(msg); } catch (e) { return; }
      }
      if (!msg || msg.type !== "orch-capture-ui-result" || !msg.requestId) { return; }
      var entry = pending[msg.requestId];
      if (!entry) { return; }
      delete pending[msg.requestId];
      window.clearTimeout(entry.timer);
      if (msg.ok && msg.dataUrl) { entry.resolve(msg.dataUrl); }
      else { entry.reject(new Error(msg.error || "WebView capture failed")); }
    });
  }

  function captureViaWebView(){
    if (!hasWebViewBridge()) { return Promise.reject(new Error("no-webview")); }
    return new Promise(function(resolve, reject){
      var reqId = "cap-" + Date.now() + "-" + Math.random().toString(36).slice(2, 8);
      var timer = window.setTimeout(function(){
        delete pending[reqId];
        reject(new Error("webview-timeout"));
      }, 4000);
      pending[reqId] = { resolve: resolve, reject: reject, timer: timer };
      try {
        window.chrome.webview.postMessage({ type: "orch-capture-ui", requestId: reqId });
      } catch (err) {
        delete pending[reqId];
        window.clearTimeout(timer);
        reject(err);
      }
    });
  }

  function captureViaDisplayMedia(){
    if (!navigator.mediaDevices || typeof navigator.mediaDevices.getDisplayMedia !== "function") {
      return Promise.reject(new Error("no-display-media"));
    }
    return navigator.mediaDevices.getDisplayMedia({
      video: { displaySurface: "browser" },
      audio: false,
      preferCurrentTab: true,
      selfBrowserSurface: "include"
    }).then(function(stream){
      return new Promise(function(resolve, reject){
        var video = document.createElement("video");
        video.muted = true;
        video.playsInline = true;
        video.srcObject = stream;
        function stopAll(){
          try { stream.getTracks().forEach(function(t){ t.stop(); }); } catch (e) { }
          try { video.srcObject = null; } catch (e) { }
        }
        video.onloadedmetadata = function(){
          video.play().then(function(){
            window.setTimeout(function(){
              try {
                var vw = video.videoWidth || window.innerWidth || 1280;
                var vh = video.videoHeight || window.innerHeight || 720;
                var c = document.createElement("canvas");
                c.width = vw; c.height = vh;
                c.getContext("2d").drawImage(video, 0, 0, vw, vh);
                var dataUrl = c.toDataURL("image/png");
                stopAll();
                resolve(dataUrl);
              } catch (err) { stopAll(); reject(err); }
            }, 90);
          }).catch(function(err){ stopAll(); reject(err); });
        };
        video.onerror = function(){ stopAll(); reject(new Error("video-capture-error")); };
      });
    });
  }

  function readBlobAsDataUrl(blob, meta){
    if (!blob) { return; }
    var reader = new FileReader();
    reader.onload = function(){
      if (typeof reader.result === "string" && reader.result.indexOf("data:image/") === 0) {
        openInAnnotator(reader.result, meta || currentViewMeta());
      }
    };
    reader.readAsDataURL(blob);
  }

  function closeFallbackPop(){
    pasteActive = false;
    if (popEl) { popEl.hidden = true; }
  }

  function ensureFallbackPop(){
    if (popEl) { return popEl; }
    popEl = el("div", "nav-bug-pop");
    popEl.id = "orch-bug-pop";
    popEl.setAttribute("role", "dialog");
    popEl.setAttribute("aria-label", "Capture Orchestrator UI bug");
    popEl.hidden = true;

    var head = el("div", "nav-bug-pop-head");
    head.appendChild(el("strong", "", "Mark Orchestrator UI Bug"));
    var xBtn = el("button", "nav-bug-pop-close", "\u00d7");
    xBtn.type = "button"; xBtn.setAttribute("aria-label", "Close");
    xBtn.addEventListener("click", closeFallbackPop);
    head.appendChild(xBtn);
    popEl.appendChild(head);

    var hint = el("div", "nav-bug-pop-hint", "Press Win+Shift+S then Ctrl+V to paste a screenshot straight into the full-page Bug Marker, or pick an image file.");
    popEl.appendChild(hint);

    var actions = el("div", "nav-bug-pop-actions");
    var pickBtn = el("button", "pg-ctrl-btn", "Choose Image...");
    pickBtn.type = "button";
    pickBtn.addEventListener("click", function(){ if (fileInput) { fileInput.value = ""; fileInput.click(); } });
    actions.appendChild(pickBtn);

    if (navigator.mediaDevices && typeof navigator.mediaDevices.getDisplayMedia === "function") {
      var capBtn = el("button", "pg-ctrl-btn", "Capture Tab");
      capBtn.type = "button";
      capBtn.addEventListener("click", function(){
        var m = currentViewMeta();
        closeFallbackPop();
        captureViaDisplayMedia().then(function(url){ openInAnnotator(url, m); }).catch(function(){ openFallbackPop(); });
      });
      actions.appendChild(capBtn);
    }
    popEl.appendChild(actions);

    fileInput = document.createElement("input");
    fileInput.type = "file";
    fileInput.accept = "image/*";
    fileInput.hidden = true;
    fileInput.addEventListener("change", function(){
      var f = fileInput.files && fileInput.files[0];
      if (f) { readBlobAsDataUrl(f, currentViewMeta()); }
    });
    popEl.appendChild(fileInput);

    var host = document.getElementById("page-snapshot-age") || document.body;
    host.appendChild(popEl);
    return popEl;
  }

  function openFallbackPop(){
    var p = ensureFallbackPop();
    p.hidden = false;
    pasteActive = true;
  }

  document.addEventListener("paste", function(ev){
    if (!pasteActive || !popEl || popEl.hidden) { return; }
    var items = ev.clipboardData && ev.clipboardData.items;
    if (!items) { return; }
    for (var i = 0; i < items.length; i++) {
      if (items[i].type && items[i].type.indexOf("image/") === 0) {
        ev.preventDefault();
        readBlobAsDataUrl(items[i].getAsFile(), currentViewMeta());
        return;
      }
    }
  });

  document.addEventListener("click", function(ev){
    if (popEl && !popEl.hidden && !popEl.contains(ev.target) && !btn.contains(ev.target)) {
      closeFallbackPop();
    }
  });

  function triggerBugCapture(){
    if (capturing) { return; }
    if (typeof window.__orchPlaygroundIsAnnotating === "function" && window.__orchPlaygroundIsAnnotating()) {
      if (typeof window.__orchPlaygroundCloseAnnotate === "function") { window.__orchPlaygroundCloseAnnotate(); }
      return;
    }
    closeFallbackPop();
    var meta = currentViewMeta();
    capturing = true;
    btn.setAttribute("aria-busy", "true");
    function done(){ capturing = false; btn.removeAttribute("aria-busy"); }

    window.requestAnimationFrame(function(){
      captureViaWebView().then(function(url){
        done();
        openInAnnotator(url, meta);
      }).catch(function(){
        return captureViaDisplayMedia().then(function(url){
          done();
          openInAnnotator(url, meta);
        }).catch(function(){
          done();
          openFallbackPop();
        });
      });
    });
  }

  btn.addEventListener("click", function(ev){
    ev.stopPropagation();
    triggerBugCapture();
  });

  document.addEventListener("keydown", function(ev){
    if (ev.key === "Escape" && popEl && !popEl.hidden) { closeFallbackPop(); return; }
    if (ev.altKey && !ev.ctrlKey && !ev.metaKey && String(ev.key || "").toLowerCase() === "b") {
      var tag = String((ev.target && ev.target.tagName) || "").toUpperCase();
      if (tag === "INPUT" || tag === "TEXTAREA" || tag === "SELECT") { return; }
      ev.preventDefault();
      triggerBugCapture();
    }
  });

  window.__orchTriggerUiBugMarker = triggerBugCapture;
})();
'@
}
