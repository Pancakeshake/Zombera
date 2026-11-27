# OrchChatSendNonces.ps1 - durable, server-only idempotency keys for dashboard chat sends.
# A reservation is durable before any chat/mail/launch side effect. Unknown reservations
# remain checking forever; a replay never starts the turn a second time.
# Windows PowerShell 5.1 only.

$script:OrchChatSendNoncePattern = '^[0-9a-f]{8}-[0-9a-f]{4}-[1-8][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$'
$script:OrchChatSendNonceMaxBytes = 65536

function ConvertTo-OrchChatSendNonceId {
    param([string] $Value)
    $parsed = [guid]::Empty
    if (-not [guid]::TryParseExact($Value, 'D', [ref]$parsed) -or $parsed -eq [guid]::Empty) {
        Throw-Orch 3 'chat-send: clientSendId must be a UUID'
    }
    return $parsed.ToString('D').ToLowerInvariant()
}

function Get-OrchChatSendPayloadHash {
    param([string] $Name, [string] $Text, [string] $Route, [string] $ProfileId,
        [bool] $WorkerAuto, [string[]] $Workers = @(), [string[]] $AttachmentIds = @(), [string] $PromptDraftId = '')
    $payload = [ordered]@{
        name=$Name; text=$Text; route=$Route; profileId=$ProfileId; workerAuto=$WorkerAuto
        workers=@($Workers); attachmentIds=@($AttachmentIds); promptDraftId=$PromptDraftId
    }
    $json = ConvertTo-Json -InputObject $payload -Depth 6 -Compress
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        $hash = $sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($json))
        return ([BitConverter]::ToString($hash)).Replace('-', '').ToLowerInvariant()
    } finally { $sha.Dispose() }
}

function Test-OrchChatSendNoncePath {
    param([string] $Root, [string] $Path)
    try { $rootFull=[IO.Path]::GetFullPath($Root); $full=[IO.Path]::GetFullPath($Path) } catch { return $false }
    if (-not ($full.Equals($rootFull,[StringComparison]::OrdinalIgnoreCase) -or
        $full.StartsWith($rootFull.TrimEnd('\')+'\',[StringComparison]::OrdinalIgnoreCase))) { return $false }
    $cursor = $rootFull
    while (-not [string]::IsNullOrWhiteSpace($cursor)) {
        if ([IO.Directory]::Exists($cursor)) {
            try { if (([IO.File]::GetAttributes($cursor) -band [IO.FileAttributes]::ReparsePoint) -ne 0) { return $false } } catch { return $false }
        }
        $parent=[IO.Directory]::GetParent($cursor)
        if ($null -eq $parent -or [string]::Equals($parent.FullName,$cursor,[StringComparison]::OrdinalIgnoreCase)) { break }
        $cursor=$parent.FullName
    }
    $relative=$full.Substring($rootFull.TrimEnd('\').Length).TrimStart('\')
    $cursor=$rootFull
    foreach($part in @($relative.Split('\'))){
        if ([string]::IsNullOrWhiteSpace($part)) { continue }
        $cursor=Join-Path $cursor $part
        if ([IO.File]::Exists($cursor) -or [IO.Directory]::Exists($cursor)) {
            try { if (([IO.File]::GetAttributes($cursor) -band [IO.FileAttributes]::ReparsePoint) -ne 0) { return $false } } catch { return $false }
        }
    }
    return $true
}

function Get-OrchChatSendNoncePath {
    param([string] $Root, [string] $ClientSendId, [switch] $Create)
    $base=Join-Path $Root 'usage\chat-send-nonces'
    if (-not (Test-OrchChatSendNoncePath $Root $base)) { Throw-Orch 3 'chat-send: nonce store path is unsafe' }
    if ($Create -and -not [IO.Directory]::Exists($base)) { $null=[IO.Directory]::CreateDirectory($base) }
    $path=Join-Path $base ($ClientSendId + '.jsonl')
    if (-not (Test-OrchChatSendNoncePath $Root $path)) { Throw-Orch 3 'chat-send: nonce record path is unsafe' }
    return $path
}

function Enter-OrchChatSendNonceMutex {
    param([string] $ClientSendId)
    $sha=[Security.Cryptography.SHA256]::Create()
    try { $key=([BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($ClientSendId))).Replace('-','')) }
    finally { $sha.Dispose() }
    $mutex=New-Object System.Threading.Mutex($false,('Global\OrchChatSend_'+$key))
    try { $got=$mutex.WaitOne(15000) } catch [System.Threading.AbandonedMutexException] { $got=$true }
    if (-not $got) { $mutex.Dispose(); Throw-Orch 4 'chat-send: idempotency key is busy' }
    return $mutex
}

function Exit-OrchChatSendNonceMutex {
    param($Mutex)
    if ($null -eq $Mutex) { return }
    try { $null=$Mutex.ReleaseMutex() } catch { }
    try { $Mutex.Dispose() } catch { }
}

# A second, non-durable lease marks "Execute is running now". It is acquired while the
# durable nonce mutex is still held, so a parallel caller can distinguish an in-flight
# original from a crashed one without clocks or heartbeats.
function Get-OrchChatSendExecuteLeaseName {
    param([string] $ClientSendId)
    $sha=[Security.Cryptography.SHA256]::Create()
    try { $key=([BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($ClientSendId))).Replace('-','')) }
    finally { $sha.Dispose() }
    return ('Global\OrchChatSendExec_' + $key)
}

function Enter-OrchChatSendExecuteLease {
    param([string] $ClientSendId)
    $mutex=New-Object System.Threading.Mutex($false,(Get-OrchChatSendExecuteLeaseName $ClientSendId))
    $got=$false
    try { $got=$mutex.WaitOne(0) } catch [System.Threading.AbandonedMutexException] { $got=$true }
    if (-not $got) { $mutex.Dispose(); return $null }
    return $mutex
}

function Test-OrchChatSendExecuteActive {
    param([string] $ClientSendId)
    $mutex=New-Object System.Threading.Mutex($false,(Get-OrchChatSendExecuteLeaseName $ClientSendId))
    try {
        $got=$false
        try { $got=$mutex.WaitOne(0) } catch [System.Threading.AbandonedMutexException] { $got=$true }
        if ($got) { try { $null=$mutex.ReleaseMutex() } catch { }; return $false }
        return $true
    } catch { return $false } finally { $mutex.Dispose() }
}

function Exit-OrchChatSendExecuteLease {
    param($Lease)
    if ($null -eq $Lease) { return }
    try { $null=$Lease.ReleaseMutex() } catch { }
    try { $Lease.Dispose() } catch { }
}

function Read-OrchChatSendNonceRecord {
    param([string] $Root, [string] $Path)
    if (-not [IO.File]::Exists($Path)) { return $null }
    if (-not (Test-OrchChatSendNoncePath $Root $Path)) { Throw-Orch 3 'chat-send: nonce record path is unsafe' }
    try {
        $info=Get-Item -LiteralPath $Path -Force
        if ([long]$info.Length -gt $script:OrchChatSendNonceMaxBytes) { return $null }
        $last=$null
        foreach($line in [IO.File]::ReadAllLines($Path,[Text.Encoding]::UTF8)) {
            try { $item=ConvertFrom-Json -InputObject $line -ErrorAction Stop; if ($null -ne $item) { $last=$item } } catch { }
        }
        return $last
    } catch { return $null }
}

function Write-OrchChatSendNonceLine {
    param([string] $Root, [string] $Path, $Record, [switch] $CreateNew)
    if (-not (Test-OrchChatSendNoncePath $Root $Path)) { Throw-Orch 3 'chat-send: nonce record path is unsafe' }
    $json=ConvertTo-Json -InputObject $Record -Depth 8 -Compress
    $bytes=(New-Object Text.UTF8Encoding($false)).GetBytes($json+"`n")
    if ($CreateNew) { $mode=[IO.FileMode]::CreateNew } else { $mode=[IO.FileMode]::Append }
    $fs=New-Object IO.FileStream($Path,$mode,[IO.FileAccess]::Write,[IO.FileShare]::Read)
    try { $fs.Write($bytes,0,$bytes.Length); $fs.Flush($true) } finally { $fs.Dispose() }
}

function New-OrchChatSendConflict {
    param([string] $ClientSendId)
    $ex=New-Object System.Exception('clientSendId_conflict')
    $ex.Data['OrchExit']=4; $ex.Data['OrchHttpStatus']=409; $ex.Data['OrchErrorCode']='clientSendId_conflict'
    $ex.Data['ClientSendId']=$ClientSendId
    throw $ex
}

function Begin-OrchChatSendNonce {
    param([string] $Root, [string] $ClientSendId, [string] $PayloadHash, [string] $Name, [string] $ServerMessageId, [switch] $HoldLease)
    $id=ConvertTo-OrchChatSendNonceId $ClientSendId
    if ($PayloadHash -notmatch '^[0-9a-f]{64}$') { Throw-Orch 3 'chat-send: invalid server payload hash' }
    if ([string]::IsNullOrWhiteSpace($ServerMessageId)) { $ServerMessageId=New-OrchThreadId }
    $mutex=Enter-OrchChatSendNonceMutex $id
    try {
        $path=Get-OrchChatSendNoncePath $Root $id -Create
        $existing=Read-OrchChatSendNonceRecord $Root $path
        if ([IO.File]::Exists($path)) {
            if ($null -eq $existing) {
                return [pscustomobject]@{ Execute=$false; Checking=$true; Active=(Test-OrchChatSendExecuteActive $id); ClientSendId=$id; ServerMessageId=''; Receipt=$null; Lease=$null }
            }
            if ([string]$existing.payloadHash -cne $PayloadHash -or [string]$existing.name -cne $Name) { New-OrchChatSendConflict $id }
            if ($null -ne $existing.PSObject.Properties['receipt'] -and $null -ne $existing.receipt) {
                return [pscustomobject]@{ Execute=$false; Checking=$false; Active=$false; ClientSendId=$id; ServerMessageId=[string]$existing.serverMessageId; Receipt=$existing.receipt; Lease=$null }
            }
            return [pscustomobject]@{ Execute=$false; Checking=$true; Active=(Test-OrchChatSendExecuteActive $id); ClientSendId=$id; ServerMessageId=[string]$existing.serverMessageId; Receipt=$null; Lease=$null }
        }
        $lease=$null
        if ($HoldLease) {
            $lease=Enter-OrchChatSendExecuteLease $id
            if ($null -eq $lease) { Throw-Orch 4 'chat-send: another execution holds this idempotency key' }
        }
        $record=[ordered]@{ version=1; clientSendId=$id; payloadHash=$PayloadHash; name=$Name; messageId=$ServerMessageId; serverMessageId=$ServerMessageId; status='checking'; createdUtc=(Get-OrchUtc) }
        try { Write-OrchChatSendNonceLine -Root $Root -Path $path -Record $record -CreateNew }
        catch { Exit-OrchChatSendExecuteLease $lease; throw }
        return [pscustomobject]@{ Execute=$true; Checking=$true; Active=$false; ClientSendId=$id; ServerMessageId=$ServerMessageId; Receipt=$null; Lease=$lease }
    } finally { Exit-OrchChatSendNonceMutex $mutex }
}

function Complete-OrchChatSendNonce {
    param([string] $Root, [string] $ClientSendId, [string] $PayloadHash, [string] $Name, $Receipt)
    $id=ConvertTo-OrchChatSendNonceId $ClientSendId
    $mutex=Enter-OrchChatSendNonceMutex $id
    try {
        $path=Get-OrchChatSendNoncePath $Root $id
        $current=Read-OrchChatSendNonceRecord $Root $path
        if ($null -eq $current -or [string]$current.payloadHash -cne $PayloadHash -or [string]$current.name -cne $Name) { Throw-Orch 4 'chat-send: nonce reservation is unavailable' }
        if ($null -ne $current.PSObject.Properties['receipt'] -and $null -ne $current.receipt) { return $current.receipt }
        $next=[ordered]@{ version=1; clientSendId=$id; payloadHash=$PayloadHash; name=$Name; messageId=[string]$current.serverMessageId; serverMessageId=[string]$current.serverMessageId; status=[string]$Receipt.status; receipt=$Receipt; completedUtc=(Get-OrchUtc) }
        Write-OrchChatSendNonceLine -Root $Root -Path $path -Record $next
        return $Receipt
    } finally { Exit-OrchChatSendNonceMutex $mutex }
}

function Read-OrchChatSendNonce {
    param([string] $Root, [string] $ClientSendId)
    $id=ConvertTo-OrchChatSendNonceId $ClientSendId
    $path=Get-OrchChatSendNoncePath $Root $id
    return (Read-OrchChatSendNonceRecord $Root $path)
}

function New-OrchChatSendCheckingReceipt {
    param([string] $ClientSendId, [string] $ServerMessageId)
    return [ordered]@{ ok=$true; action='chat-send'; clientSendId=$ClientSendId; id=$ServerMessageId; status='checking'; note='checking the original send; it will not be launched again' }
}

function ConvertTo-OrchChatSendReceipt {
    param($Receipt, [string] $ClientSendId, [string] $ServerMessageId)
    $copy=[ordered]@{}
    if ($Receipt -is [System.Collections.IDictionary]) {
        foreach($key in @($Receipt.Keys)) { $copy[[string]$key]=$Receipt[$key] }
    } elseif ($null -ne $Receipt) {
        foreach($property in @($Receipt.PSObject.Properties)) { $copy[[string]$property.Name]=$property.Value }
    }
    if ([string]::IsNullOrWhiteSpace([string]$copy.id)) { $copy.id=$ServerMessageId }
    if (-not $copy.Contains('serverMessageId')) { $copy.serverMessageId=$ServerMessageId }
    $copy.clientSendId=$ClientSendId
    return $copy
}

function Invoke-OrchChatSendIdempotent {
    param([string] $Root, [string] $ClientSendId, [string] $PayloadHash, [string] $Name,
        [Parameter(Mandatory=$true)][scriptblock] $Execute)
    if (-not (Test-Path function:Invoke-OrchReliabilityFaultPoint)) { . (Join-Path $PSScriptRoot 'OrchDispatchJournal.ps1') }
    if (-not (Test-Path function:Resolve-OrchChatSendRecovery)) { . (Join-Path $PSScriptRoot 'OrchChatSendRecovery.ps1') }
    $reservation=Begin-OrchChatSendNonce -Root $Root -ClientSendId $ClientSendId -PayloadHash $PayloadHash -Name $Name -HoldLease
    $lease=$reservation.Lease
    try {
        if ($null -ne $reservation.Receipt) { return $reservation.Receipt }
        if (-not [bool]$reservation.Execute) {
            # Reconcile from durable server evidence. This path never invokes Execute: a lost
            # acknowledgement, a crash and a concurrent replay all converge on one job.
            $recovered = $null
            try {
                $recovered = Resolve-OrchChatSendRecovery -Root $Root -ClientSendId ([string]$reservation.ClientSendId) `
                    -ServerMessageId ([string]$reservation.ServerMessageId) -Name $Name -PayloadHash $PayloadHash -Active ([bool]$reservation.Active)
            } catch { $recovered = $null }
            if ($null -ne $recovered -and $null -ne $recovered.Receipt) {
                if ([bool]$recovered.Complete) {
                    try {
                        $null = Complete-OrchChatSendNonce -Root $Root -ClientSendId ([string]$reservation.ClientSendId) `
                            -PayloadHash $PayloadHash -Name $Name -Receipt $recovered.Receipt
                    } catch { }
                }
                return $recovered.Receipt
            }
            return (New-OrchChatSendCheckingReceipt -ClientSendId ([string]$reservation.ClientSendId) -ServerMessageId ([string]$reservation.ServerMessageId))
        }
        # If Execute throws after any side effect, leave only the checking reservation.
        # A retry with the same key will never invoke it again.
        $result=& $Execute ([string]$reservation.ServerMessageId) ([string]$reservation.ClientSendId) $PayloadHash
        Invoke-OrchReliabilityFaultPoint -Root $Root -Point 'after-pending' -JobId ([string]$reservation.ServerMessageId)
        $receipt=ConvertTo-OrchChatSendReceipt -Receipt $result -ClientSendId ([string]$reservation.ClientSendId) -ServerMessageId ([string]$reservation.ServerMessageId)
        $null=Complete-OrchChatSendNonce -Root $Root -ClientSendId ([string]$reservation.ClientSendId) -PayloadHash $PayloadHash -Name $Name -Receipt $receipt
        Invoke-OrchReliabilityFaultPoint -Root $Root -Point 'after-receipt' -JobId ([string]$reservation.ServerMessageId)
        return $receipt
    } finally { Exit-OrchChatSendExecuteLease $lease }
}
