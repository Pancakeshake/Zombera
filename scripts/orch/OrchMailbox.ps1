# OrchMailbox.ps1 - the durable mailbox store shared by `orch msg`, the bridge and usage.
# Windows PowerShell 5.1 only. Writes are atomic and all mutations take the OrchStore lock.

if (-not (Get-Command Enter-OrchLock -ErrorAction SilentlyContinue)) { . (Join-Path $PSScriptRoot 'OrchStore.ps1') }

$script:OrchMailMaxBytes = 16384
$script:OrchMailAddressPattern = '^[a-z0-9-]{1,40}$'

function Test-OrchMailAddress {
    param([string] $Address, [switch] $AllowOrchestrator)
    if ([string]::IsNullOrWhiteSpace($Address)) { return $false }
    if ($Address -ceq 'orchestrator') { return $AllowOrchestrator.IsPresent }
    return ($Address -cmatch $script:OrchMailAddressPattern)
}

function Assert-OrchMailAddress {
    param([string] $Address, [switch] $AllowOrchestrator)
    if (-not (Test-OrchMailAddress $Address -AllowOrchestrator:$AllowOrchestrator)) {
        Throw-Orch 3 "mail: address must be [a-z0-9-]{1,40}$(if ($AllowOrchestrator) { ' or orchestrator' }): $Address"
    }
    return $Address
}

function Get-OrchMailRoot {
    param([string] $Root)
    return (Join-Path $Root 'mail')
}

function Get-OrchMailAddressRoot {
    param([string] $Root, [string] $Address)
    return (Join-Path (Get-OrchMailRoot $Root) $Address)
}

function Initialize-OrchMailAddress {
    param([string] $Root, [string] $Address)
    $dir = Get-OrchMailAddressRoot $Root $Address
    foreach ($name in 'inbox', 'delivered', 'failed') {
        $p = Join-Path $dir $name
        if (-not [IO.Directory]::Exists($p)) { $null = [IO.Directory]::CreateDirectory($p) }
    }
    return $dir
}

function Get-OrchMailUtc {
    return [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ss.fffZ', [Globalization.CultureInfo]::InvariantCulture)
}

function New-OrchMailId {
    return ([DateTime]::UtcNow.ToString('yyyyMMddHHmmssfff', [Globalization.CultureInfo]::InvariantCulture) +
        '-' + [guid]::NewGuid().ToString('N').Substring(0, 12))
}

function Read-OrchMailMessageFile {
    param([string] $Path)
    $result = [pscustomobject]@{ Ok = $false; Message = $null; Reason = '' }
    if (-not [IO.File]::Exists($Path)) { $result.Reason = 'missing'; return $result }
    $bytes = 0
    try { $bytes = ([IO.FileInfo]$Path).Length } catch { $result.Reason = 'unreadable'; return $result }
    if ($bytes -le 0) { $result.Reason = 'zero-byte message file'; return $result }
    $text = ''
    try { $text = [IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8) } catch { $result.Reason = 'unreadable message file'; return $result }
    if ([string]::IsNullOrWhiteSpace($text)) { $result.Reason = 'empty message file'; return $result }
    $msg = $null
    try { $msg = ConvertFrom-Json -InputObject $text -ErrorAction Stop } catch { $result.Reason = 'invalid JSON'; return $result }
    foreach ($name in 'id', 'utc', 'from', 'to', 'text', 'urgent', 'status') {
        if ($null -eq $msg.PSObject.Properties[$name]) { $result.Reason = "missing field $name"; return $result }
    }
    if ([string]::IsNullOrWhiteSpace([string]$msg.id) -or [string]::IsNullOrWhiteSpace([string]$msg.to)) {
        $result.Reason = 'missing id or to'; return $result
    }
    $byteCount = 0
    try { $byteCount = [Text.Encoding]::UTF8.GetByteCount([string]$msg.text) } catch { $result.Reason = 'unreadable text'; return $result }
    if ($byteCount -gt $script:OrchMailMaxBytes) { $result.Reason = 'text exceeds 16384 bytes'; return $result }
    $result.Ok = $true
    $result.Message = $msg
    return $result
}

function Move-OrchMailInvalid {
    param([string] $Root, [string] $Address, [string] $Path, [string] $Reason)
    $failed = Join-Path (Get-OrchMailAddressRoot $Root $Address) 'failed'
    if (-not [IO.Directory]::Exists($failed)) { $null = [IO.Directory]::CreateDirectory($failed) }
    $name = [IO.Path]::GetFileName($Path)
    $target = Join-Path $failed $name
    if ([IO.File]::Exists($target)) { $target = Join-Path $failed ([IO.Path]::GetFileNameWithoutExtension($name) + '.' + [guid]::NewGuid().ToString('N').Substring(0, 8) + '.json') }
    $bytes = 0
    try { $bytes = ([IO.FileInfo]$Path).Length } catch { }
    $record = [ordered]@{
        id = [IO.Path]::GetFileNameWithoutExtension($name); utc = (Get-OrchMailUtc)
        from = 'mailbox'; to = $Address; text = ''; urgent = $false; status = 'failed'
        reason = $Reason; failedUtc = (Get-OrchMailUtc); originalBytes = $bytes
    }
    $json = ConvertTo-Json -InputObject $record -Compress -Depth 8
    Write-OrchTextAtomic -Path $target -Text ($json + "`n")
    if ([IO.File]::Exists($Path)) { [IO.File]::Delete($Path) }
    return $target
}

function Repair-OrchMailInbox {
    param([string] $Root, [string] $Address)
    $inbox = Join-Path (Get-OrchMailAddressRoot $Root $Address) 'inbox'
    if (-not [IO.Directory]::Exists($inbox)) { return }
    foreach ($f in @(Get-ChildItem -LiteralPath $inbox -File -Filter '*.json' -ErrorAction SilentlyContinue)) {
        $read = Read-OrchMailMessageFile $f.FullName
        if (-not $read.Ok) { $null = Move-OrchMailInvalid $Root $Address $f.FullName $read.Reason }
    }
}

function Get-OrchMailFolderItems {
    param([string] $Root, [string] $Address, [string] $Folder, [switch] $Repair)
    if ($Repair) { Repair-OrchMailInbox $Root $Address }
    $dir = Join-Path (Get-OrchMailAddressRoot $Root $Address) $Folder
    if (-not [IO.Directory]::Exists($dir)) { return @() }
    $items = @()
    foreach ($f in @(Get-ChildItem -LiteralPath $dir -File -Filter '*.json' -ErrorAction SilentlyContinue)) {
        $read = Read-OrchMailMessageFile $f.FullName
        if ($read.Ok) { $items += [pscustomobject]@{ Message = $read.Message; Path = $f.FullName; Address = $Address; Folder = $Folder } }
    }
    return @($items | Sort-Object { [string]$_.Message.id })
}

function Get-OrchMailAddresses {
    param([string] $Root)
    $mail = Get-OrchMailRoot $Root
    if (-not [IO.Directory]::Exists($mail)) { return @() }
    $list = @()
    foreach ($d in @(Get-ChildItem -LiteralPath $mail -Directory -ErrorAction SilentlyContinue)) {
        if (Test-OrchMailAddress $d.Name -AllowOrchestrator) { $list += $d.Name }
    }
    return @($list | Sort-Object)
}

function Get-OrchMailCounts {
    param([string] $Root, [string] $Address, [switch] $Repair)
    if ($Repair) { Repair-OrchMailInbox $Root $Address }
    $dir = Get-OrchMailAddressRoot $Root $Address
    $result = [ordered]@{ address = $Address; pending = 0; delivered = 0; failed = 0; urgent = 0; latest = @() }
    foreach ($folder in 'inbox', 'delivered', 'failed') {
        $p = Join-Path $dir $folder
        if (-not [IO.Directory]::Exists($p)) { continue }
        $files = @(Get-ChildItem -LiteralPath $p -File -Filter '*.json' -ErrorAction SilentlyContinue | Sort-Object Name)
        if ($folder -eq 'inbox') {
            $result.pending = $files.Count
            if ($files.Count -gt 0) { $result.latest = @($files | Select-Object -Last 5 | ForEach-Object { [IO.Path]::GetFileNameWithoutExtension($_.Name) }) }
            foreach ($f in $files) {
                $read = Read-OrchMailMessageFile $f.FullName
                if ($read.Ok -and [bool]$read.Message.urgent) { $result.urgent++ }
            }
        } elseif ($folder -eq 'delivered') { $result.delivered = $files.Count }
        else { $result.failed = $files.Count }
    }
    return [pscustomobject]$result
}

function Write-OrchMailMessageFile {
    param([string] $Path, $Message)
    $json = ConvertTo-Json -InputObject $Message -Compress -Depth 8
    Write-OrchTextAtomic -Path $Path -Text ($json + "`n")
}

function Send-OrchMailMessage {
    param([string] $Root, [string] $From, [string] $To, [string] $Text, [bool] $Urgent = $false, [string] $ReplyTo = '')
    if (-not (Test-OrchMailAddress $From -AllowOrchestrator)) { Throw-Orch 3 "mail: -From must be an address, user, grandplan or orchestrator: $From" }
    Assert-OrchMailAddress $To -AllowOrchestrator | Out-Null
    if ($null -eq $Text) { $Text = '' }
    $bytes = [Text.Encoding]::UTF8.GetByteCount($Text)
    if ($bytes -gt $script:OrchMailMaxBytes) {
        Throw-Orch 3 "mail: text is $bytes bytes; the maximum is 16384 bytes (16 KB)"
    }
    $id = New-OrchMailId
    $lock = Enter-OrchLock $Root
    try {
        $null = Initialize-OrchMailAddress $Root $To
        Repair-OrchMailInbox $Root $To
        $message = [ordered]@{
            id = $id; utc = (Get-OrchMailUtc); from = $From; to = $To; text = $Text
            urgent = [bool]$Urgent; status = 'pending'
        }
        if (-not [string]::IsNullOrWhiteSpace($ReplyTo)) { $message.replyTo = $ReplyTo }
        Write-OrchMailMessageFile (Join-Path (Join-Path (Get-OrchMailAddressRoot $Root $To) 'inbox') ($id + '.json')) $message
        if ($From -in @('user', 'grandplan')) {
            $resume = [ordered]@{ consecutive = 0; utc = (Get-OrchMailUtc); lastResetBy = $From }
            Write-OrchTextAtomic -Path (Join-Path (Get-OrchMailAddressRoot $Root $To) 'resume.json') -Text ((ConvertTo-Json $resume -Compress) + "`n")
        }
    }
    finally { Exit-OrchLock $lock }
    Add-OrchMailEvent $Root 'mail.sent' ([ordered]@{ id = $id; to = $To; from = $From; urgent = [bool]$Urgent })
    return $id
}

function ConvertTo-OrchMailOrdered {
    param($Message)
    $m = [ordered]@{
        id = [string]$Message.id; utc = [string]$Message.utc; from = [string]$Message.from
        to = [string]$Message.to; text = [string]$Message.text; urgent = [bool]$Message.urgent
        status = [string]$Message.status
    }
    if ($null -ne $Message.PSObject.Properties['replyTo']) { $m.replyTo = [string]$Message.replyTo }
    return $m
}

function Move-OrchMailMessage {
    param([string] $Root, $Item, [string] $Status, [string] $Reason = '', [string] $RunDir = '')
    $targetDir = Join-Path (Get-OrchMailAddressRoot $Root $Item.Address) $Status
    if (-not [IO.Directory]::Exists($targetDir)) { $null = [IO.Directory]::CreateDirectory($targetDir) }
    $m = ConvertTo-OrchMailOrdered $Item.Message
    $m.status = $Status
    if ($Status -eq 'delivered') { $m.deliveredUtc = (Get-OrchMailUtc) } else { $m.failedUtc = (Get-OrchMailUtc) }
    if (-not [string]::IsNullOrWhiteSpace($RunDir)) { $m.runDir = $RunDir }
    if (-not [string]::IsNullOrWhiteSpace($Reason)) { $m.reason = $Reason }
    $target = Join-Path $targetDir ([IO.Path]::GetFileName($Item.Path))
    Write-OrchMailMessageFile $target $m
    if ([IO.File]::Exists($Item.Path)) { [IO.File]::Delete($Item.Path) }
    return $target
}

function Get-OrchMailMessageById {
    param([string] $Root, [string] $Id)
    $lock = Enter-OrchLock $Root
    try {
        foreach ($address in @(Get-OrchMailAddresses $Root)) {
            Repair-OrchMailInbox $Root $address
            foreach ($folder in 'inbox', 'delivered', 'failed') {
                foreach ($item in @(Get-OrchMailFolderItems $Root $address $folder)) {
                    if ([string]$item.Message.id -ceq $Id) { return $item }
                }
            }
        }
    } finally { Exit-OrchLock $lock }
    return $null
}

function Get-OrchMailSession {
    param([string] $Root, [string] $Address)
    $path = Join-Path (Get-OrchMailAddressRoot $Root $Address) 'session.json'
    if (-not [IO.File]::Exists($path)) { return $null }
    try { return (ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path)) -ErrorAction Stop) } catch { return $null }
}

function Set-OrchMailSession {
    param([string] $Root, [string] $Address, $Session)
    $null = Initialize-OrchMailAddress $Root $Address
    $path = Join-Path (Get-OrchMailAddressRoot $Root $Address) 'session.json'
    Write-OrchTextAtomic -Path $path -Text ((ConvertTo-Json -InputObject $Session -Compress -Depth 8) + "`n")
}

function Get-OrchMailActive {
    param([string] $Root, [string] $Address)
    $path = Join-Path (Get-OrchMailAddressRoot $Root $Address) 'active.json'
    if (-not [IO.File]::Exists($path)) { return $null }
    try { return (ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path)) -ErrorAction Stop) } catch { return $null }
}

function Set-OrchMailActive {
    param([string] $Root, [string] $Address, [int] $ProcessId, [string] $RunDir = '', [switch] $Resuming)
    $null = Initialize-OrchMailAddress $Root $Address
    $record = [ordered]@{ pid = $ProcessId; runDir = $RunDir; utc = (Get-OrchMailUtc) }
    if ($Resuming) { $record.resuming = $true }
    Write-OrchTextAtomic -Path (Join-Path (Get-OrchMailAddressRoot $Root $Address) 'active.json') -Text ((ConvertTo-Json $record -Compress) + "`n")
}

function Clear-OrchMailActive {
    param([string] $Root, [string] $Address, [int] $ProcessId = 0)
    $path = Join-Path (Get-OrchMailAddressRoot $Root $Address) 'active.json'
    if (-not [IO.File]::Exists($path)) { return }
    if ($ProcessId -gt 0) {
        $active = Get-OrchMailActive $Root $Address
        if ($null -ne $active -and [int]$active.pid -ne $ProcessId) { return }
    }
    try { [IO.File]::Delete($path) } catch { }
}

function Get-OrchMailResumeState {
    param([string] $Root, [string] $Address)
    $path = Join-Path (Get-OrchMailAddressRoot $Root $Address) 'resume.json'
    if (-not [IO.File]::Exists($path)) { return [pscustomobject]@{ consecutive = 0; utc = '' } }
    try {
        $r = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path)) -ErrorAction Stop
        return [pscustomobject]@{ consecutive = [int]$r.consecutive; utc = [string]$r.utc }
    } catch { return [pscustomobject]@{ consecutive = 0; utc = '' } }
}

function Set-OrchMailResumeState {
    param([string] $Root, [string] $Address, [int] $Consecutive)
    $record = [ordered]@{ consecutive = $Consecutive; utc = (Get-OrchMailUtc) }
    Write-OrchTextAtomic -Path (Join-Path (Get-OrchMailAddressRoot $Root $Address) 'resume.json') -Text ((ConvertTo-Json $record -Compress) + "`n")
}

function Add-OrchMailEvent {
    param([string] $Root, [string] $Command, $Fields)
    try {
        $lock = Enter-OrchLock $Root
        try {
            $store = Read-OrchStore $Root
            if ($store.Health -ne 'ok') { return }
            $seq = 1
            $events = @($store.Events)
            if ($events.Count -gt 0) { $seq = [int]$events[$events.Count - 1].seq + 1 }
            $event = [ordered]@{ seq = $seq; utc = (Get-OrchMailUtc); actor = 'mail'; cmd = $Command }
            if ($null -ne $Fields) { foreach ($k in $Fields.Keys) { $event[$k] = $Fields[$k] } }
            Add-OrchEvent -Root $Root -Event $event
            $events += $event
            $state = ConvertTo-OrchState -Events $events -Health 'ok'
            Write-OrchDerived -Root $Root -State $state -Events $events -Health 'ok'
        }
        finally { Exit-OrchLock $lock }
    } catch { }
}
