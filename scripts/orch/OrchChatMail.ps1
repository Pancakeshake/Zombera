# OrchChatMail.ps1 - per-chat message and control through the existing mailbox and store.
# No process is started or stopped here; every write is an event, a hold or a mail file.
# Windows PowerShell 5.1 only.

if (-not (Test-Path function:Send-OrchMailMessage)) { . (Join-Path $PSScriptRoot 'OrchMailbox.ps1') }
if (-not (Test-Path function:Invoke-UserSay)) { . (Join-Path $PSScriptRoot 'OrchUserCommands.ps1') }
if (-not (Test-Path function:Invoke-HoldSet)) { . (Join-Path $PSScriptRoot 'OrchCommands.ps1') }
if (-not (Test-Path function:Get-OrchChatSlug)) { . (Join-Path $PSScriptRoot 'OrchChatTree.ps1') }
if (-not (Test-Path function:Send-OrchCodexChatMail)) {
    $script:OrchChatMailLoading = $true
    try { . (Join-Path $PSScriptRoot 'OrchCodexMail.ps1') } finally { $script:OrchChatMailLoading = $false }
}

function Add-OrchChatParsed {
    param([string[]] $Positionals = @(), [hashtable] $Options = @{})
    return [pscustomobject]@{ Positionals = @($Positionals); Options = $Options }
}

# The mailbox record is the source of truth: inbox = queued, delivered = delivered,
# a readUtc (or status=read) = read, failed = failed.
function Get-OrchChatMailDelivery {
    param([string] $Root, [string] $Id)
    $result = [ordered]@{ id = [string]$Id; status = 'queued'; folder = 'inbox'; utc = ''; to = '' }
    if ([string]::IsNullOrWhiteSpace($Id)) { $result.status = ''; return [pscustomobject]$result }
    $addresses = @(Get-OrchMailAddresses $Root)
    foreach ($address in @($addresses)) {
        foreach ($folder in @('delivered', 'inbox', 'failed')) {
            foreach ($item in @(Get-OrchMailFolderItems $Root $address $folder)) {
                if ([string]$item.Message.id -cne [string]$Id) { continue }
                $result.to = $address; $result.folder = $folder; $result.utc = [string]$item.Message.utc
                if ($folder -eq 'inbox') { $result.status = 'queued' }
                elseif ($folder -eq 'failed') { $result.status = 'failed' }
                else {
                    $result.status = 'delivered'
                    if ([string]$item.Message.status -eq 'read' -or
                        ($null -ne $item.Message.PSObject.Properties['readUtc'] -and
                            -not [string]::IsNullOrWhiteSpace([string]$item.Message.readUtc))) { $result.status = 'read' }
                }
                return [pscustomobject]$result
            }
        }
    }
    return [pscustomobject]$result
}

function Send-OrchChatMail {
    param([string] $Root, [string] $Name, [string] $Text, [string] $ClientSendId = '',
        [string] $ClientPayloadHash = '', [string] $ServerMessageId = '')
    Assert-OrchThreadName $Name | Out-Null
    if ([string]::IsNullOrWhiteSpace($Text)) { Throw-Orch 3 'chat-send: text is required' }
    if ($Text.Length -gt 8000) { Throw-Orch 3 'chat-send: text is limited to 8000 characters' }
    # One mailbox message to the chat's address. The event records the user's words.
    $id = Send-OrchMailMessage -Root $Root -From 'user-dashboard' -To $Name -Text $Text -Urgent $false
    $say = Invoke-UserSay (Add-OrchChatParsed @() @{ words = $Text; chat = $Name }) $Root 'user-dashboard'
    $delivery = Get-OrchChatMailDelivery $Root $id
    $extra = @{ mailId = [string]$id; delivery = [string]$delivery.status; userSeq = [int]$say.Data.seq }
    if (-not [string]::IsNullOrWhiteSpace($ClientSendId)) {
        $extra['clientSendId'] = $ClientSendId; $extra['clientPayloadHash'] = $ClientPayloadHash
    }
    $messageArgs = @{ Root=$Root; Name=$Name; From='user'; Route='none'; Text=$Text; Status=[string]$delivery.status; SourceId=('chat-mail:' + [string]$id); Extra=$extra }
    if (-not [string]::IsNullOrWhiteSpace($ServerMessageId)) { $messageArgs.Id = $ServerMessageId }
    $message = Add-OrchThreadMessage @messageArgs
    return [ordered]@{
        ok = $true; action = 'chat-send'; id = [string]$id; to = $Name; text = $Text
        status = [string]$delivery.status; userSeq = [int]$say.Data.seq
        messageId = [string]$message.Message.id; note = 'one mailbox message; user.say actor=user-dashboard'
    }
}

function Get-OrchChatHoldName {
    param([string] $Name)
    return ('chat:' + (Get-OrchChatSlug $Name))
}

function Set-OrchChatPause {
    param([string] $Root, [string] $Name, [string] $Words = '')
    Assert-OrchThreadName $Name | Out-Null
    $holdName = Get-OrchChatHoldName $Name
    if ([string]::IsNullOrWhiteSpace($Words)) { $Words = 'Pause ' + $Name }
    if ($Words.Length -gt 4000) { $Words = $Words.Substring(0, 4000) }
    $say = Invoke-UserSay (Add-OrchChatParsed @() @{ words = $Words; chat = $Name }) $Root 'user-dashboard'
    $set = Invoke-HoldSet (Add-OrchChatParsed @($holdName) @{ reason = $Words }) $Root 'user-dashboard'
    return [ordered]@{
        ok = $true; action = 'chat-pause'; name = $Name; hold = $holdName
        reason = $Words; userSeq = [int]$say.Data.seq; event = 'hold.set'
    }
}

function Clear-OrchChatPause {
    param([string] $Root, [string] $Name, [string] $Words = '')
    Assert-OrchThreadName $Name | Out-Null
    $holdName = Get-OrchChatHoldName $Name
    if ([string]::IsNullOrWhiteSpace($Words)) { $Words = 'Resume ' + $Name }
    if ($Words.Length -gt 4000) { $Words = $Words.Substring(0, 4000) }
    $say = Invoke-UserSay (Add-OrchChatParsed @() @{ words = $Words; chat = $Name }) $Root 'user-dashboard'
    $clear = Invoke-HoldClear (Add-OrchChatParsed @($holdName) @{ userseq = [string]$say.Data.seq }) $Root 'user-dashboard'
    return [ordered]@{
        ok = $true; action = 'chat-resume'; name = $Name; hold = $holdName
        reason = $Words; userSeq = [int]$say.Data.seq; event = 'hold.clear'
    }
}

# Reuses the existing handoff writer; it writes handoff\<slug>.md and nothing else.
function Request-OrchChatHandoff {
    param([string] $Root, [string] $Name)
    Assert-OrchThreadName $Name | Out-Null
    if (-not (Test-Path function:Write-OrchChatHandoffFiles)) {
        . (Join-Path $PSScriptRoot 'OrchHandoff.ps1')
    }
    $out = Join-Path $Root 'handoff'
    $written = Write-OrchChatHandoffFiles -StateRoot $Root -OutDir $out -Chat $Name
    return [ordered]@{
        ok = $true; action = 'chat-handoff'; name = $Name
        path = [string](@($written.Written)[0]); written = @($written.Written)
        note = 'existing handoff request written'
    }
}

function Invoke-OrchChatAction {
    param([string] $Action, $Body, [string] $Root, [string] $ClientSendId = '',
        [string] $ClientPayloadHash = '', [string] $ServerMessageId = '')
    $name = [string]$Body.name
    if ([string]::IsNullOrWhiteSpace($name)) { Throw-Orch 3 'chat action: name is required' }
    # A Codex desktop row is never allowed to fall through to a Claude launcher/hold path.
    if (Test-Path function:Get-OrchCodexChatLookup) {
        $lookup = Get-OrchCodexChatLookup -Root $Root -Name $name
        if (-not [string]::IsNullOrWhiteSpace([string]$lookup.Error)) {
            Throw-Orch 3 ('chat action: Codex identity unavailable; refusing to fall through to a generic chat: ' + [string]$lookup.Error)
        }
        $codexRow = $lookup.Row
        if ($null -ne $codexRow) {
            if ([string]$Action -eq 'chat-send') {
                return (Send-OrchCodexChatMail -Root $Root -Name ([string]$codexRow.name) -Address ([string]$codexRow.address) -Text ([string]$Body.text) `
                    -ClientSendId $ClientSendId -ClientPayloadHash $ClientPayloadHash -ServerMessageId $ServerMessageId)
            }
            Throw-Orch 3 ("chat action '$Action' is unsupported for Codex: only queued mailbox Send is available; orch cannot pause or hand off a desktop Codex turn")
        }
    }
    switch ([string]$Action) {
        'chat-send' { return (Send-OrchChatMail -Root $Root -Name $name -Text ([string]$Body.text) -ClientSendId $ClientSendId -ClientPayloadHash $ClientPayloadHash -ServerMessageId $ServerMessageId) }
        'chat-handoff' { return (Request-OrchChatHandoff $Root $name) }
        'chat-pause' { return (Set-OrchChatPause $Root $name ([string]$Body.words)) }
        'chat-resume' { return (Clear-OrchChatPause $Root $name ([string]$Body.words)) }
        default { Throw-Orch 3 "unknown chat action '$Action'" }
    }
}

function Update-OrchChatMailStatuses {
    param([string] $Root, $Messages)
    $out = @()
    foreach ($m in @($Messages)) {
        $copy = $m
        $id = ''
        if ($null -ne $m -and $null -ne $m.PSObject.Properties['mailId']) { $id = [string]$m.mailId }
        if (-not [string]::IsNullOrWhiteSpace($id)) {
            $delivery = Get-OrchChatMailDelivery $Root $id
            if ($null -eq $copy) { $copy = [ordered]@{} }
            if ($copy -is [System.Collections.IDictionary]) { $copy['delivery'] = [string]$delivery.status }
            else { $copy | Add-Member -NotePropertyName delivery -NotePropertyValue ([string]$delivery.status) -Force }
        }
        $out += ,$copy
    }
    return @($out)
}
