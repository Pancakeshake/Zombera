# OrchPlaygroundHtml.ps1 - Semantic HTML shell for the Chat Workflow Playground Controller.
# Replaces the legacy Transcript UI on #panel-chat with an interactive node-graph workflow
# controller (Systems & Jobs rail, dot-grid animated canvas, Right Controller Inspector,
# docked Workflow Command Bar, and collapsible Recent Activity ticker).
# Zero inline event handlers, zero external URLs, accessible ARIA roles.
# Windows PowerShell 5.1 only.

if (-not (Test-Path function:Get-OrchPlaygroundAnnotatorHtml)) { . (Join-Path $PSScriptRoot 'OrchPlaygroundAnnotatorHtml.ps1') }
if (-not (Test-Path function:Get-OrchPlaygroundNotesHtml)) { . (Join-Path $PSScriptRoot 'OrchPlaygroundNotesHtml.ps1') }
if (-not (Test-Path function:Get-OrchPlaygroundPrototypeHtml)) { . (Join-Path $PSScriptRoot 'OrchPlaygroundPrototypeHtml.ps1') }

function Get-OrchPlaygroundHtml {
    param([bool] $IsServer = $false)
    $liveClass = if ($IsServer) { 'pg-live-pill on' } else { 'pg-live-pill' }
    $liveLabel = if ($IsServer) { 'Live' } else { 'Static' }
    $dis = if ($IsServer) { '' } else { ' disabled' }
    $html = '<div class="pg-workspace" id="pg-workspace" data-pg-mode="playground">'
    # Top Workflow Controller Bar (compact; global Grand Orchestrator brand lives in Row 1)
    $html += '<div class="pg-topbar" role="toolbar" aria-label="Workflow controller controls">'
    $html += '<span class="pg-wf-pill"><span class="pg-ico" aria-hidden="true">&#9655;</span><span>Workflow Playground</span></span>'
    $html += '<div class="pg-filters" id="pg-status-filters" role="group" aria-label="Filter work status">'
    $html += '<button type="button" class="pg-chip" data-pg-filter="all" aria-pressed="true">All</button>'
    $html += '<button type="button" class="pg-chip running" data-pg-filter="running" aria-pressed="false">Running <b id="pg-cnt-running">0</b></button>'
    $html += '<button type="button" class="pg-chip stalled" data-pg-filter="stalled" aria-pressed="false">Stalled <b id="pg-cnt-stalled">0</b></button>'
    $html += '<button type="button" class="pg-chip decision" data-pg-filter="decision" aria-pressed="false">Decisions <b id="pg-cnt-decision">0</b></button>'
    $html += '<button type="button" class="pg-chip notes" data-pg-filter="notes" aria-pressed="false">Notes <b id="pg-cnt-notes">0</b></button>'
    $html += '</div>'
    $html += '<div class="pg-top-ctrl">'
    $html += '<button type="button" class="pg-ctrl-btn proto-add" id="pg-proto-btn" title="Send a screenshot &amp; description to Codex to generate a prototype"' + $dis + '>&#10022; Prototype</button>'
    $html += '<button type="button" class="pg-ctrl-btn note-add" id="pg-add-note-btn" title="Add a shared team note to this area"' + $dis + '>+ Note</button>'
    $html += '<button type="button" class="pg-ctrl-btn" id="pg-fleet-hold" title="Pause or resume fleet execution"' + $dis + '>Pause Fleet</button>'
    $html += '<button type="button" class="pg-ctrl-btn" id="pg-refresh-btn" title="Trigger live state refresh"' + $dis + '>&#8635; Refresh</button>'
    $html += '<span class="' + $liveClass + '" id="pg-live-pill"><span class="pg-live-dot" aria-hidden="true"></span><span>' + $liveLabel + '</span></span>'
    $html += '</div></div>'

    # Main Shell: Left Systems/Jobs Rail + Dot-Grid Animated Canvas + Right Workflow Controller Drawer
    $html += '<div class="pg-shell" id="chat-playground">'
    $html += '<div class="pg-body">'
    $html += '<aside class="pg-rail" id="pg-left-rail" aria-label="Development cycles and jobs">'
    $html += '<div class="pg-rail-head"><span class="pg-rail-label">Development Cycles</span><span class="pg-rail-count" id="pg-rail-summary">0 active</span></div>'
    $html += '<input type="search" class="pg-rail-search" id="pg-rail-search" placeholder="Filter dev cycles, scripts, chats..." aria-label="Filter development cycles and jobs">'
    $html += '<div class="pg-systems" id="pg-systems-list" role="list" aria-label="Development cycles"></div>'
    $html += '<div class="pg-sys-detail" id="pg-sys-detail">'
    $html += '<div class="pg-rail-subhead"><span id="pg-jobs-heading">Jobs &amp; Blockers</span><span class="pg-rail-count" id="pg-jobs-count"></span></div>'
    $html += '<div class="pg-hl-strip" id="pg-sys-highlights" aria-label="System highlight captures"></div>'
    $html += '<div class="pg-jobs-list" id="pg-jobs-list" role="list" aria-label="System jobs"></div>'
    $html += '</div>'
    $html += '<div class="pg-notes-rail" id="pg-area-notes">'
    $html += '<div class="pg-notes-rail-head"><span class="pg-rail-label">Area Notes <b id="pg-area-notes-count">0</b></span>'
    $html += '<div class="pg-notes-rail-ctrl"><label><input type="checkbox" id="pg-notes-show-resolved"> Resolved</label>'
    $html += '<button type="button" class="pg-ctrl-btn note-add" id="pg-rail-add-note" title="Add area note">+</button></div></div>'
    $html += '<div class="pg-notes-list" id="pg-area-notes-list" role="list" aria-label="Area team notes"></div></div></aside>'

    # Center Interactive Dot-Grid Canvas
    $html += '<div class="pg-canvas-wrap" id="pg-canvas-wrap" data-tool="select">'
    $html += '<div class="pg-canvas-header" id="pg-canvas-header"><div class="pg-canvas-title-wrap"><h2 id="pg-canvas-title">All systems · Zombera</h2><p id="pg-canvas-sub">Live workflow controller, stalled blockers and artifacts</p></div><div class="pg-tree-bar" id="pg-tree-bar" role="toolbar" aria-label="Chat family tree view"></div></div>'
    $html += '<div class="pg-tool-rail" role="toolbar" aria-label="Canvas tools">'
    $html += '<button type="button" class="pg-tool-btn" data-pg-tool="select" aria-pressed="true" title="Select nodes (V)">&#8598;</button>'
    $html += '<button type="button" class="pg-tool-btn" data-pg-tool="pan" aria-pressed="false" title="Pan canvas (Space / Drag)">&#9995;</button>'
    $html += '<button type="button" class="pg-tool-btn" id="pg-tool-fit" title="Fit graph to view (F)">&#9974;</button>'
    $html += '<button type="button" class="pg-tool-btn" id="pg-tool-reset" title="Reset dragged node positions">&#8634;</button>'
    $html += '<button type="button" class="pg-tool-btn warn" id="pg-tool-stalled" aria-pressed="false" title="Spotlight stalled &amp; blocked work">!</button>'
    $html += '</div>'
    $html += '<div class="pg-viewport" id="pg-viewport">'
    $html += '<div class="pg-stage" id="pg-stage">'
    $html += '<svg class="pg-edges" id="pg-edges" aria-hidden="true"></svg>'
    $html += '<div class="pg-nodes" id="pg-nodes"></div>'
    $html += '</div></div>'
    $html += '<div class="pg-zoom-bar" role="group" aria-label="Canvas zoom">'
    $html += '<button type="button" class="pg-zoom-btn" id="pg-zoom-out" aria-label="Zoom out">&minus;</button>'
    $html += '<span class="pg-zoom-pct" id="pg-zoom-pct">100%</span>'
    $html += '<button type="button" class="pg-zoom-btn" id="pg-zoom-in" aria-label="Zoom in">+</button>'
    $html += '<button type="button" class="pg-zoom-btn" id="pg-zoom-fit" aria-label="Fit view">&#9974;</button>'
    $html += '</div>' + (Get-OrchPlaygroundAnnotatorHtml) + (Get-OrchPlaygroundNotesHtml) + (Get-OrchPlaygroundPrototypeHtml) + '</div>'

    # Right Slide-Out Workflow Controller & Node Inspector Drawer
    $html += '<aside class="pg-inspector" id="pg-inspector" aria-label="Workflow node controller" hidden>'
    $html += '<div class="pg-ins-head"><div class="pg-ins-title-wrap"><span id="pg-ins-icon"></span><h3 id="pg-ins-title">Select a node</h3></div>'
    $html += '<button type="button" class="pg-ins-close" id="pg-ins-close" aria-label="Close controller">&times;</button></div>'
    $html += '<div class="pg-ins-body" id="pg-ins-body"></div>'
    $html += '</aside></div></div></div>'
    return $html
}
