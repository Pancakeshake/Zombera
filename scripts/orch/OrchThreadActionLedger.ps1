# OrchThreadActionLedger.ps1 - durable, per-reply action progress. Windows PowerShell 5.1.

function Get-OrchActionSha256 {
    param([string] $Text)
    $sha = [Security.Cryptography.SHA256]::Create()
    try { return ([BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($Text)))).Replace('-', '').ToLowerInvariant() }
    finally { $sha.Dispose() }
}

function Get-OrchThreadActionLedgerPath {
    param([string] $Root, [string] $SourceId)
    if ([string]::IsNullOrWhiteSpace($Root) -or [string]::IsNullOrWhiteSpace($SourceId)) { throw 'action ledger requires root and source id' }
    $rootFull = [IO.Path]::GetFullPath($Root).TrimEnd('\')
    $leaf = Get-OrchActionSha256 $SourceId
    $path = [IO.Path]::GetFullPath((Join-Path $rootFull ('threads\grandplan\action-ledgers\' + $leaf + '.json')))
    if (-not $path.StartsWith($rootFull + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'action ledger path escapes state root' }
    return $path
}

function Enter-OrchThreadActionLedgerMutex {
    param([string] $Path)
    $name = 'Local\OrchAction_' + (Get-OrchActionSha256 ($Path.ToLowerInvariant()))
    $mutex = New-Object System.Threading.Mutex -ArgumentList @($false, $name)
    try { $got = $mutex.WaitOne(15000) } catch [System.Threading.AbandonedMutexException] { $got = $true }
    if (-not $got) { $mutex.Dispose(); throw 'action ledger is busy' }
    return $mutex
}

function Exit-OrchThreadActionLedgerMutex {
    param($Mutex)
    if ($null -eq $Mutex) { return }
    try { $null = $Mutex.ReleaseMutex() } catch { }
    try { $Mutex.Dispose() } catch { }
}

function Test-OrchThreadActionLedgerSafe {
    param([string] $Root, [string] $Path)
    try {
        $rootFull = [IO.Path]::GetFullPath($Root).TrimEnd('\')
        $full = [IO.Path]::GetFullPath($Path)
        if (-not $full.StartsWith($rootFull + '\', [StringComparison]::OrdinalIgnoreCase)) { return $false }
        $volume = [IO.Path]::GetPathRoot($rootFull)
        $paths = @($volume)
        $rootCursor = $volume
        foreach ($part in @($rootFull.Substring($volume.Length).Trim('\').Split('\'))) {
            if ([string]::IsNullOrWhiteSpace($part)) { continue }
            $rootCursor = Join-Path $rootCursor $part
            $paths += $rootCursor
        }
        $cursor = $rootFull
        foreach ($part in @($full.Substring($rootFull.Length).TrimStart('\').Split('\'))) {
            if ([string]::IsNullOrWhiteSpace($part)) { continue }
            $cursor = Join-Path $cursor $part
            $paths += $cursor
        }
        $paths += ($full + '.bak')
        foreach ($p in $paths) {
            if ([IO.File]::Exists($p) -or [IO.Directory]::Exists($p)) {
                if (([IO.File]::GetAttributes($p) -band [IO.FileAttributes]::ReparsePoint) -ne 0) { return $false }
            }
        }
        return $true
    } catch { return $false }
}

function Get-OrchThreadActionPayloadFingerprint {
    param($Actions)
    $json = ConvertTo-Json -InputObject @($Actions) -Compress -Depth 10
    if ([Text.Encoding]::UTF8.GetByteCount($json) -gt 262144) { throw 'action payload exceeds ledger limit' }
    return (Get-OrchActionSha256 $json)
}

# Immutable image input context for a GrandPlan reply. Version 1 is the legacy
# text-only schema (no frozen input); version 2 carries the trusted original human
# message identity and the ordered upload IDs captured before the reply was written.
function New-OrchThreadActionInputContext {
    param([string] $ParentMessageId = '', [string] $ParentClientSendId = '',
        [string[]] $ImageIds = @(), [string] $Failure = '')
    $ids = @()
    foreach ($id in @($ImageIds)) {
        $value = [string]$id
        if ($value -cnotmatch '^[a-f0-9]{64}$') { throw 'action ledger image id is invalid' }
        if ($ids.Count -ge 4) { throw 'action ledger has too many image ids' }
        $ids += $value
    }
    if ($ids.Count -gt 0 -and ([string]::IsNullOrWhiteSpace($ParentMessageId) -or
        [string]::IsNullOrWhiteSpace($ParentClientSendId))) {
        throw 'action ledger image context requires a trusted parent'
    }
    $reason = [string]$Failure
    if ($reason.Length -gt 400) { throw 'action ledger input failure is too long' }
    if (-not [string]::IsNullOrWhiteSpace($reason) -and $ids.Count -gt 0) {
        throw 'action ledger image context cannot carry a failure and ids'
    }
    return [ordered]@{
        version = 1; parentMessageId = [string]$ParentMessageId
        parentClientSendId = [string]$ParentClientSendId; imageIds = @($ids); error = $reason
    }
}

function Get-OrchThreadActionInputFingerprint {
    param($Context)
    return (Get-OrchActionSha256 (ConvertTo-Json -InputObject $Context -Compress -Depth 6))
}

function Test-OrchThreadActionInputContext {
    param($Context)
    if ($null -eq $Context) { return $false }
    $keys = @('version', 'parentMessageId', 'parentClientSendId', 'imageIds', 'error')
    if ($Context -is [System.Collections.IDictionary]) {
        foreach ($key in $keys) { if (-not $Context.Contains($key)) { return $false } }
        $rawVersion = $Context['version']; $rawParent = $Context['parentMessageId']
        $rawClient = $Context['parentClientSendId']; $imageIds = $Context['imageIds']; $rawError = $Context['error']
    } else {
        foreach ($key in $keys) { if ($null -eq $Context.PSObject.Properties[$key]) { return $false } }
        $rawVersion = $Context.version; $rawParent = $Context.parentMessageId
        $rawClient = $Context.parentClientSendId; $imageIds = $Context.imageIds; $rawError = $Context.error
    }
    if ($rawVersion -isnot [int] -and $rawVersion -isnot [long] -and $rawVersion -isnot [double]) { return $false }
    if ([double]$rawVersion -ne 1) { return $false }
    if ($null -ne $rawParent -and $rawParent -isnot [string]) { return $false }
    if ($null -ne $rawClient -and $rawClient -isnot [string]) { return $false }
    if ($null -eq $imageIds -or $imageIds -is [string] -or $imageIds -isnot [System.Collections.IEnumerable]) { return $false }
    if ($null -ne $rawError -and $rawError -isnot [string]) { return $false }
    $parentId = [string]$rawParent; $clientId = [string]$rawClient; $errorText = [string]$rawError
    $ids = @($imageIds)
    if ($ids.Count -gt 4) { return $false }
    foreach ($id in $ids) {
        if ($id -isnot [string]) { return $false }
        if ([string]$id -cnotmatch '^[a-f0-9]{64}$') { return $false }
    }
    if ($ids.Count -gt 0 -and ([string]::IsNullOrWhiteSpace($parentId) -or [string]::IsNullOrWhiteSpace($clientId))) { return $false }
    if ($errorText.Length -gt 400) { return $false }
    if (-not [string]::IsNullOrWhiteSpace($errorText) -and $ids.Count -gt 0) { return $false }
    return $true
}

function New-OrchThreadActionLedgerRecord {
    param([string] $SourceId, $Actions, [bool] $Legacy, $LegacyVisibleIndices = @(), $InputContext = $null)
    if ($null -ne $InputContext -and -not (Test-OrchThreadActionInputContext $InputContext)) { throw 'action ledger input is invalid' }
    $fingerprint = Get-OrchThreadActionPayloadFingerprint $Actions
    $entries = @(); $index = 0
    foreach ($action in @($Actions)) {
        $index++
        $payload = ConvertTo-Json -InputObject $action -Compress -Depth 10
        $actionId = 'gp-action:' + (Get-OrchActionSha256 ($SourceId + "`n" + $index + "`n" + (Get-OrchActionSha256 $payload)))
        $guidBytes = [byte[]]::new(16)
        $hashText = Get-OrchActionSha256 $actionId
        for ($i = 0; $i -lt 16; $i++) { $guidBytes[$i] = [Convert]::ToByte($hashText.Substring($i * 2, 2), 16) }
        $workerId = ([guid]::new($guidBytes)).ToString()
        $visible = @($LegacyVisibleIndices | Where-Object { [int]$_ -eq $index }).Count -gt 0
        $state = if (-not $Legacy) { 'pending' } elseif ($visible) { 'completed' } else { 'legacy-unknown' }
        $result = if ($visible) { [ordered]@{ Kind=[string]$action.action; Status='recorded'; Reason=''; Detail='legacy result line already exists' } } else { $null }
        $entries += [ordered]@{ index=$index; actionId=$actionId; fingerprint=(Get-OrchActionSha256 $payload); workerMessageId=$workerId
            state=$state; result=$result }
    }
    $version = if ($null -eq $InputContext) { 1 } else { 2 }
    $record = [ordered]@{ version=$version; sourceId=$SourceId; fingerprint=$fingerprint; updatedUtc=(New-OrchThreadUtc) }
    if ($version -eq 2) { $record['input'] = $InputContext }
    $record['actions'] = @($entries)
    return $record
}

function Read-OrchThreadActionLedger {
    param([string] $Root, [string] $SourceId, $Actions, [bool] $Legacy = $false, $LegacyVisibleIndices = @(),
        $InputContext = $null, [string] $ParentMessageId = '', [string] $ParentClientSendId = '')
    $null = Get-OrchThreadActionPayloadFingerprint $Actions
    if (-not [IO.Directory]::Exists([IO.Path]::GetFullPath($Root))) { throw 'action ledger root is unavailable' }
    $path = Get-OrchThreadActionLedgerPath $Root $SourceId
    if (-not (Test-OrchThreadActionLedgerSafe $Root $path)) { throw 'action ledger path is unsafe' }
    $mutex = Enter-OrchThreadActionLedgerMutex $path
    try {
        $dir = Split-Path -Parent $path
        if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
        if (-not (Test-OrchThreadActionLedgerSafe $Root $path)) { throw 'action ledger path is unsafe' }
        if ([IO.File]::Exists($path)) {
            if (([IO.FileInfo]$path).Length -gt 262144) { throw 'action ledger exceeds size limit' }
            try { $ledger = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)) -ErrorAction Stop }
            catch { throw 'action ledger is malformed' }
            Assert-OrchThreadActionLedgerRecord -Root $Root -Path $path -Ledger $ledger -SourceId $SourceId -Actions $Actions `
                -InputContext $InputContext -ParentMessageId $ParentMessageId -ParentClientSendId $ParentClientSendId
            return [pscustomobject]@{ Path=$path; Ledger=$ledger; Created=$false }
        }
        $ledger = New-OrchThreadActionLedgerRecord $SourceId $Actions $Legacy $LegacyVisibleIndices $InputContext
        Write-OrchThreadActionLedgerAtomic -Root $Root -Path $path -Ledger $ledger
        return [pscustomobject]@{ Path=$path; Ledger=(ConvertFrom-Json -InputObject (ConvertTo-Json -InputObject $ledger -Depth 12)); Created=$true }
    } finally { Exit-OrchThreadActionLedgerMutex $mutex }
}

function Assert-OrchThreadActionLedgerRecord {
    param([string] $Root, [string] $Path, $Ledger, [string] $SourceId, $Actions,
        $InputContext = $null, [string] $ParentMessageId = '', [string] $ParentClientSendId = '')
    if (-not (Test-OrchThreadActionLedgerSafe $Root $Path)) { throw 'action ledger path is unsafe' }
    $version = if ($null -ne $Ledger) { [int]$Ledger.version } else { 0 }
    if ($null -eq $Ledger -or [string]::IsNullOrWhiteSpace([string]$Ledger.updatedUtc) -or
        $version -notin @(1, 2) -or [string]$Ledger.sourceId -cne $SourceId -or
        [string]$Ledger.fingerprint -cne (Get-OrchThreadActionPayloadFingerprint $Actions) -or
        @($Ledger.actions).Count -ne @($Actions).Count) { throw 'action ledger payload mismatch' }
    $hasInput = $null -ne $Ledger.PSObject.Properties['input']
    if (($version -eq 1 -and $hasInput) -or ($version -eq 2 -and -not $hasInput)) { throw 'action ledger input schema mismatch' }
    if ($version -eq 2) {
        if (-not (Test-OrchThreadActionInputContext $Ledger.input)) { throw 'action ledger input is invalid' }
        if ($null -ne $InputContext -and
            (Get-OrchThreadActionInputFingerprint $Ledger.input) -cne (Get-OrchThreadActionInputFingerprint $InputContext)) {
            throw 'action ledger input context mismatch'
        }
        if (-not [string]::IsNullOrWhiteSpace($ParentMessageId) -and
            [string]$Ledger.input.parentMessageId -cne $ParentMessageId) { throw 'action ledger input lineage mismatch' }
        if (-not [string]::IsNullOrWhiteSpace($ParentClientSendId) -and
            [string]$Ledger.input.parentClientSendId -cne $ParentClientSendId) { throw 'action ledger input lineage mismatch' }
    } elseif ($null -ne $InputContext) { throw 'action ledger input context mismatch' }
    $expected = New-OrchThreadActionLedgerRecord $SourceId $Actions $false
    for ($i = 0; $i -lt @($Ledger.actions).Count; $i++) {
        $row = $Ledger.actions[$i]; $want = $expected.actions[$i]
        if ([string]$row.state -notin @('pending','started','completed','uncertain','legacy-unknown') -or
            [int]$row.index -ne [int]$want.index -or [string]$row.actionId -cne [string]$want.actionId -or
            [string]$row.fingerprint -cne [string]$want.fingerprint -or
            [string]$row.workerMessageId -cne [string]$want.workerMessageId -or
            ([string]$row.state -in @('completed','uncertain') -and
                ($null -eq $row.result -or $null -eq $row.result.PSObject.Properties['Kind'] -or
                    $null -eq $row.result.PSObject.Properties['Status'] -or $null -eq $row.result.PSObject.Properties['Reason'] -or
                    $null -eq $row.result.PSObject.Properties['Detail'])) -or
            ([string]$row.state -in @('pending','started','legacy-unknown') -and $null -ne $row.result)) { throw 'action ledger has invalid state' }
    }
}

function Write-OrchThreadActionLedgerAtomic {
    param([string] $Root, [string] $Path, $Ledger)
    if (-not (Test-OrchThreadActionLedgerSafe $Root $Path)) { throw 'action ledger path is unsafe' }
    $text = (ConvertTo-Json -InputObject $Ledger -Depth 12) + "`n"
    if ([Text.Encoding]::UTF8.GetByteCount($text) -gt 262144) { throw 'action ledger exceeds size limit' }
    Write-OrchTextAtomic -Path $Path -Text $text
}

function Save-OrchThreadActionLedger {
    param([string] $Root, [string] $Path, $Ledger)
    $Ledger.updatedUtc = New-OrchThreadUtc
    Write-OrchThreadActionLedgerAtomic -Root $Root -Path $Path -Ledger $Ledger
}
