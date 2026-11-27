# OrchUsagePageBalance.ps1 - the DeepSeek topped-up balance tile, rendered from local state.
# Windows PowerShell 5.1 only. No network and no external URL is ever put on the page.

. (Join-Path $PSScriptRoot 'OrchBalance.ps1')
. (Join-Path $PSScriptRoot 'OrchFx.ps1')

function ConvertTo-OrchBalanceHtmlText {
    param($Value)
    if ($null -eq $Value) { return '' }
    return ([string]$Value).Replace('&', '&amp;').Replace('<', '&lt;').Replace('>', '&gt;').Replace('"', '&quot;')
}

function Format-OrchBalanceTileMoney {
    param($Value)
    if ($null -eq $Value -or [string]::IsNullOrWhiteSpace([string]$Value)) { return '-' }
    $number = 0.0
    if (-not [double]::TryParse([string]$Value, [Globalization.NumberStyles]::Float,
        [Globalization.CultureInfo]::InvariantCulture, [ref]$number)) { return '-' }
    return '$' + $number.ToString('0.00', [Globalization.CultureInfo]::InvariantCulture)
}

function Test-OrchBalanceTileField {
    param($Object, [string] $Name)
    if ($null -eq $Object) { return $false }
    if ($Object -is [System.Collections.IDictionary]) { return $Object.Contains($Name) }
    return ($null -ne $Object.PSObject.Properties[$Name])
}

function Get-OrchBalanceTileField {
    param($Object, [string] $Name)
    if (-not (Test-OrchBalanceTileField $Object $Name)) { return $null }
    if ($Object -is [System.Collections.IDictionary]) { return $Object[$Name] }
    return $Object.$Name
}

function Get-OrchUsageBalanceTileHtml {
    param($View)
    $balance = $null
    if ($null -ne $View) {
        if ($View -is [System.Collections.IDictionary]) {
            if ($View.Contains('balance')) { $balance = $View['balance'] }
            elseif ($View.Contains('spend') -or $View.Contains('total') -or $View.Contains('toppedUp')) { $balance = $View }
        } elseif ($null -ne $View.PSObject.Properties['balance']) { $balance = $View.balance }
        elseif ($null -ne $View.PSObject.Properties['spend'] -or $null -ne $View.PSObject.Properties['total'] -or
            $null -ne $View.PSObject.Properties['toppedUp']) { $balance = $View }
    }
    $ok = $false; $available = $false; $stale = $true; $status = 'no-data'; $error = ''
    $total = $null; $granted = $null; $toppedUp = $null; $ageText = 'unknown'; $currency = ''
    $hour = $null; $today = $null; $week = $null; $totalCost = $null; $ageSeconds = $null
    $fx = Get-OrchBalanceTileField $View 'fx'
    if ($null -ne $balance) {
        $ok = [bool](Get-OrchBalanceTileField $balance 'ok')
        $available = [bool](Get-OrchBalanceTileField $balance 'available')
        $status = [string](Get-OrchBalanceTileField $balance 'status')
        if ([string]::IsNullOrWhiteSpace($status)) { $status = 'no-data' }
        $error = [string](Get-OrchBalanceTileField $balance 'error')
        $total = Get-OrchBalanceTileField $balance 'total'
        $granted = Get-OrchBalanceTileField $balance 'granted'
        $toppedUp = Get-OrchBalanceTileField $balance 'toppedUp'
        $currency = [string](Get-OrchBalanceTileField $balance 'currency')
        if (-not $available -and $null -ne $total) { $available = $true }
        if (Test-OrchBalanceTileField $balance 'ageSeconds') {
            $ageSeconds = Get-OrchBalanceTileField $balance 'ageSeconds'
            if ($null -ne $ageSeconds) { $ageText = (Get-OrchBalanceAgeText $ageSeconds) }
        } elseif (Test-OrchBalanceTileField $balance 'utc') {
            $when = ConvertTo-OrchBalanceUtc (Get-OrchBalanceTileField $balance 'utc')
            if ($when -ne [DateTime]::MinValue) {
                $ageSeconds = [math]::Round(([DateTime]::UtcNow - $when).TotalSeconds, 0)
                $ageText = (Get-OrchBalanceAgeText $ageSeconds)
            }
        }
        if (Test-OrchBalanceTileField $balance 'stale') { $stale = [bool](Get-OrchBalanceTileField $balance 'stale') }
        else { $stale = ((-not $ok) -or ($null -ne $ageSeconds -and [double]$ageSeconds -gt 900)) }
        $spend = Get-OrchBalanceTileField $balance 'spend'
        if ($null -ne $spend -and $available) {
            $hour = Get-OrchBalanceTileField $spend 'lastHour'
            $today = Get-OrchBalanceTileField $spend 'today'
            $week = Get-OrchBalanceTileField $spend 'last7Days'
            $totalCost = Get-OrchBalanceTileField $spend 'totalCost'
        }
    }
    $staleText = ''
    if (-not $available) { $staleText = 'NO DATA' }
    elseif ($stale -or -not $ok) { $staleText = 'STALE' }
    $errorHtml = ''
    if (-not [string]::IsNullOrWhiteSpace($error)) {
        $errorHtml = '<div class="sub bad" id="balance-error">' + (ConvertTo-OrchBalanceHtmlText $error) + '</div>'
    }
    $staleHtml = ''
    if (-not [string]::IsNullOrWhiteSpace($staleText)) {
        $staleHtml = '<span class="pill stale" id="balance-stale">' + (ConvertTo-OrchBalanceHtmlText $staleText) + '</span>'
    }
    $main = '-'
    if ($available) { $main = Format-OrchFxMoney $toppedUp $fx '0.00' }
    $currencyText = ''
    if (-not [string]::IsNullOrWhiteSpace($currency)) { $currencyText = ' ' + (ConvertTo-OrchBalanceHtmlText $currency) }
    $totals = 'total ' + (Format-OrchFxMoney $total $fx '0.00') + ' · granted ' + (Format-OrchFxMoney $granted $fx '0.00')
    if ($available -and $currencyText -and $totals.IndexOf($currencyText.Trim(), [StringComparison]::OrdinalIgnoreCase) -lt 0) { $totals += $currencyText }
    $spendLine = 'spend 1h ' + (Format-OrchFxMoney $hour $fx '0.00') + ' · today ' + (Format-OrchFxMoney $today $fx '0.00') + ' · 7d ' + (Format-OrchFxMoney $week $fx '0.00')
    $costHtml = ''
    if ($null -ne $totalCost) {
        $costHtml = '<div class="sub" id="balance-cost">total cost ' + (Format-OrchFxMoney $totalCost $fx '0.00') + '</div>'
    }
    $fxLine = Format-OrchFxRateLine $fx
    $fxHtml = ''
    if (-not [string]::IsNullOrWhiteSpace($fxLine)) {
        $fxHtml = '<div class="sub" id="fx-rate">' + (ConvertTo-OrchBalanceHtmlText $fxLine) + '</div>'
    }
    $ageLine = 'as of ' + (ConvertTo-OrchBalanceHtmlText $ageText) + ' ago · ' + (ConvertTo-OrchBalanceHtmlText $status)
    $html = '<article class="card kpi" id="tile-balance" data-balance-status="' + (ConvertTo-OrchBalanceHtmlText $status) + '">'
    $html += '<div class="label">DEEPSEEK · TOPPED-UP BALANCE</div>'
    $html += '<div class="big">' + (ConvertTo-OrchBalanceHtmlText $main) + '</div>'
    $html += '<div class="sub">' + (ConvertTo-OrchBalanceHtmlText $totals) + '</div>'
    $html += '<div class="split" id="balance-spend">' + (ConvertTo-OrchBalanceHtmlText $spendLine) + '</div>'
    $html += $costHtml + $errorHtml + $fxHtml
    $html += '<div class="sub">' + $ageLine + ' ' + $staleHtml + '</div>'
    $html += '</article>'
    return $html
}
