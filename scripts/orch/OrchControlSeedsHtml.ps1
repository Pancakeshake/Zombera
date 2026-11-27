# OrchControlSeedsHtml.ps1 - World & Seeds Control Centre tab markup + dashboard UI polish CSS.
# Zero external URLs; respects full-bleed layout (no max-width on .wrap/main/header.top/.chat-view).

function Get-OrchControlSeedsCss {
@'
/* Global Control Centre visual polish (keeps full-bleed rules and existing test selectors intact) */
:root{--card-shadow:0 1px 2px rgba(0,0,0,.04),0 6px 18px rgba(0,0,0,.03);--pill-bg:rgba(42,109,244,.08)}
:root[data-theme="dark"]{--card-shadow:0 1px 2px rgba(0,0,0,.35),0 8px 22px rgba(0,0,0,.22);--pill-bg:rgba(111,155,255,.12)}
.card{box-shadow:var(--card-shadow);transition:border-color .15s ease}
.card:hover{border-color:color-mix(in srgb,var(--border) 68%,var(--accent) 32%)}
.tabs{gap:2px;flex-wrap:nowrap;overflow-x:auto;scrollbar-width:thin;padding-bottom:2px}
.tabs [role=tab]{white-space:nowrap;border-radius:7px 7px 0 0;transition:color .12s ease,background .12s ease}
.tabs [role=tab]:hover{color:var(--ink);background:var(--soft)}
.tabs [role=tab][aria-selected=true]{background:var(--pill-bg)}
.btn{transition:border-color .12s ease,background .12s ease,transform .06s ease}
.btn:active:not([disabled]){transform:translateY(1px)}
.btn.primary{background:var(--accent);border-color:var(--accent);color:#fff;font-weight:600}
.btn.primary:hover:not([disabled]){filter:brightness(1.08)}
.table-scroll thead th{position:sticky;top:0;background:var(--card);z-index:1}

/* World & Seeds tab layout */
.world-kpis{display:grid;grid-template-columns:repeat(auto-fit,minmax(200px,1fr));gap:12px}
.world-toolbar{display:flex;align-items:center;justify-content:space-between;gap:10px;flex-wrap:wrap;margin-bottom:12px}
.seed-pills{display:flex;gap:6px;flex-wrap:wrap;align-items:center}
.seed-pill{border:1px solid var(--border);background:var(--soft);color:var(--ink);border-radius:999px;
  padding:4px 11px;font:inherit;font-size:12px;font-weight:600;cursor:pointer;display:inline-flex;align-items:center;gap:6px}
.seed-pill:hover{border-color:var(--accent)}
.seed-pill[aria-pressed=true]{background:var(--accent);border-color:var(--accent);color:#fff}
.seed-pill .dot{width:7px;height:7px;border-radius:50%;background:var(--green)}
.seed-pill .dot.warn{background:var(--amber)}
.seed-pill .tag3d{font-size:10px;padding:1px 5px;border-radius:999px;background:rgba(42,109,244,.16);color:var(--accent);font-weight:700}
.seed-pill[aria-pressed=true] .tag3d{background:rgba(255,255,255,.22);color:#fff}
.world-controls{display:flex;gap:8px;align-items:center;flex-wrap:wrap}
.world-controls select,.world-controls input{border:1px solid var(--border);border-radius:8px;background:var(--card);
  color:var(--ink);padding:6px 9px;font:inherit;font-size:12px}
.world-split{display:grid;grid-template-columns:minmax(0,1.15fr) minmax(0,1.35fr);gap:14px;align-items:start}
@media (max-width:960px){.world-split{grid-template-columns:1fr}}
.world-map-head{display:flex;align-items:center;justify-content:space-between;gap:8px;margin-bottom:6px;flex-wrap:wrap}
.world-map-variants{display:flex;gap:4px;flex-wrap:wrap}
.world-map-box{border:1px solid var(--border);border-radius:10px;background:var(--soft);overflow:hidden;position:relative;min-height:240px;display:flex;align-items:center;justify-content:center}
.world-map-box img{width:100%;height:auto;display:block;max-height:420px;object-fit:contain;cursor:zoom-in}
.world-map-box.zoomed img{max-height:none;cursor:zoom-out}
.world-stats-grid{display:grid;grid-template-columns:repeat(auto-fit,minmax(112px,1fr));gap:8px;margin-top:10px}
.world-stat{background:var(--soft);border:1px solid var(--grid);border-radius:8px;padding:7px 9px}
.world-stat .k{display:block;font-size:10px;text-transform:uppercase;letter-spacing:.08em;color:var(--muted)}
.world-stat b{font-size:14px;font-variant-numeric:tabular-nums}
.world-checks{display:flex;flex-direction:column;gap:6px;margin-top:10px}
.world-check-row{display:flex;align-items:center;justify-content:space-between;gap:8px;flex-wrap:wrap;
  padding:6px 9px;border-radius:8px;border:1px solid var(--grid);background:var(--soft);font-size:11.5px}
.world-check-row.ok{border-color:color-mix(in srgb,var(--green) 35%,var(--grid) 65%)}
.world-check-row.warn{border-color:color-mix(in srgb,var(--amber) 45%,var(--grid) 55%)}
.world-check-links{display:flex;gap:5px;flex-wrap:wrap}
.world-fly-btn{border:1px solid var(--border);background:var(--card);color:var(--accent);border-radius:6px;
  padding:2px 7px;font:inherit;font-size:11px;cursor:pointer}
.world-fly-btn:hover{border-color:var(--accent);background:var(--pill-bg)}
.wf-list{display:flex;flex-direction:column;gap:6px}
.wf-row{display:grid;grid-template-columns:138px minmax(0,1fr) 74px 68px;gap:8px;align-items:center;font-size:12px}
.wf-name{font-family:Consolas,"Cascadia Mono",monospace;font-size:11.5px;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
.wf-track{height:10px;background:var(--bar);border-radius:99px;overflow:hidden}
.wf-fill{height:100%;border-radius:99px;background:var(--accent)}
.wf-fill.hot{background:var(--amber)}
.wf-fill.crit{background:var(--red)}
.wf-ms,.wf-delta{text-align:right;font-variant-numeric:tabular-nums;white-space:nowrap}
.wf-delta.faster{color:var(--green)}
.wf-delta.slower{color:var(--red)}
.wf-delta.flat{color:var(--muted)}
/* Loadable 3D World Viewer card */
.world-3d-stage{position:relative;border:1px solid var(--border);border-radius:10px;background:#0b1016;overflow:hidden;height:660px;min-height:460px;display:flex;align-items:center;justify-content:center}
.world-3d-stage.tall{height:84vh;min-height:640px}
.world-3d-stage.idle{height:auto;min-height:190px;padding:22px 18px;background:var(--soft)}
.world-3d-placeholder{display:flex;flex-direction:column;align-items:center;text-align:center;gap:10px;max-width:680px}
.world-3d-placeholder h3{margin:0;font-size:15px}
.world-3d-placeholder p{margin:0;font-size:12.5px;color:var(--muted);line-height:1.5}
.world-3d-chips{display:flex;gap:6px;flex-wrap:wrap;justify-content:center}
.world-3d-chip{font-size:11px;padding:3px 8px;border-radius:999px;border:1px solid var(--border);background:var(--card);color:var(--ink)}
.world-3d-frame{border:0;width:100%;height:100%;display:block;background:#0b1016}
.world-3d-frame[hidden]{display:none}
#world-bench-table td.num,#world-bench-table th.num{white-space:nowrap}
.world-action-bar{display:flex;gap:8px;flex-wrap:wrap;align-items:center;padding-top:10px;border-top:1px solid var(--grid);margin-top:10px}
.world-status{font-size:12px;color:var(--muted)}
.world-status.ok{color:var(--green)}
.world-status.err{color:var(--red)}
'@
}

function Get-OrchControlSeedsHtml {
    param($ControlWorld)
    $defSeed = 1
    $blRun = ''
    $fullCount = 0; $fastTxt = '-'; $slowTxt = '-'
    $p3dStatus = 'no-run'; $p3dStages = 0; $p3dWall = '-'
    $v3dCount = 0; $v3dSrc = ''
    $bCount = 0; $bClean = 0
    if ($null -ne $ControlWorld) {
        $defSeed = [int]$ControlWorld.defaultSeed
        if ($ControlWorld.PSObject.Properties['baselineRun']) { $blRun = [string]$ControlWorld.baselineRun }
        $fullCount = [int]$ControlWorld.fullSeedCount
        if ([long]$ControlWorld.fastestFullMs -gt 0) { $fastTxt = ([math]::Round([double]$ControlWorld.fastestFullMs / 1000.0, 2)).ToString([Globalization.CultureInfo]::InvariantCulture) + 's' }
        if ([long]$ControlWorld.slowestFullMs -gt 0) { $slowTxt = ([math]::Round([double]$ControlWorld.slowestFullMs / 1000.0, 2)).ToString([Globalization.CultureInfo]::InvariantCulture) + 's' }
        if ($ControlWorld.PSObject.Properties['viewerCurrent'] -and $null -ne $ControlWorld.viewerCurrent) {
            $v3dCount = [int]$ControlWorld.viewerCurrent.seedCount
            $v3dSrc = [string]$ControlWorld.viewerCurrent.sourceRun
        }
        if ($null -ne $ControlWorld.pipeline3d) {
            $p3dStatus = [string]$ControlWorld.pipeline3d.status
            $p3dStages = [int]$ControlWorld.pipeline3d.stageCount
            if ([long]$ControlWorld.pipeline3d.totalMs -gt 0) { $p3dWall = ([math]::Round([double]$ControlWorld.pipeline3d.totalMs / 1000.0, 1)).ToString([Globalization.CultureInfo]::InvariantCulture) + 's' }
        }
        if ($null -ne $ControlWorld.buildings) {
            $bCount = [int]$ControlWorld.buildings.count
            $bClean = [int]$ControlWorld.buildings.cleanCount
        }
    }
    $blTitle = if ($blRun) { ConvertTo-OrchUsageHtmlText $blRun } else { 'Seed ' + [string]$defSeed }
    $blSub = if ($blRun) { 'Adopted wb-par baseline · Seed ' + [string]$defSeed } else { 'WorldSeedDefaults · single SoT' }
    $v3dBig = if ($v3dCount -gt 0) { [string]$v3dCount + ' 3D seeds' } else { $p3dWall }
    $v3dSub = if ($v3dCount -gt 0) { 'viewer-current · ' + (ConvertTo-OrchUsageHtmlText $v3dSrc) + ' · loadable below' } else { [string]$p3dStages + ' stages · ' + (ConvertTo-OrchUsageHtmlText $p3dStatus) }

    $html = '<section class="panel" id="panel-world" role="tabpanel" aria-labelledby="tab-world" hidden><div class="stack">'
    $html += '<section class="world-kpis">'
    $html += '<article class="card kpi"><div class="label">ACTIVE WORLD BASELINE</div><div class="big" id="world-kpi-baseline">' + $blTitle + '</div><div class="sub" id="world-kpi-baseline-sub">' + $blSub + '</div></article>'
    $html += '<article class="card kpi"><div class="label">UP-TO-DATE WORLD SEEDS</div><div class="big" id="world-kpi-seeds">' + [string]$fullCount + ' full</div><div class="sub" id="world-kpi-seeds-sub">Creation range: ' + $fastTxt + ' – ' + $slowTxt + '</div></article>'
    $html += '<article class="card kpi"><div class="label">3D WORLD VIEWER</div><div class="big" id="world-kpi-viewer">' + $v3dBig + '</div><div class="sub" id="world-kpi-viewer-sub">' + $v3dSub + '</div></article>'
    $html += '<article class="card kpi"><div class="label">BUILDING LIBRARY</div><div class="big">' + [string]$bClean + ' / ' + [string]$bCount + '</div><div class="sub">Layouts, 3D OBJs &amp; realtime assembler in World / Buildings</div></article>'
    $html += '</section>'

    # Card 1: Up-to-Date 2D/3D Seed Explorer + Creation-Time Waterfall + Validation Checks
    $html += '<section class="card"><div class="card-head"><span>Up-to-Date World Seeds &amp; Creation-Time Waterfall</span><span id="world-seed-subtitle">Loading latest seeds...</span></div>'
    $html += '<div class="world-toolbar"><div class="world-controls">'
    $html += '<label for="world-source-select" class="sub">Source</label><select id="world-source-select" aria-label="Seed source group"><option value="baseline">Adopted Baseline</option><option value="latest-run">Latest Completed Run</option><option value="all-live">All Live Runs</option><option value="repo-chain">Repo Archive (Oct 31)</option></select>'
    $html += '<button type="button" class="btn" id="world-refresh-seeds">Refresh Seeds</button>'
    $html += '<span id="world-live-stamp" class="sub"></span></div>'
    $html += '<div class="world-controls"><label for="world-compare-select" class="sub">Compare vs</label><select id="world-compare-select" aria-label="Compare seed"><option value="">None</option></select>'
    $html += '<button type="button" class="btn primary" id="world-open-3d-for-seed">Inspect Seed in 3D &#8595;</button></div></div>'
    $html += '<div class="world-toolbar"><div class="seed-pills" id="world-seed-pills" role="group" aria-label="Recorded seeds"></div></div>'
    $html += '<div class="world-split"><div>'
    $html += '<div class="world-map-head"><span class="sub" id="world-map-caption">2D World Map</span><div class="world-map-variants" id="world-map-variants"></div></div>'
    $html += '<div class="world-map-box" id="world-map-box"><div class="empty">No 2D map preview for this seed.</div></div>'
    $html += '<div class="world-stats-grid" id="world-seed-stats"></div>'
    $html += '<p class="note" id="world-seed-validate"></p>'
    $html += '<div class="world-checks" id="world-seed-checks"></div></div>'
    $html += '<div><div class="card-head"><span>Stage Creation Times (ms)</span><span id="world-wf-total"></span></div><div class="wf-list" id="world-seed-waterfall"></div></div></div>'
    $html += '<div class="world-action-bar">'
    $html += '<select id="world-city-scope" aria-label="City layout scope"><option value="all">2D City-Layout: All 48 tests</option><option value="Stage20">Stage 20 · NamedAreas</option><option value="Stage21">Stage 21 · DistrictLots</option><option value="Stage32">Stage 32 · PlaceBuildings</option><option value="Stage33">Stage 33 · LotTerrain</option></select>'
    $html += '<button type="button" class="btn primary" id="world-run-2d" disabled>Run 2D City-Layout Lab</button>'
    $html += '<select id="world-3d-mode" aria-label="3D WorldBuilder mode"><option value="content">3D World: Content Run</option><option value="full">3D World: Full Pipeline</option></select>'
    $html += '<button type="button" class="btn" id="world-queue-3d" disabled>Queue 3D Run (EditorJobQueue)</button>'
    $html += '<select id="world-digest-agent" aria-label="Digest target agent"><option value="auto">Digest -> Auto (cheapest tier)</option><option value="deepseek">Digest -> DeepSeek</option><option value="antigravity-flash-medium">Digest -> Antigravity Flash</option><option value="antigravity-hydrogen-high">Digest -> Antigravity Hydrogen</option><option value="antigravity-neon-xhigh">Digest -> Antigravity Neon</option><option value="claude">Digest -> Claude</option></select>'
    $html += '<button type="button" class="btn" id="world-send-digest" disabled>Send Compact Digest to Agent</button>'
    $html += '<span id="world-action-status" class="world-status" role="status" aria-live="polite"></span></div></section>'

    # Card 2: Loadable Interactive 3D World Viewer (Inbuilt Fast Binary 3D + Prop Filler)
    $html += '<section class="card" id="world-3d-card"><div class="card-head"><span>Interactive 3D World Viewer &amp; Prop Filler</span><span id="world-3d-meta">Ready to load on demand</span></div>'
    $html += '<div class="world-toolbar" id="world-3d-toolbar"><div class="world-controls">'
    $html += '<label for="world-3d-scene" class="sub">3D Scene</label><select id="world-3d-scene" aria-label="3D world viewer scene"></select></div>'
    $html += '<div class="world-controls">'
    $html += '<button type="button" class="btn primary" id="world-3d-load">Load 3D World Viewer</button>'
    $html += '<button type="button" class="btn" id="world-3d-unload" disabled>Unload 3D</button>'
    $html += '<button type="button" class="btn" id="world-3d-expand">Expand Height</button>'
    $html += '<button type="button" class="btn" id="world-3d-open-tab">Open Full Tab</button>'
    $html += '</div></div>'
    $html += '<div class="world-3d-stage idle" id="world-3d-stage">'
    $html += '<div class="world-3d-placeholder" id="world-3d-placeholder"><h3>Inbuilt 3D World Viewer &amp; Prop Filler Ready</h3>'
    $html += '<p id="world-3d-desc">Streams C#-packed binary terrain, roads, and instanced buildings in under a second, with live prop placement and Auto-Fill straight from your Game-Ready Prop Catalogue.</p>'
    $html += '<div class="world-3d-chips"><span class="world-3d-chip">Binary Fast-Stream Terrain &amp; 20k Instanced Buildings</span><span class="world-3d-chip">Pick &amp; Auto-Fill Props from Prop Catalogue</span><span class="world-3d-chip">Click Place · Brush · Along Roads · Save JSON</span><span class="world-3d-chip">WASD Fly · Orbit · Slope Heat · Topo</span></div>'
    $html += '<button type="button" class="btn primary" id="world-3d-load-cta">Load Inbuilt 3D World Viewer</button></div>'
    $html += '<iframe class="world-3d-frame" id="world-3d-frame" title="Interactive 3D World Viewer" hidden></iframe>'
    $html += '</div></section>'

    # Card 3: 3D WorldBuilder Pipeline Waterfall + Offline Stage Microbenchmarks
    $html += '<div class="grid2"><section class="card"><div class="card-head"><span>3D WorldBuilder Stage Waterfall</span><span id="world-p3d-meta"></span></div><div class="wf-list" id="world-p3d-waterfall"></div></section>'
    $html += '<section class="card"><div class="card-head"><span>Offline Stage Microbenchmarks</span><span>BenchmarkDotNet CSVs</span></div><div class="table-scroll"><table id="world-bench-table"></table></div></section></div>'

    # Card 4: Buildings Library shortcut
    $html += '<section class="card"><div class="card-head"><span>Buildings Library &amp; Realtime Assembler</span><span>' + [string]$bClean + ' / ' + [string]$bCount + ' clean · World / Buildings</span></div>'
    $html += '<div class="world-toolbar"><span class="sub">Inspect 2D floorplan layouts, orbit saved 3D assembled building OBJs, and assemble/edit layouts in realtime inside the dedicated Buildings tab.</span>'
    $html += '<button type="button" class="btn primary" id="world-open-buildings">Open World / Buildings &#8594;</button></div></section>'

    # Card 5: Seed Run History Ledger
    $html += '<section class="card"><div class="card-head"><span>Seed Run History Ledger</span><span>artifacts/orch/control/seed-history.jsonl</span></div><div class="table-scroll"><table id="world-history-table"></table></div></section>'
    $html += '</div></section>'
    return $html
}
