# OrchServe.ps1 - `orch serve`, the local control server for the ORCH / LAB page.
# Windows PowerShell 5.1 only. It serves the generated page and a small fixed JSON API.
# SAFETY 1: the only listener prefix is http://127.0.0.1:<port>/ - never +, * or a LAN address.
# SAFETY 4: this file never starts the editor, kills a process or deletes a file.

function New-OrchServeToken {
    $bytes = New-Object byte[] 32
    $rng = [Security.Cryptography.RandomNumberGenerator]::Create()
    try { $rng.GetBytes($bytes) } finally { $rng.Dispose() }
    return ([BitConverter]::ToString($bytes)).Replace('-', '').ToLowerInvariant()
}

function New-OrchServeListener {
    param([int] $Port)
    $listener = New-Object System.Net.HttpListener
    # Safety 1: built from the loopback literal. No caller can pass a host name in.
    $prefix = 'http://127.0.0.1:' + [string]$Port + '/'
    $listener.Prefixes.Add($prefix)
    return $listener
}

function Update-OrchServePage {
    param([string] $Root)
    $totals = Update-OrchUsage $Root
    $now = Get-OrchUsageNow $Root $totals 24
    $written = Write-OrchUsagePage $Root $totals $now '' 'session'
    Add-OrchUsageLog $Root ('serve page updated bytes=' + [string]$written.Bytes)
    return $written
}

function Invoke-OrchServeCommand {
    param([string[]] $Tokens, [string] $Root)
    $parsed = ConvertTo-OrchArgs $Tokens
    if (@($parsed.Positionals).Count -gt 0) { Throw-Orch 3 'usage: orch serve [-Port 8790]' }
    $port = 8790
    $raw = Get-OrchOpt $parsed 'port'
    if (-not [string]::IsNullOrWhiteSpace($raw)) {
        if (-not [int]::TryParse($raw, [ref]$port) -or $port -lt 1 -or $port -gt 65535) {
            Throw-Orch 3 'usage: -Port must be 1..65535'
        }
    }
    $nowSeconds = 15
    $raw = Get-OrchOpt $parsed 'nowseconds'
    if (-not [string]::IsNullOrWhiteSpace($raw)) {
        if (-not [int]::TryParse($raw, [ref]$nowSeconds) -or $nowSeconds -lt 1) {
            Throw-Orch 3 'usage: -NowSeconds must be a positive integer'
        }
    }
    $totalsSeconds = 60
    $raw = Get-OrchOpt $parsed 'totalsseconds'
    if (-not [string]::IsNullOrWhiteSpace($raw)) {
        if (-not [int]::TryParse($raw, [ref]$totalsSeconds) -or $totalsSeconds -lt 1) {
            Throw-Orch 3 'usage: -TotalsSeconds must be a positive integer'
        }
    }
    # A fresh 32-byte hex token for every start. It is written into the served page and
    # required in X-Orch-Token on every POST.
    $script:OrchServeToken = New-OrchServeToken
    $script:OrchServePort = $port
    $script:OrchServeLastRefresh = [DateTime]::MinValue
    $listener = New-OrchServeListener -Port $port
    try {
        try { $listener.Start() }
        catch {
            Throw-Orch 4 ("serve: cannot listen on http://127.0.0.1:$port/ : " + $_.Exception.Message)
        }
        Add-OrchUsageLog $Root "serve start pid=$PID port=$port"
        $totals = $null
        try { $totals = Update-OrchUsage $Root } catch { Add-OrchUsageLog $Root ('serve totals error ' + $_.Exception.Message) }
        if ($null -eq $totals) { $totals = Update-OrchUsage $Root }
        try {
            $now = Get-OrchUsageNow $Root $totals 24
            $null = Write-OrchUsagePage $Root $totals $now '' 'session'
        } catch { Add-OrchUsageLog $Root ('serve page error ' + $_.Exception.Message) }
        $nextNow = [DateTime]::UtcNow.AddSeconds($nowSeconds)
        $nextTotals = [DateTime]::UtcNow.AddSeconds($totalsSeconds)
        $pending = $listener.GetContextAsync()
        while ($true) {
            $saw = $false
            try { $saw = $pending.Wait(250) }
            catch { break }
            if ($saw) {
                $context = $null
                try {
                    $context = $pending.Result
                    Invoke-OrchServeRequest -Context $context -Root $Root -Port $port
                } catch {
                    try { Write-OrchServeJson $context 500 ([ordered]@{ ok = $false; error = $_.Exception.Message }) } catch { }
                } finally {
                    if ($null -ne $context) { try { $context.Response.Close() } catch { } }
                }
                $pending = $listener.GetContextAsync()
            }
            if ([DateTime]::UtcNow -ge $nextTotals) {
                try { $totals = Update-OrchUsage $Root } catch { Add-OrchUsageLog $Root ('serve totals error ' + $_.Exception.Message) }
                $nextTotals = [DateTime]::UtcNow.AddSeconds($totalsSeconds)
            }
            if ([DateTime]::UtcNow -ge $nextNow) {
                try {
                    $now = Get-OrchUsageNow $Root $totals 24
                    $null = Write-OrchUsagePage $Root $totals $now '' 'session'
                } catch { Add-OrchUsageLog $Root ('serve page error ' + $_.Exception.Message) }
                $nextNow = [DateTime]::UtcNow.AddSeconds($nowSeconds)
            }
        }
    } finally {
        Add-OrchUsageLog $Root 'serve stop'
        try { $listener.Stop() } catch { }
        try { $listener.Close() } catch { }
    }
    return (New-OrchOutput 'serve: stopped' ([ordered]@{ stopped = $true }))
}
