# OrchBalanceRefresh.ps1 - due check, one-fetch lock, test seam and the background refresh.
# Windows PowerShell 5.1 only. It starts no process and never writes a key or request header.
# The real network function stays in OrchBalance.ps1; this helper may refuse it for a test root.

if (-not (Test-Path function:Test-OrchUnderTestState)) {
    . (Join-Path $PSScriptRoot 'OrchStore.ps1')
}

$script:OrchBalanceRefreshRoot = ''

function Write-OrchBalanceRefreshLog {
    param([string] $Root, [string] $Text)
    if (-not (Test-Path function:Add-OrchUsageLog)) { return }
    try { Add-OrchUsageLog $Root ('balance ' + $Text) } catch { }
}

function Get-OrchBalanceLockName {
    param([string] $Root)
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        $bytes = [Text.Encoding]::UTF8.GetBytes(([string]$Root).ToLowerInvariant())
        $hash = [BitConverter]::ToString($sha.ComputeHash($bytes)).Replace('-', '').Substring(0, 24)
    } finally { $sha.Dispose() }
    return ('Local\OrchBalanceRefresh-' + $hash)
}

function Enter-OrchBalanceRefreshLock {
    param([string] $Root, [int] $TimeoutMs = 0)
    $mutex = New-Object Threading.Mutex($false, (Get-OrchBalanceLockName $Root))
    $ok = $false
    try { $ok = $mutex.WaitOne($TimeoutMs) } catch [Threading.AbandonedMutexException] { $ok = $true }
    if (-not $ok) { $mutex.Dispose(); return $null }
    return $mutex
}

function Exit-OrchBalanceRefreshLock {
    param($Mutex)
    if ($null -eq $Mutex) { return }
    try { $Mutex.ReleaseMutex() } catch { }
    try { $Mutex.Dispose() } catch { }
}

# Strict test-state-only fetch seam. Production ignores every ORCH_TEST_BALANCE_* name,
# never reads a credential here, and never calls this branch. A test root with no explicit
# fake mode is refused so a suite cannot reach the real endpoint by accident.
function Get-OrchBalanceTestFetch {
    param([string] $Root)
    if (-not (Test-OrchUnderTestState $Root)) { return $null }
    $mode = [string]$env:ORCH_TEST_BALANCE_FETCH_MODE
    if ($mode -ne 'ok' -and $mode -ne 'fail') {
        return [pscustomobject]@{ ok = $false; error = 'test-state network disabled' }
    }
    $usage = Join-Path $Root 'usage'
    if (-not [IO.Directory]::Exists($usage)) { $null = [IO.Directory]::CreateDirectory($usage) }
    try {
        $line = (Get-OrchUtc) + "`n"
        [IO.File]::AppendAllText((Join-Path $usage 'balance-fake-fetch-count.txt'), $line,
            (New-Object Text.UTF8Encoding($false)))
    } catch { }
    $delay = 0
    if ([int]::TryParse([string]$env:ORCH_TEST_BALANCE_FETCH_DELAY_MS, [ref]$delay) -and $delay -gt 0) {
        Start-Sleep -Milliseconds $delay
    }
    if ($mode -eq 'fail') {
        $errorText = [string]$env:ORCH_TEST_BALANCE_FETCH_ERROR
        if ([string]::IsNullOrWhiteSpace($errorText)) { $errorText = 'HTTP 500' }
        return [pscustomobject]@{ ok = $false; error = $errorText }
    }
    $total = [string]$env:ORCH_TEST_BALANCE_FETCH_TOTAL
    if ([string]::IsNullOrWhiteSpace($total)) { $total = '0.00' }
    $granted = [string]$env:ORCH_TEST_BALANCE_FETCH_GRANTED
    if ([string]::IsNullOrWhiteSpace($granted)) { $granted = '0.00' }
    $topped = [string]$env:ORCH_TEST_BALANCE_FETCH_TOPPED
    if ([string]::IsNullOrWhiteSpace($topped)) { $topped = $total }
    return [pscustomobject]@{
        is_available = $true
        balance_infos = @([pscustomobject]@{
            currency = 'USD'; total_balance = $total; granted_balance = $granted; topped_up_balance = $topped
        })
    }
}

# A synthetic root reads only its explicit synthetic key. The production root reads the
# existing credentials helper, and only on the path that is about to make a real request.
function Get-OrchBalanceUpdateKey {
    param([string] $Root)
    if (Test-OrchUnderTestState $Root) { return [string]$env:ORCH_TEST_BALANCE_KEY }
    return (Get-OrchDeepSeekKey)
}

function Get-OrchBalanceLastAttemptUtc {
    param($Balance)
    if ($null -eq $Balance) { return [DateTime]::MinValue }
    $raw = $null
    if (Test-OrchBalanceField $Balance 'lastAttemptUtc') { $raw = Get-OrchBalanceField $Balance 'lastAttemptUtc' }
    if (($null -eq $raw -or [string]::IsNullOrWhiteSpace([string]$raw)) -and (Test-OrchBalanceField $Balance 'utc')) { $raw = Get-OrchBalanceField $Balance 'utc' }
    return (ConvertTo-OrchBalanceUtc $raw)
}

function Test-OrchBalanceDue {
    param($Previous, $Config, [switch] $Force)
    if ($Force) { return $true }
    if ($null -eq $Previous) { return $true }
    $last = Get-OrchBalanceLastAttemptUtc $Previous
    if ($last -eq [DateTime]::MinValue) { return $true }
    $age = ([DateTime]::UtcNow - $last).TotalSeconds
    return (-not ($age -ge 0 -and $age -lt [double]$Config.intervalSeconds))
}

function New-OrchBalanceAttemptRecord {
    param([string] $Status, [bool] $Ok, [string] $ErrorText, [string] $LastAttemptUtc, $Previous)
    $lastSuccess = ''
    if ($null -ne $Previous) {
        if (Test-OrchBalanceField $Previous 'lastSuccessUtc') { $lastSuccess = [string](Get-OrchBalanceField $Previous 'lastSuccessUtc') }
        if ([string]::IsNullOrWhiteSpace($lastSuccess) -and (Test-OrchBalanceField $Previous 'utc')) {
            $lastSuccess = [string](Get-OrchBalanceField $Previous 'utc')
        }
    }
    $record = [ordered]@{
        utc = $lastSuccess; ok = $Ok; status = $Status; isAvailable = $null; currency = ''
        total = $null; granted = $null; toppedUp = $null; error = $ErrorText
        lastSuccessUtc = $lastSuccess; lastAttemptUtc = $LastAttemptUtc; lastAttemptStatus = $Status
    }
    if ($null -ne $Previous) { $record = Copy-OrchBalanceNumbers $Previous $record }
    return $record
}

function New-OrchBalanceSuccessRecord {
    param($Snapshot, [string] $Utc)
    return [ordered]@{
        utc = $Utc; ok = $true; status = 'ok'; isAvailable = [bool]$Snapshot.isAvailable
        currency = [string]$Snapshot.currency; total = $Snapshot.total; granted = $Snapshot.granted
        toppedUp = $Snapshot.toppedUp; error = ''
        lastSuccessUtc = $Utc; lastAttemptUtc = $Utc; lastAttemptStatus = 'ok'
    }
}

function Update-OrchDeepSeekBalance {
    param([string] $Root, [switch] $Force)
    $lock = $null
    $previous = $null
    try {
        $config = Read-OrchBalanceConfig $Root
        if (-not [bool]$config.enabled) {
            return [pscustomobject]@{ fetched = $false; status = 'disabled'; balance = (Read-OrchBalanceFile $Root) }
        }
        $timeout = 0
        if ($Force) { $timeout = 15000 }
        $lock = Enter-OrchBalanceRefreshLock -Root $Root -TimeoutMs $timeout
        if ($null -eq $lock) {
            return [pscustomobject]@{ fetched = $false; status = 'busy'; balance = (Read-OrchBalanceFile $Root) }
        }
        # Re-read under the lock so a concurrent config/record change is honoured and only
        # one process can move a due balance attempt into a fetch.
        $config = Read-OrchBalanceConfig $Root
        if (-not [bool]$config.enabled) {
            return [pscustomobject]@{ fetched = $false; status = 'disabled'; balance = (Read-OrchBalanceFile $Root) }
        }
        $previous = Read-OrchBalanceFile $Root
        if (-not (Test-OrchBalanceDue -Previous $previous -Config $config -Force:$Force)) {
            return [pscustomobject]@{ fetched = $false; status = 'not-due'; balance = $previous }
        }
        $script:OrchBalanceRefreshRoot = $Root
        $attemptUtc = Get-OrchUtc
        Write-OrchBalanceRefreshLog $Root ('fetch attempt utc=' + $attemptUtc)
        $key = Get-OrchBalanceUpdateKey $Root
        if ([string]::IsNullOrWhiteSpace($key)) {
            $noKey = New-OrchBalanceAttemptRecord -Status 'no-key' -Ok $false -ErrorText 'no API key' -LastAttemptUtc $attemptUtc -Previous $previous
            Write-OrchBalanceFile $Root $noKey
            Write-OrchBalanceRefreshLog $Root ('fetch skipped status=no-key utc=' + $attemptUtc)
            return [pscustomobject]@{ fetched = $false; status = 'no-key'; balance = [pscustomobject]$noKey }
        }
        $fetch = $null; $fetchError = ''
        try { $fetch = Invoke-OrchBalanceFetch -Key $key }
        catch {
            $message = [string]$_.Exception.Message
            if ($message -match '^HTTP\s+(\d{3})$') { $fetchError = 'HTTP ' + $matches[1] }
            else { $fetchError = 'request failed' }
        }
        $finishedUtc = Get-OrchUtc
        if ($null -eq $fetch) {
            if ([string]::IsNullOrWhiteSpace($fetchError)) { $fetchError = 'request failed' }
        } elseif ($null -ne $fetch.PSObject.Properties['ok'] -and -not [bool]$fetch.ok) {
            $fetchError = Get-OrchBalanceSafeError ([string]$fetch.error)
        } else {
            $snapshot = ConvertTo-OrchBalanceSnapshot $fetch
            if ([bool]$snapshot.ok) {
                $good = New-OrchBalanceSuccessRecord -Snapshot $snapshot -Utc $finishedUtc
                Write-OrchBalanceFile $Root $good
                Add-OrchBalanceHistory $Root ([pscustomobject]$good)
                Write-OrchBalanceRefreshLog $Root ('fetch ok utc=' + $finishedUtc + ' total=' + [string]$good.total + ' granted=' + [string]$good.granted + ' toppedUp=' + [string]$good.toppedUp)
                return [pscustomobject]@{ fetched = $true; status = 'ok'; balance = [pscustomobject]$good }
            }
            $fetchError = Get-OrchBalanceSafeError ([string]$snapshot.error)
        }
        if ([string]::IsNullOrWhiteSpace($fetchError)) { $fetchError = 'request failed' }
        $failed = New-OrchBalanceAttemptRecord -Status 'error' -Ok $false -ErrorText $fetchError -LastAttemptUtc $finishedUtc -Previous $previous
        Write-OrchBalanceFile $Root $failed
        Write-OrchBalanceRefreshLog $Root ('fetch failed utc=' + $finishedUtc + ' status=error error=' + $fetchError)
        return [pscustomobject]@{ fetched = $true; status = 'error'; balance = [pscustomobject]$failed }
    } catch {
        Write-OrchBalanceRefreshLog $Root 'refresh internal error'
        return [pscustomobject]@{ fetched = $false; status = 'error'; balance = $(if ($null -ne $previous) { $previous } else { Read-OrchBalanceFile $Root }) }
    } finally {
        $script:OrchBalanceRefreshRoot = ''
        Exit-OrchBalanceRefreshLock $lock
    }
}
