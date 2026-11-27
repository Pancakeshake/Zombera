# Testing tab: the passive model benchmark card (model x work kind -> keep rate, tries, tokens).
# Reads artifacts/orch/model-bench.json, written by scripts/orch/model_bench.py; never computes anything itself.

function Format-OrchModelBenchValue {
    param($Value, [string] $Kind)
    if ($null -eq $Value) { return '&mdash;' }
    $inv = [Globalization.CultureInfo]::InvariantCulture
    switch ($Kind) {
        'pct' { return ([double]$Value * 100).ToString('0', $inv) + '%' }
        'num' { return ([double]$Value).ToString('0.##', $inv) }
        'tok' { return ([double]$Value / 1e6).ToString('0.#', $inv) + 'M' }
        default { return Get-OrchUsageBenchmarkText ([string]$Value) 40 }
    }
}

function Get-OrchUsageModelBenchCardHtml {
    param([string] $Path = (Join-Path $PSScriptRoot '..\..\artifacts\orch\model-bench.json'))
    $html = '<section class="card benchmark-card" id="model-bench-card"><div class="card-head"><div class="benchmark-card-heading"><span>Model benchmark &middot; passive</span><span class="benchmark-read-only">Read-only</span></div></div>'
    $report = $null
    try { $report = Get-Content -LiteralPath $Path -Raw -Encoding UTF8 | ConvertFrom-Json } catch { $report = $null }
    if ($null -eq $report) { return $html + '<div class="empty">No report yet: run python scripts/orch/model_bench.py</div></section>' }
    $html += '<p class="note">' + (Get-OrchUsageBenchmarkText ([string]$report.generatedUtc) 40) + ' UTC &middot; ' + [string]$report.wbRounds + ' WB rounds, ' + [string]$report.bridgeRuns + ' bridge runs. Keep = P3 merge (WB) or a Work-Task commit trailer; untagged runs have no keep. Italic rows have fewer than 5 judged tries. Inferred = share attributed from launches, slot windows or brief text rather than a stamp.</p>'
    $html += '<div class="table-scroll"><table class="benchmarks-table"><thead><tr><th>Model</th><th>Work kind</th><th>Tries</th><th>Kept</th><th>Keep</th><th>Tries/keep</th><th>Tokens/keep</th><th>Clean exit</th><th>Scope fault</th><th>Inferred</th></tr></thead><tbody>'
    foreach ($c in @($report.cells)) {
        $style = if ($c.thin) { ' style="font-style:italic;opacity:.75"' } else { '' }
        $html += '<tr' + $style + '><td>' + (Format-OrchModelBenchValue $c.model) + '</td><td>' + (Format-OrchModelBenchValue $c.kind) +
            '</td><td class="num">' + [string]$c.tries + '</td><td class="num">' + [string]$c.kept + '/' + [string]$c.judged +
            '</td><td class="num">' + (Format-OrchModelBenchValue $c.keepRate 'pct') + '</td><td class="num">' + (Format-OrchModelBenchValue $c.triesPerKeep 'num') +
            '</td><td class="num">' + (Format-OrchModelBenchValue $c.tokensPerKeep 'tok') + '</td><td class="num">' + (Format-OrchModelBenchValue $c.finishedRate 'pct') +
            '</td><td class="num">' + (Format-OrchModelBenchValue $c.scopeFaultRate 'pct') + '</td><td class="num">' + (Format-OrchModelBenchValue $c.inferredShare 'pct') + '</td></tr>'
    }
    return $html + '</tbody></table></div></section>'
}
