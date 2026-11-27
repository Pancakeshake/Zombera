# OrchSummaryTrial.ps1 - run summariser + check over a fixture set with truth.json files.
# Windows PowerShell 5.1 only. Read-only: the trial writes no file.

if (-not (Test-Path function:New-OrchChatSummary)) { . (Join-Path $PSScriptRoot 'OrchSummary.ps1') }

function ConvertTo-OrchSummaryFixtureFacts {
    param($Raw, [string] $Source)
    $facts = @()
    foreach ($item in @($Raw)) {
        if ($null -eq $item) { continue }
        if ($item -is [string]) {
            $facts += [pscustomobject][ordered]@{ kind = 'fixture'; text = [string]$item; status = ''; source = $Source }
        } else {
            $kind = 'fixture'; $text = ''; $status = ''; $src = $Source
            if ($null -ne $item.PSObject.Properties['kind']) { $kind = [string]$item.kind }
            if ($null -ne $item.PSObject.Properties['text']) { $text = [string]$item.text }
            if ($null -ne $item.PSObject.Properties['status']) { $status = [string]$item.status }
            if ($null -ne $item.PSObject.Properties['source']) { $src = [string]$item.source }
            $facts += [pscustomobject][ordered]@{ kind = $kind; text = $text; status = $status; source = $src }
        }
    }
    return @($facts)
}

function Invoke-OrchSummaryTrial {
    param([string] $Fixtures, [string] $Root = '', [int] $TimeoutSec = 300)
    if ([string]::IsNullOrWhiteSpace($Root)) { $Root = Get-OrchDefaultRoot }
    if ([string]::IsNullOrWhiteSpace($Fixtures) -or -not [IO.Directory]::Exists($Fixtures)) {
        return [pscustomobject]@{ ok = $false; error = "summary: fixtures folder not found: $Fixtures"; results = @(); totals = $null }
    }
    $table = Read-OrchSummaryRouteTable $Root
    $config = Get-OrchSummaryConfig $Root
    $keepAlive = [string]$config.keepAlive
    if ([string]::IsNullOrWhiteSpace($keepAlive)) { $keepAlive = '30m' }
    $results = @()
    foreach ($dir in @(Get-ChildItem -LiteralPath $Fixtures -Directory -ErrorAction SilentlyContinue | Sort-Object Name)) {
        $truthPath = Join-Path $dir.FullName 'truth.json'
        if (-not [IO.File]::Exists($truthPath)) { continue }
        $truth = $null
        try { $truth = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($truthPath, [Text.Encoding]::UTF8)) -ErrorAction Stop }
        catch { continue }
        if ($null -eq $truth) { continue }
        $name = ''
        if ($null -ne $truth.PSObject.Properties['chat']) { $name = [string]$truth.chat }
        if ([string]::IsNullOrWhiteSpace($name) -and $null -ne $truth.PSObject.Properties['name']) { $name = [string]$truth.name }
        if ([string]::IsNullOrWhiteSpace($name)) { $name = [string]$dir.Name }
        $factsPath = Join-Path $dir.FullName 'facts.json'
        $facts = @()
        if ([IO.File]::Exists($factsPath)) {
            try { $rawFacts = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($factsPath, [Text.Encoding]::UTF8)) -ErrorAction Stop }
            catch { $rawFacts = @() }
            $facts = @(ConvertTo-OrchSummaryFixtureFacts $rawFacts ('fixture:' + [string]$dir.Name))
        }
        if (@($facts).Count -eq 0) { $facts = @(Get-OrchChatFacts -Name $name -Root $Root) }
        $inputPath = Join-Path $dir.FullName 'input.txt'
        $input = ''
        if ([IO.File]::Exists($inputPath)) { $input = [IO.File]::ReadAllText($inputPath, [Text.Encoding]::UTF8) }
        $prompt = New-OrchSummaryPrompt -Facts $facts -Lines @($input -split "`r?`n") -MaxChars ([int]$table.maxPromptChars)
        $route = Resolve-OrchInferenceRoute -TaskType 'chat-summary' -PromptChars $prompt.Text.Length -Root $Root -Table $table
        $status = Get-OrchSummaryOverallStatus $facts
        $truthStatus = ''
        if ($null -ne $truth.PSObject.Properties['status']) { $truthStatus = ConvertTo-OrchSummaryStatusWord ([string]$truth.status) }
        $statusMismatch = ($truthStatus -ne '' -and $truthStatus -ne $status)
        $row = [ordered]@{
            fixture = $name; grounded = $false; rejected = @(); summary = ''; status = $status
            truthStatus = $truthStatus; statusMismatch = $statusMismatch; caughtByCheck = $false
            keyFacts = @(); missingKeyFacts = @(); ms = 0; error = ''
        }
        if ([string]$route.provider -ne 'ollama') {
            $row.error = 'local route unavailable: ' + [string]$route.reason
            $results += [pscustomobject]$row
            continue
        }
        $model = [string]$route.model
        if ([string]::IsNullOrWhiteSpace($model)) { $model = [string]$table.local.model }
        $call = Invoke-OrchChatSummaryModel -Root $Root -Model $model -KeepAlive $keepAlive -System $prompt.System -User $prompt.User -TimeoutSec $TimeoutSec
        $row.ms = [long]$call.ms
        if (-not $call.ok) {
            $row.error = [string]$call.error
            $results += [pscustomobject]$row
            continue
        }
        $check = Get-OrchSummaryGrounding -Summary $call.reply -Facts $facts -Input $input -Names @($name)
        $row.summary = [string]$call.reply
        $row.grounded = [bool]$check.ok
        $row.rejected = @($check.rejected)
        $row.caughtByCheck = (-not $check.ok)
        $keyFacts = @()
        if ($null -ne $truth.PSObject.Properties['keyFacts']) { $keyFacts = @($truth.keyFacts | ForEach-Object { [string]$_ }) }
        $row.keyFacts = @($keyFacts)
        $missing = @()
        foreach ($k in $keyFacts) {
            if ([string]::IsNullOrWhiteSpace($k)) { continue }
            if (([string]$call.reply).IndexOf($k, [StringComparison]::OrdinalIgnoreCase) -lt 0) { $missing += $k }
        }
        $row.missingKeyFacts = @($missing)
        $results += [pscustomobject]$row
    }
    $total = @($results).Count
    $grounded = @($results | Where-Object { $_.grounded }).Count
    $wrong = @($results | Where-Object { $_.statusMismatch }).Count
    $caught = @($results | Where-Object { $_.caughtByCheck }).Count
    $pct = 0.0
    if ($total -gt 0) { $pct = [math]::Round((100.0 * $grounded) / $total, 1) }
    $totals = [pscustomobject]@{
        fixtures = $total; grounded = $grounded; groundedPct = $pct
        wrongStatus = $wrong; caughtByCheck = $caught
        errors = @($results | Where-Object { -not [string]::IsNullOrWhiteSpace([string]$_.error) }).Count
    }
    return [pscustomobject]@{ ok = $true; error = ''; results = @($results); totals = $totals }
}
