# OrchSummaryWatch.ps1 - the always-on pass. One request at a time, no fallback.
# Windows PowerShell 5.1 only. Writes only under artifacts\orch\summaries.

if (-not (Test-Path function:New-OrchChatSummary)) { . (Join-Path $PSScriptRoot 'OrchSummary.ps1') }

function Test-OrchSummaryLocalReady {
    param([string] $Root)
    try { $version = Invoke-OrchOllamaRequest -Method GET -Path '/api/version' -TimeoutSec 10 -Root $Root }
    catch { return [pscustomobject]@{ ok = $false; reason = ('local route down: ' + $_.Exception.Message) } }
    if (-not $version.ok) {
        $err = [string]$version.error
        if ([string]::IsNullOrWhiteSpace($err)) { $err = 'not reachable' }
        return [pscustomobject]@{ ok = $false; reason = ('local route down: ' + $err) }
    }
    $fleetPath = Join-Path $Root 'fleet\state.json'
    if ([IO.File]::Exists($fleetPath)) {
        try {
            $fs = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($fleetPath, [Text.Encoding]::UTF8)) -ErrorAction Stop
            foreach ($job in @($fs.jobs)) {
                if ([string]$job.state -ne 'running') { continue }
                $kind = ([string]$job.kind).ToLowerInvariant()
                $provider = ([string]$job.routeProvider).ToLowerInvariant()
                if ($kind -eq 'ollama' -or $kind -eq 'local' -or $provider -eq 'ollama') {
                    return [pscustomobject]@{ ok = $false; reason = ('local route busy: fleet job ' + [string]$job.id + ' is running') }
                }
            }
        } catch { }
    }
    return [pscustomobject]@{ ok = $true; reason = '' }
}

function Enter-OrchSummaryWatchLock {
    param([string] $Root)
    $dir = Get-OrchSummaryRoot $Root
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    try {
        return [IO.File]::Open((Join-Path $dir 'watch.lock'), [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
    } catch { return $null }
}

function Test-OrchChatSummaryChanged {
    param([string] $Root, $Row, $Facts, $Record)
    $cursor = $null
    if ($null -ne $Record -and $null -ne $Record.PSObject.Properties['cursor']) { $cursor = $Record.cursor }
    $new = Get-OrchChatSummaryNewLines -Root $Root -Row $Row -Cursor $cursor
    $hash = Get-OrchChatFactHash $Facts
    $oldHash = ''
    if ($null -ne $Record -and $null -ne $Record.PSObject.Properties['factHash']) { $oldHash = [string]$Record.factHash }
    return [pscustomobject]@{
        Changed = ($new.Changed -or $null -eq $Record -or $oldHash -ne $hash); New = $new; Hash = $hash
    }
}

function Invoke-OrchSummaryWatchPass {
    param([string] $Root)
    $existing = Read-OrchSummaryWatch $Root
    $pass = [int]$existing.pass + 1
    $lock = Enter-OrchSummaryWatchLock $Root
    if ($null -eq $lock) {
        return (Write-OrchSummaryWatch -Root $Root -Pass $pass -ChatsDone 0 -Rejected 0 -LastError 'busy: another summary pass is running')
    }
    try {
        $ready = Test-OrchSummaryLocalReady $Root
        if (-not $ready.ok) {
            return (Write-OrchSummaryWatch -Root $Root -Pass $pass -ChatsDone 0 -Rejected 0 -LastError ([string]$ready.reason))
        }
        try { $rows = @(Get-OrchChatRows -StateRoot $Root -NoWriteCache) }
        catch {
            return (Write-OrchSummaryWatch -Root $Root -Pass $pass -ChatsDone 0 -Rejected 0 -LastError ('row read failed: ' + $_.Exception.Message))
        }
        $done = 0; $rejected = 0; $errors = @()
        foreach ($row in @($rows)) {
            $name = [string]$row.name
            if ([string]::IsNullOrWhiteSpace($name)) { continue }
            $record = Read-OrchChatSummaryRecord $Root $name
            try { $facts = @(Get-OrchChatFacts -Name $name -Root $Root -Rows $rows -NoWriteCache) } catch { $errors += ($name + ': ' + $_.Exception.Message); continue }
            if (@($facts).Count -eq 0) { continue }
            $change = Test-OrchChatSummaryChanged -Root $Root -Row $row -Facts $facts -Record $record
            if (-not $change.Changed) { continue }
            $result = New-OrchChatSummary -Name $name -Root $Root -NoWriteCache -Force
            if ($result.skipped) { continue }
            if ($result.ok) {
                $done++
                if (-not $result.grounded) { $rejected++ }
            } else {
                $errors += ($name + ': ' + [string]$result.error)
            }
        }
        $lastError = ''
        if (@($errors).Count -gt 0) { $lastError = (@($errors) -join ' | ') }
        return (Write-OrchSummaryWatch -Root $Root -Pass $pass -ChatsDone $done -Rejected $rejected -LastError $lastError)
    } finally {
        try { $lock.Dispose() } catch { }
    }
}

function Invoke-OrchSummaryWatchCommand {
    param($Parsed, [string] $Root)
    $interval = 180
    $raw = Get-OrchOpt $Parsed 'intervalsec'
    if (-not [string]::IsNullOrWhiteSpace($raw)) {
        if (-not [int]::TryParse($raw, [ref]$interval) -or $interval -lt 1) { Throw-Orch 3 'summary: -IntervalSec must be a positive integer' }
    }
    $once = $Parsed.Options.ContainsKey('once')
    if ($once) {
        $watch = Invoke-OrchSummaryWatchPass $Root
        $text = @(('summary watch pass=' + [string]$watch.pass + ' chatsDone=' + [string]$watch.chatsDone +
            ' rejected=' + [string]$watch.rejected + ' lastError=' + [string]$watch.lastError), ('watch: ' + [string]$watch.at))
        return (New-OrchOutput $text $watch)
    }
    while ($true) {
        $watch = Invoke-OrchSummaryWatchPass $Root
        [Console]::Out.WriteLine('summary watch pass=' + [string]$watch.pass + ' chatsDone=' + [string]$watch.chatsDone +
            ' rejected=' + [string]$watch.rejected + ' lastError=' + [string]$watch.lastError)
        Start-Sleep -Seconds $interval
    }
}
