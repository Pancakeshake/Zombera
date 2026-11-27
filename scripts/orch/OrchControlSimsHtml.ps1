# OrchControlSimsHtml.ps1 - Phase 2 Simulations & Playtest Hub tab markup + CSS.
# Zero external URLs; < 200 lines.

function Get-OrchControlSimsCss {
@'
.sim-filters{display:flex;gap:6px;flex-wrap:wrap;align-items:center;margin-bottom:10px}
.sim-filter{border:1px solid var(--border);background:var(--soft);color:var(--ink);border-radius:999px;
  padding:4px 11px;font:inherit;font-size:12px;font-weight:600;cursor:pointer}
.sim-filter[aria-pressed=true]{background:var(--accent);border-color:var(--accent);color:#fff}
.sim-pill{display:inline-flex;align-items:center;gap:5px;border:1px solid var(--border);border-radius:999px;padding:1px 8px;font-size:11px;font-weight:650;white-space:nowrap}
.sim-pill.pass{color:var(--green);border-color:var(--green)}
.sim-pill.fail{color:var(--red);border-color:var(--red)}
.sim-pill.running{color:var(--blue);border-color:var(--blue)}
.sim-pill.idle,.sim-pill.missing{color:var(--muted)}
.sim-actions{display:flex;gap:6px;flex-wrap:wrap;justify-content:flex-end}
.sim-actions .btn{padding:4px 9px;font-size:11px}
.spark-grid{display:grid;grid-template-columns:repeat(auto-fit,minmax(280px,1fr));gap:12px;margin-bottom:12px}
.spark-box{border:1px solid var(--grid);border-radius:9px;background:var(--soft);padding:10px 12px}
.spark-head{display:flex;justify-content:space-between;align-items:baseline;font-size:11.5px;color:var(--muted);margin-bottom:6px}
.spark-head b{color:var(--ink);font-size:15px;font-variant-numeric:tabular-nums}
.spark-box svg{width:100%;height:76px;display:block}
'@
}

function Get-OrchControlSimsHtml {
    param($SimsData)
    $total = 0; $ready = 0; $pass = 0; $fail = 0; $running = 0
    $ptJoin = '-'; $ptSettle = 'no playtest data'; $otVerdict = 'none'; $otSub = 'artifacts/offline-tests/last-run.json'
    if ($null -ne $SimsData) {
        $total = [int]$SimsData.total; $ready = [int]$SimsData.ready
        $pass = [int]$SimsData.passed; $fail = [int]$SimsData.failed; $running = [int]$SimsData.running
        if ($null -ne $SimsData.playtest -and $null -ne $SimsData.playtest.latest -and [bool]$SimsData.playtest.latest.available) {
            $lt = $SimsData.playtest.latest
            $ptJoin = ([math]::Round([double]$lt.joinedMs / 1000.0, 1)).ToString([Globalization.CultureInfo]::InvariantCulture) + 's'
            $ptSettle = 'settle p50 ' + [string]$lt.settleP50Ms + 'ms · ' + [string]$lt.errors + ' err · ' + [string]$lt.warnings + ' warn'
        }
        if ($null -ne $SimsData.offlineTests -and [bool]$SimsData.offlineTests.available) {
            $otVerdict = [string]$SimsData.offlineTests.verdict
            $pCnt = [int]$SimsData.offlineTests.pass; $fCnt = [int]$SimsData.offlineTests.fail
            if ($pCnt -eq 0 -and $fCnt -eq 0) {
                $sNames = @($SimsData.offlineTests.suites | ForEach-Object { [string]$_.name } | Where-Object { $_ }) -join ', '
                $otSub = [string]$SimsData.offlineTests.suiteCount + ' suite' + $(if ($sNames) { ' (' + $sNames + ')' } else { '' }) + ' · exit OK (no per-case counts)'
            } else {
                $otSub = [string]$SimsData.offlineTests.suiteCount + ' suite(s) · ' + [string]$pCnt + ' pass / ' + [string]$fCnt + ' fail'
            }
        }
    }
    $html = '<section class="panel" id="panel-sims" role="tabpanel" aria-labelledby="tab-sims" hidden><div class="stack">'
    $html += '<section class="world-kpis">'
    $html += '<article class="card kpi"><div class="label">OFFLINE SIM LABS</div><div class="big">' + [string]$ready + ' / ' + [string]$total + '</div><div class="sub">Unity-free · ' + [string]$running + ' running now</div></article>'
    $html += '<article class="card kpi"><div class="label">RECENT SIM VERDICTS</div><div class="big">' + [string]$pass + ' pass · ' + [string]$fail + ' fail</div><div class="sub">Per-lab lock prevents overlapping runs</div></article>'
    $html += '<article class="card kpi"><div class="label">LATEST PLAYTEST JOIN</div><div class="big">' + (ConvertTo-OrchUsageHtmlText $ptJoin) + '</div><div class="sub">' + (ConvertTo-OrchUsageHtmlText $ptSettle) + '</div></article>'
    $html += '<article class="card kpi"><div class="label">OFFLINE-TESTS GATE</div><div class="big">' + (ConvertTo-OrchUsageHtmlText $otVerdict) + '</div><div class="sub">' + (ConvertTo-OrchUsageHtmlText $otSub) + '</div></article>'
    $html += '</section>'

    # Card 1: Filterable Simulation Matrix
    $html += '<section class="card"><div class="card-head"><span>Offline Simulation &amp; Gate Matrix</span><span id="sim-action-status" class="world-status" role="status" aria-live="polite"></span></div>'
    $html += '<div class="sim-filters" id="sim-filters" role="group" aria-label="Simulation categories"></div>'
    $html += '<div class="table-scroll"><table id="sim-matrix-table"></table></div></section>'

    # Card 2: Playtest Load & Settle Sparklines + Recent Runs
    $html += '<section class="card"><div class="card-head"><span>Playtest Soak Trends (artifacts/playtest/ledger.md)</span><span id="playtest-trend-meta"></span></div>'
    $html += '<div class="spark-grid" id="playtest-sparks"></div>'
    $html += '<div class="table-scroll"><table id="playtest-ledger-table"></table></div></section>'

    # Card 3: Simulation History Ledger
    $html += '<section class="card"><div class="card-head"><span>Simulation Run History</span><span>artifacts/orch/control/sim-history.jsonl</span></div><div class="table-scroll"><table id="sim-history-table"></table></div></section>'
    $html += '</div></section>'
    return $html
}
