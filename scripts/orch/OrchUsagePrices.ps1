# OrchUsagePrices.ps1 - price and settings files. Prices are dollars per million tokens.
# The legacy T9 file ({ "deepseek": { "input": ..., "cacheRead": ..., "output": ... } })
# is still accepted; cache write falls back to the input rate, as T9 billed it.

function ConvertTo-OrchUsagePrice {
    param($Node)
    if ($null -eq $Node) { return $null }
    $has = @{}
    foreach ($name in @('input', 'output', 'cacheWrite', 'cacheRead')) {
        $has[$name] = ($null -ne $Node.PSObject.Properties[$name])
    }
    if (-not $has.input) { return $null }
    $in = [double]0; $out = [double]0; $cw = [double]0; $cr = [double]0
    $ok = [double]::TryParse([string]$Node.input, [Globalization.NumberStyles]::Float,
        [Globalization.CultureInfo]::InvariantCulture, [ref]$in)
    if (-not $ok) { return $null }
    if ($has.output) { $null = [double]::TryParse([string]$Node.output, [Globalization.NumberStyles]::Float, [Globalization.CultureInfo]::InvariantCulture, [ref]$out) }
    if ($has.cacheWrite) { $null = [double]::TryParse([string]$Node.cacheWrite, [Globalization.NumberStyles]::Float, [Globalization.CultureInfo]::InvariantCulture, [ref]$cw) }
    else { $cw = $in }
    if ($has.cacheRead) { $null = [double]::TryParse([string]$Node.cacheRead, [Globalization.NumberStyles]::Float, [Globalization.CultureInfo]::InvariantCulture, [ref]$cr) }
    return [pscustomobject]@{ input = $in; output = $out; cacheWrite = $cw; cacheRead = $cr }
}

function Read-OrchUsagePrices {
    param([string] $Root)
    $path = Get-OrchUsagePricesPath $Root
    if (-not [IO.File]::Exists($path)) { return $null }
    try {
        $obj = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop
        if ($null -eq $obj) { return $null }
        $claude = @{}
        $claudeDefault = $null
        $deepseek = $null
        if ($null -ne $obj.PSObject.Properties['claude']) {
            $c = $obj.claude
            if ($null -ne $c.PSObject.Properties['models']) {
                foreach ($p in @($c.models.PSObject.Properties)) {
                    $price = ConvertTo-OrchUsagePrice $p.Value
                    if ($null -ne $price) { $claude[[string]$p.Name] = $price }
                }
            }
            if ($null -ne $c.PSObject.Properties['default']) {
                $claudeDefault = ConvertTo-OrchUsagePrice $c.default
            } elseif ($null -eq $claudeDefault -and $null -ne $c.PSObject.Properties['input']) {
                $claudeDefault = ConvertTo-OrchUsagePrice $c
            }
        }
        if ($null -ne $obj.PSObject.Properties['deepseek']) {
            $d = $obj.deepseek
            if ($null -ne $d.PSObject.Properties['models']) {
                # DeepSeek events do not record a model; a models map still answers the
                # provider as a whole only when exactly one entry exists.
                $only = @($d.models.PSObject.Properties)
                if ($only.Count -eq 1) { $deepseek = ConvertTo-OrchUsagePrice $only[0].Value }
            } else {
                $deepseek = ConvertTo-OrchUsagePrice $d
            }
        }
        return [pscustomobject]@{ claude = $claude; claudeDefault = $claudeDefault; deepseek = $deepseek }
    } catch { return $null }
}

function Read-OrchUsageSettings {
    param([string] $Root)
    $result = [pscustomobject]@{ path = ''; exists = $false; dailyBudgetUsd = $null }
    $override = Get-OrchUsageOverride $Root 'ORCH_TEST_USAGE_SETTINGS'
    if ($null -ne $override) { $path = [IO.Path]::GetFullPath($override) }
    else { $path = Join-Path (Join-Path $Root 'usage') 'settings.json' }
    $result.path = $path
    if (-not [IO.File]::Exists($path)) { return $result }
    $result.exists = $true
    try {
        $obj = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop
        if ($null -ne $obj -and $null -ne $obj.PSObject.Properties['dailyBudgetUsd']) {
            $budget = [double]0
            if ([double]::TryParse([string]$obj.dailyBudgetUsd, [Globalization.NumberStyles]::Float,
                [Globalization.CultureInfo]::InvariantCulture, [ref]$budget) -and $budget -gt 0) {
                $result.dailyBudgetUsd = $budget
            }
        }
    } catch { }
    return $result
}
