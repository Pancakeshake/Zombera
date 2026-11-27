# OrchTopBarNav.ps1 - Two-row Grand Orchestrator header & 4-menu grouped navigation.
# Row 1: Grand Orchestrator brand mark, 4 inline provider metric cells (DeepSeek, Codex,
# Claude, Antigravity — keeping all existing real icons), compact Systems dropdown popover
# (holding Unity, Unity next, Blender, Ollama with their real icons), freshness clock +
# refresh + theme toggle.
# Row 2: Playground direct tab + Operations / Development / Tools dropdown menus housing all 10 tabs
# with monochrome SVG icons, live count badges, purple active underline + checkmark.
# Pure DOM JS (createElement/textContent only), zero external URLs. Windows PowerShell 5.1 only.

function Get-OrchTopBarTabIconSvg {
    param([string] $TabId)
    $map = @{
        'chat'     = '<polygon points="6,4 19,12 6,20" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linejoin="round"/>'
        'game'     = '<rect x="3" y="7" width="18" height="11" rx="4" fill="none" stroke="currentColor" stroke-width="1.6"/><path d="M7.5 12.5h3M9 11v3" stroke="currentColor" stroke-width="1.6" stroke-linecap="round"/><circle cx="15.5" cy="11.5" r="1" fill="currentColor"/><circle cx="17.5" cy="13.5" r="1" fill="currentColor"/>'
        'running'  = '<polygon points="6,4 19,12 6,20" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linejoin="round"/>'
        'slots'    = '<path d="M12 3 3 8l9 5 9-5-9-5zM3 13l9 5 9-5M3 17l9 5 9-5" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linejoin="round"/>'
        'agents'   = '<circle cx="9" cy="8.5" r="3" fill="none" stroke="currentColor" stroke-width="1.6"/><path d="M3.5 19c0-3 2.5-5 5.5-5s5.5 2 5.5 5" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round"/><circle cx="16.5" cy="9.5" r="2.3" fill="none" stroke="currentColor" stroke-width="1.5"/><path d="M15.5 14.3c2.4.4 4.5 2 4.5 4.7" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linecap="round"/>'
        'usage'    = '<ellipse cx="12" cy="6.5" rx="7.5" ry="3" fill="none" stroke="currentColor" stroke-width="1.6"/><path d="M4.5 6.5v5c0 1.7 3.4 3 7.5 3s7.5-1.3 7.5-3v-5M4.5 11.5v5c0 1.7 3.4 3 7.5 3s7.5-1.3 7.5-3v-5" fill="none" stroke="currentColor" stroke-width="1.6"/>'
        'world'    = '<circle cx="12" cy="12" r="8.5" fill="none" stroke="currentColor" stroke-width="1.6"/><path d="M3.5 12h17M12 3.5c2.6 2.6 2.6 14.4 0 17M12 3.5c-2.6 2.6-2.6 14.4 0 17" fill="none" stroke="currentColor" stroke-width="1.4"/>'
        'buildings'= '<path d="M4 20V7l7-3v16M11 9l9 3v8M2.5 20h19M7 10h1.5M7 13.5h1.5M14.5 13.5h1.5M14.5 16.5h1.5" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round"/>'
        'props'    = '<path d="M12 3 4 7.5v9L12 21l8-4.5v-9L12 3zM12 12l8-4.5M12 12v9M12 12 4 7.5" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linejoin="round"/>'
        'sims'     = '<path d="M4 17 9 11l4 3 7-8" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round"/><circle cx="20" cy="6" r="1.8" fill="currentColor"/>'
        'jobs'     = '<circle cx="12" cy="12" r="8.5" fill="none" stroke="currentColor" stroke-width="1.6"/><path d="M12 7.5V12l3.2 2" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round"/>'
        'testing'  = '<rect x="4" y="4" width="16" height="16" rx="3" fill="none" stroke="currentColor" stroke-width="1.6"/><path d="m8.2 12.2 2.6 2.6 5-5.4" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round"/>'
        'tools'    = '<path d="M14.7 6.3a4.5 4.5 0 0 0-5.8 5.8L4 17l3 3 4.9-4.9a4.5 4.5 0 0 0 5.8-5.8l-2.6 2.6-2.2-2.2z" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linejoin="round"/>'
    }
    $body = if ($map.ContainsKey($TabId)) { $map[$TabId] } else { $map['chat'] }
    return '<svg class="nav-tab-ico" viewBox="0 0 24 24" width="15" height="15" aria-hidden="true" focusable="false">' + $body + '</svg>'
}

function Get-OrchTopBarNavHtml {
    param([string] $BrandHtml, [string] $TopChipsHtml, [string] $FreshnessHtml, [int] $RunningCount, [string] $SlotsLabel)
    $slotsCount = ''
    if ($SlotsLabel -match '\((\d+)\)') { $slotsCount = $Matches[1] }
    $groups = @(
        [ordered]@{ id = 'workspace'; label = 'Playground'; items = @(
            , @('chat', 'Playground', '')
        )},
        [ordered]@{ id = 'game'; label = 'Game'; items = @(
            , @('game', 'Game', '')
        )},
        [ordered]@{ id = 'operations'; label = 'Operations'; items = @(
            @('running', 'Running', [string]$RunningCount),
            @('slots', 'Slots', $slotsCount),
            @('agents', 'Agents', ''),
            @('usage', 'Usage &amp; Cost', '')
        )},
        [ordered]@{ id = 'world'; label = 'Development'; items = @(
            @('world', 'World &amp; Seeds', ''),
            @('buildings', 'Buildings', ''),
            @('props', 'Props &amp; Materials', ''),
            @('sims', 'Simulations', '')
        )},
        [ordered]@{ id = 'development'; label = 'Tools'; items = @(
            @('jobs', 'Jobs &amp; CLI', ''),
            @('testing', 'Testing', ''),
            @('tools', 'Tools', '')
        )}
    )
    $brandMark = if (-not [string]::IsNullOrWhiteSpace($BrandHtml)) {
        $BrandHtml
    } else {
        '<span class="nav-brand-fallback" aria-hidden="true"><svg viewBox="0 0 24 24" width="22" height="22"><path d="M12 2 20.5 7v10L12 22 3.5 17V7z" fill="none" stroke="currentColor" stroke-width="1.8"/></svg></span>'
    }
    $chevSvg = '<svg class="nav-chev" viewBox="0 0 16 16" width="12" height="12" aria-hidden="true" focusable="false"><path d="M4 6l4 4 4-4" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round"/></svg>'

    $html = '<div class="tabs-bar nav-shell" id="orch-nav-shell">'
    # Row 1: Brand | 4 Provider Metrics | Systems Dropdown | Freshness + Theme
    $html += '<div class="nav-row1">'
    $html += '<div class="nav-brand">' + $brandMark + '<span class="nav-brand-name">Grand Orchestrator</span></div>'
    $html += $TopChipsHtml + $FreshnessHtml + '</div>'

    # Row 2: Playground direct tab + Grouped Navigation Dropdowns + Active Breadcrumb
    $html += '<div class="nav-row2"><div class="tabs nav-groups" role="tablist" aria-label="Sections">'
    foreach ($g in $groups) {
        $activeCls = if ($g.id -eq 'workspace') { ' is-active' } else { '' }
        $items = @($g.items)
        if ($items.Count -eq 1) {
            $it = $items[0]
            $id = $it[0]; $lbl = $it[1]
            $sel = if ($id -eq 'chat') { 'true' } else { 'false' }
            $tabIdx = if ($id -eq 'chat') { '0' } else { '-1' }
            $html += '<div class="nav-group nav-direct' + $activeCls + '" data-nav-group="' + $g.id + '">'
            $html += '<button type="button" role="tab" class="nav-group-btn nav-direct-btn" id="tab-' + $id + '" data-tab="' + $id + '" data-nav-parent="' + $g.id + '" aria-controls="panel-' + $id + '" aria-selected="' + $sel + '" tabindex="' + $tabIdx + '">'
            $html += '<span class="nav-item-label">' + $lbl + '</span></button></div>'
            continue
        }
        $html += '<div class="nav-group' + $activeCls + '" data-nav-group="' + $g.id + '">'
        $html += '<button type="button" class="nav-group-btn" data-nav-toggle="' + $g.id + '" aria-expanded="false" aria-haspopup="true">'
        $html += '<span>' + $g.label + '</span>' + $chevSvg + '</button>'
        $html += '<div class="nav-menu" data-nav-menu="' + $g.id + '" hidden>'
        foreach ($it in $items) {
            $id = $it[0]; $lbl = $it[1]; $cnt = $it[2]
            $sel = if ($id -eq 'chat') { 'true' } else { 'false' }
            $tabIdx = if ($id -eq 'chat') { '0' } else { '-1' }
            $badgeHtml = if (-not [string]::IsNullOrWhiteSpace($cnt)) { '<span class="nav-badge" data-nav-badge="' + $id + '">' + $cnt + '</span>' } else { '' }
            $html += '<button type="button" role="tab" class="nav-item" id="tab-' + $id + '" data-tab="' + $id + '" data-nav-parent="' + $g.id + '" aria-controls="panel-' + $id + '" aria-selected="' + $sel + '" tabindex="' + $tabIdx + '">'
            $html += (Get-OrchTopBarTabIconSvg $id) + '<span class="nav-item-label">' + $lbl + '</span>' + $badgeHtml + '<span class="nav-check" aria-hidden="true">&#10003;</span></button>'
        }
        $html += '</div></div>'
    }
    $html += '</div><span class="nav-crumb" id="nav-crumb" aria-live="polite">Playground</span></div></div>'
    return $html
}

function Get-OrchTopBarNavCss {
@'
/* Sleek Two-Row Grand Orchestrator Header & Grouped 4-Menu Navigation */
.tabs-bar.nav-shell{display:flex;flex-direction:column;align-items:stretch;gap:0;margin:0 -20px 12px;padding:0;
  border-bottom:1px solid var(--border);background:var(--card);position:relative;z-index:30}
:root[data-theme="dark"] .tabs-bar.nav-shell{--nav-bg:#11131b;--nav-bg2:#151822;--nav-border:#252a38;--nav-purple:#8b5cf6;--nav-purple-soft:rgba(139,92,246,.22);
  background:var(--nav-bg);border-bottom-color:var(--nav-border)}
:root[data-theme="light"] .tabs-bar.nav-shell{--nav-bg:#ffffff;--nav-bg2:#f7f8fc;--nav-border:#d9dee8;--nav-purple:#6d28d9;--nav-purple-soft:rgba(109,40,217,.12);
  background:var(--nav-bg);border-bottom-color:var(--nav-border)}
.nav-row1{display:flex;align-items:center;gap:0;padding:8px 18px;border-bottom:1px solid var(--nav-border,var(--border));flex-wrap:wrap;row-gap:8px}
.nav-brand{display:inline-flex;align-items:center;gap:10px;padding-right:18px;margin-right:4px;border-right:1px solid var(--nav-border,var(--border));flex:none}
.nav-brand .brand-icon{width:28px;height:28px;object-fit:contain;border-radius:7px}
.nav-brand-name{font-size:15px;font-weight:750;letter-spacing:-.01em;color:var(--ink);white-space:nowrap}
.nav-shell .top-chips{display:flex;flex:1 1 auto;flex-wrap:wrap;align-items:center;gap:0;min-width:0}
.nav-shell .top-chips > .top-chip{display:flex;flex-direction:column;align-items:flex-start;gap:2px;border:0;border-radius:0;
  background:transparent;padding:2px 16px;border-right:1px solid var(--nav-border,var(--border));font-size:11.5px;line-height:1.25}
.nav-shell .top-chips > .top-chip .top-chip-key{font-size:11px;color:var(--muted);gap:6px}
.nav-shell .top-chips > .top-chip .top-chip-value{font-size:13.5px;font-weight:700;color:var(--ink);letter-spacing:-.01em;white-space:nowrap}
.nav-shell .top-chips > .top-chip[data-op="balance"],.nav-shell .top-chips > .top-chip[data-op="weekly-codex"],.nav-shell .top-chips > .top-chip[data-op="weekly-claude"],.nav-shell .top-chips > .top-chip[data-op="antigravity"]{cursor:pointer}
.nav-shell .top-chips > .top-chip[data-op="antigravity"]:hover,.nav-shell .top-chips > .top-chip[data-op="weekly-claude"]:hover,.nav-shell .top-chips > .top-chip[data-op="weekly-codex"]:hover,.nav-shell .top-chips > .top-chip[data-op="balance"]:hover{background:rgba(148,163,184,.08)}
.nav-shell .top-chips > .top-chip[data-quota-level="warn"] .top-chip-value{color:#f59e0b}
.nav-shell .top-chips > .top-chip[data-quota-level="crit"] .top-chip-value{color:#f87171}
.nav-shell .top-chips > .top-chip .provider-mark,.nav-shell .top-chips > .top-chip .chat-ops-icon{width:15px;height:15px}
.nav-sys-wrap{order:5;position:relative;display:inline-flex;align-items:center;padding:0 14px;border-right:1px solid var(--nav-border,var(--border))}
.nav-sys-btn{display:flex;flex-direction:column;align-items:flex-start;gap:2px;border:0;border-radius:8px;background:transparent;
  color:var(--ink);padding:3px 7px;cursor:pointer;font:inherit;text-align:left}
.nav-sys-btn:hover,.nav-sys-wrap.is-open .nav-sys-btn{background:rgba(148,163,184,.1)}
.nav-sys-head{display:inline-flex;align-items:center;gap:6px;font-size:12px;font-weight:650;color:var(--ink)}
.nav-sys-dot{width:7px;height:7px;border-radius:50%;background:#34d399;box-shadow:0 0 6px rgba(52,211,153,.55)}
.nav-sys-dot.busy{background:#f59e0b;box-shadow:0 0 6px rgba(245,158,11,.55)}
.nav-sys-sub{font-size:11px;color:var(--muted);white-space:nowrap;max-width:220px;overflow:hidden;text-overflow:ellipsis}
.nav-sys-pop{position:absolute;top:calc(100% + 8px);left:0;min-width:270px;z-index:50;padding:8px;border-radius:11px;
  border:1px solid var(--nav-border,var(--border));background:var(--nav-bg2,var(--card));
  box-shadow:0 16px 38px rgba(0,0,0,.55);display:flex;flex-direction:column;gap:6px}
.nav-sys-pop .top-chip{display:flex;align-items:center;justify-content:space-between;gap:10px;width:100%;
  border:1px solid var(--nav-border,var(--border));border-radius:8px;background:var(--nav-bg,var(--soft));padding:7px 10px;font-size:12px}
.nav-sys-pop .top-chip .provider-mark,.nav-sys-pop .top-chip .chat-ops-icon{width:15px;height:15px}
.nav-util{position:relative;display:inline-flex;align-items:center;gap:8px;margin-left:auto;padding-left:14px}
.nav-fresh{display:inline-flex;align-items:center;gap:5px;color:var(--muted);font-size:12px;white-space:nowrap}
.nav-shell #live-pill{border:0;padding:0;background:transparent;font-size:12px;font-weight:500;color:var(--muted);letter-spacing:0}
.nav-shell #live-pill.live{color:var(--muted)}
.nav-shell #live-pill.stale{color:var(--amber)}
.nav-icon-btn{width:30px;height:30px;padding:0;display:inline-flex;align-items:center;justify-content:center;
  border:1px solid transparent;border-radius:8px;background:transparent;color:var(--muted);font-size:15px}
.nav-icon-btn:hover{border-color:var(--nav-border,var(--border));background:rgba(148,163,184,.1);color:var(--ink)}
.nav-bug-btn{color:#f87171}
.nav-bug-btn:hover,.nav-bug-btn[aria-busy="true"]{border-color:rgba(248,113,113,.5);background:rgba(248,113,113,.14);color:#fca5a5}
:root[data-theme="light"] .nav-bug-btn{color:#dc2626}
:root[data-theme="light"] .nav-bug-btn:hover{border-color:rgba(220,38,38,.45);background:rgba(220,38,38,.1);color:#b91c1c}
.nav-bug-pop{position:absolute;top:calc(100% + 8px);right:0;width:292px;z-index:80;padding:10px 12px;border-radius:11px;
  border:1px solid var(--nav-border,var(--border));background:var(--nav-bg2,var(--card));color:var(--ink);
  box-shadow:0 16px 38px rgba(0,0,0,.55);display:flex;flex-direction:column;gap:8px;font-size:12px}
.nav-bug-pop[hidden]{display:none!important}
.nav-bug-pop-head{display:flex;align-items:center;justify-content:space-between;gap:8px;font-size:12.5px}
.nav-bug-pop-close{width:22px;height:22px;border:0;border-radius:6px;background:transparent;color:var(--muted);cursor:pointer;font-size:15px}
.nav-bug-pop-close:hover{background:rgba(148,163,184,.15);color:var(--ink)}
.nav-bug-pop-hint{color:var(--muted);line-height:1.4;font-size:11.5px}
.nav-bug-pop-actions{display:flex;gap:6px;flex-wrap:wrap}

/* Row 2: 4 Grouped Navigation Dropdowns */
.nav-row2{display:flex;align-items:center;justify-content:space-between;gap:12px;padding:0 18px;min-height:42px;background:var(--nav-bg,var(--card))}
.nav-shell .tabs.nav-groups{display:flex;align-items:center;gap:8px;margin:0;padding:0;border:0;overflow:visible}
.nav-group{position:relative;display:inline-flex;align-items:center}
.nav-group-btn{display:inline-flex;align-items:center;gap:6px;border:0;border-bottom:2px solid transparent;background:transparent;
  color:var(--muted);font:inherit;font-size:13.5px;font-weight:600;padding:10px 10px 9px;cursor:pointer;white-space:nowrap;
  transition:color .12s,border-color .12s}
.nav-group-btn:hover,.nav-group.is-open .nav-group-btn{color:var(--ink)}
.nav-group.is-active .nav-group-btn,.nav-shell .tabs .nav-direct-btn[role=tab][aria-selected=true]{color:var(--ink);border-bottom-color:var(--nav-purple,#8b5cf6);background:transparent;border-radius:0}
.nav-chev{transition:transform .14s;opacity:.72}
.nav-group.is-open .nav-chev,.nav-sys-wrap.is-open .nav-chev{transform:rotate(180deg);opacity:1}
.nav-menu{position:absolute;top:calc(100% + 6px);left:0;min-width:218px;z-index:55;padding:6px;border-radius:11px;
  border:1px solid var(--nav-border,var(--border));background:var(--nav-bg2,var(--card));
  box-shadow:0 16px 40px rgba(0,0,0,.56);display:flex;flex-direction:column;gap:2px}
.nav-shell .tabs .nav-item[role=tab]{display:flex;align-items:center;gap:10px;width:100%;text-align:left;border:0;
  border-radius:8px;padding:8px 10px;font-size:13px;font-weight:550;color:var(--muted);background:transparent;cursor:pointer}
.nav-shell .tabs .nav-item[role=tab]:hover{background:rgba(148,163,184,.1);color:var(--ink)}
.nav-shell .tabs .nav-item[role=tab][aria-selected=true]{background:var(--nav-purple-soft,rgba(139,92,246,.2));
  color:var(--ink);font-weight:650;border-bottom:0}
.nav-tab-ico{flex:none;opacity:.82}
.nav-item[aria-selected=true] .nav-tab-ico{opacity:1;color:var(--nav-purple,#a78bfa)}
.nav-item-label{flex:1;min-width:0;white-space:nowrap}
.nav-badge{font-size:11px;font-weight:700;font-variant-numeric:tabular-nums;padding:1px 7px;border-radius:999px;
  background:rgba(148,163,184,.16);color:var(--ink)}
.nav-check{color:#a78bfa;font-size:13px;font-weight:700;opacity:0;width:14px;text-align:center}
.nav-item[aria-selected=true] .nav-check{opacity:1}
.nav-crumb{font-size:12px;color:var(--muted);white-space:nowrap;font-weight:500}
body.tab-chat .tabs-bar.nav-shell{margin:0 -20px 8px}
@media (max-width:760px){.tabs-bar.nav-shell,body.tab-chat .tabs-bar.nav-shell{margin:0 -10px 8px}.nav-row1,.nav-row2{padding-left:10px;padding-right:10px}.nav-brand{border-right:0;padding-right:8px}.nav-crumb{display:none}}
'@
}

function Get-OrchTopBarNavScript {
@'
(function(){
  var shell = document.getElementById("orch-nav-shell");
  if (!shell) { return; }
  var groups = Array.prototype.slice.call(shell.querySelectorAll(".nav-group"));
  var sysWrap = document.getElementById("nav-systems-wrap");
  var sysBtn = document.getElementById("nav-systems-btn");
  var sysPop = document.getElementById("nav-systems-pop");
  var crumb = document.getElementById("nav-crumb");

  function closeAll(){
    groups.forEach(function(g){
      g.classList.remove("is-open");
      var b = g.querySelector(".nav-group-btn"), m = g.querySelector(".nav-menu");
      if (b) { b.setAttribute("aria-expanded", "false"); }
      if (m) { m.hidden = true; }
    });
    if (sysWrap) { sysWrap.classList.remove("is-open"); }
    if (sysBtn) { sysBtn.setAttribute("aria-expanded", "false"); }
    if (sysPop) { sysPop.hidden = true; }
  }

  function openGroup(g){
    var wasOpen = g.classList.contains("is-open");
    closeAll();
    if (!wasOpen) {
      g.classList.add("is-open");
      var b = g.querySelector(".nav-group-btn"), m = g.querySelector(".nav-menu");
      if (b) { b.setAttribute("aria-expanded", "true"); }
      if (m) { m.hidden = false; }
    }
  }

  function syncActiveNav(){
    var active = shell.querySelector('[role="tab"][aria-selected="true"]');
    var parentId = active ? active.getAttribute("data-nav-parent") : "workspace";
    var gLabel = "Playground";
    groups.forEach(function(g){
      var on = g.getAttribute("data-nav-group") === parentId;
      g.classList.toggle("is-active", on);
      if (on) {
        var span = g.querySelector(".nav-group-btn span");
        if (span) { gLabel = span.textContent || gLabel; }
      }
    });
    if (crumb && active) {
      var lbl = active.querySelector(".nav-item-label");
      var itemText = lbl ? lbl.textContent : active.textContent;
      crumb.textContent = active.classList.contains("nav-direct-btn") ? itemText : (gLabel + " / " + itemText);
    }
  }

  function syncSystemsSummary(){
    var host = document.getElementById("orch-top-chips");
    var sub = document.getElementById("nav-sys-sub");
    var dot = document.getElementById("nav-sys-dot");
    if (!host || !sub) { return; }
    var uEl = host.querySelector('[data-op="unity"] .top-chip-value');
    var bEl = host.querySelector('[data-op="blender"] .top-chip-value');
    var uTxt = uEl ? String(uEl.textContent || "").trim() : "";
    var bTxt = bEl ? String(bEl.textContent || "").trim() : "";
    var uShort = uTxt ? ("Unity " + uTxt.replace(/^held by\s+/i, "").slice(0, 18)) : "Unity free";
    var bm = bTxt.match(/^(\d+)/);
    var bShort = bm ? ("Blender " + bm[1] + " running") : (bTxt ? ("Blender " + bTxt.slice(0, 14)) : "");
    sub.textContent = bShort ? (uShort + " \u00b7 " + bShort) : uShort;
    if (dot) { dot.classList.toggle("busy", !!(uTxt && uTxt !== "free" && uTxt !== "unknown")); }
  }
  window.__orchNavSyncSystems = syncSystemsSummary;

  groups.forEach(function(g){
    var b = g.querySelector(".nav-group-btn");
    if (b && b.getAttribute("role") !== "tab") { b.addEventListener("click", function(ev){ ev.stopPropagation(); openGroup(g); }); }
    g.querySelectorAll('[role="tab"]').forEach(function(t){
      t.addEventListener("click", function(){ closeAll(); window.setTimeout(syncActiveNav, 0); });
    });
  });

  if (sysBtn && sysPop && sysWrap) {
    sysBtn.addEventListener("click", function(ev){
      ev.stopPropagation();
      var open = sysPop.hidden;
      closeAll();
      if (open) {
        sysWrap.classList.add("is-open");
        sysBtn.setAttribute("aria-expanded", "true");
        sysPop.hidden = false;
      }
    });
  }

  document.addEventListener("click", function(ev){
    if (!shell.contains(ev.target)) { closeAll(); }
  });
  document.addEventListener("keydown", function(ev){
    if (ev.key === "Escape") { closeAll(); }
  });
  window.addEventListener("hashchange", function(){ window.setTimeout(syncActiveNav, 10); });

  ["balance", "weekly-codex", "weekly-claude", "antigravity"].forEach(function(opId){
    var chip = shell.querySelector('.top-chip[data-op="' + opId + '"]');
    if (!chip) { return; }
    chip.addEventListener("click", function(){
      var usageTab = document.getElementById("tab-usage");
      if (usageTab) { usageTab.click(); }
    });
  });

  syncActiveNav();
  syncSystemsSummary();
})();
'@
}
