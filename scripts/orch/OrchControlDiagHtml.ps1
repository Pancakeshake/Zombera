# OrchControlDiagHtml.ps1 - Phase 3 Command Diagnostics & Phase 4 Digest Feed UI markup + CSS.
# Embedded inside the existing Jobs & CLI tab (#panel-jobs). Zero external URLs.

function Get-OrchControlDiagCss {
@'
.diag-banner{border:1px solid var(--amber);background:rgba(224,169,74,.10);border-radius:10px;padding:10px 14px;display:flex;align-items:center;justify-content:space-between;gap:10px;flex-wrap:wrap}
.diag-banner.clean{border-color:var(--green);background:rgba(87,196,111,.08)}
.diag-savers{display:grid;grid-template-columns:repeat(auto-fit,minmax(190px,1fr));gap:10px}
.diag-saver{border:1px solid var(--grid);border-radius:9px;background:var(--soft);padding:9px 12px}
.diag-saver .k{display:block;font-size:10px;text-transform:uppercase;letter-spacing:.08em;color:var(--muted)}
.diag-saver b{font-size:15px;font-variant-numeric:tabular-nums}
.diag-saver .sub{display:block;margin-top:2px}
.drift-badge{display:inline-flex;align-items:center;border:1px solid var(--border);border-radius:999px;padding:1px 7px;font-size:11px;font-weight:650;font-variant-numeric:tabular-nums}
.drift-badge.bad{color:var(--red);border-color:var(--red)}
.drift-badge.ok{color:var(--green);border-color:var(--green)}
'@
}

function Get-OrchControlDiagHtml {
    param($ControlCentre)
    $html = '<section class="card" id="diag-savers-card"><div class="card-head"><span>Token-Saver &amp; Quota Guard Telemetry</span><span>0-token local checks</span></div><div class="diag-savers" id="diag-savers"></div></section>'
    $html += '<section class="card" id="diag-verbs-card"><div class="card-head"><span>Command Diagnostics · p50 / p95 / 7-Day Drift</span><span id="diag-action-status" class="world-status" role="status" aria-live="polite"></span></div>'
    $html += '<div id="diag-regression-banner"></div>'
    $html += '<div class="table-scroll"><table id="diag-verbs-table"></table></div></section>'
    $html += '<section class="card" id="diag-digests-card"><div class="card-head"><span>Multi-Agent Context Bus · Recent Compact Digests</span><span>&le; 400 tokens/packet · smart cost-aware routing</span></div>'
    $html += '<div class="table-scroll"><table id="diag-digests-table"></table></div></section>'
    return $html
}
