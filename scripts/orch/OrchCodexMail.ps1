# OrchCodexMail.ps1 - queued mailbox participation for a Codex desktop row.
# One message to the row's stable address, the same user.say event and thread message as
# every other chat. Nothing is delivered or marked read until an address consumer runs.
# Windows PowerShell 5.1 only.

if (-not (Test-Path function:Send-OrchMailMessage)) { . (Join-Path $PSScriptRoot 'OrchMailbox.ps1') }
if (-not (Test-Path function:Invoke-UserSay)) { . (Join-Path $PSScriptRoot 'OrchUserCommands.ps1') }
if (-not (Test-Path function:Get-OrchChatRows)) { . (Join-Path $PSScriptRoot 'OrchChats.ps1') }
if (-not (Test-Path function:Get-OrchChatMailDelivery)) {
    if (-not $script:OrchChatMailLoading) { . (Join-Path $PSScriptRoot 'OrchChatMail.ps1') }
}

function Get-OrchCodexChatLookup {
    param([string] $Root, [string] $Name)
    $result = [ordered]@{ Row = $null; Error = '' }
    if ([string]::IsNullOrWhiteSpace($Name)) { return [pscustomobject]$result }
    try { $rows = @(Get-OrchChatRows -StateRoot $Root) }
    catch { $result.Error = $_.Exception.Message; return [pscustomobject]$result }
    if (-not [string]::IsNullOrWhiteSpace([string]$script:OrchChatCodexError)) {
        $result.Error = [string]$script:OrchChatCodexError
        return [pscustomobject]$result
    }
    foreach ($row in @($rows)) {
        if ([string]$row.carrier -ne 'codex') { continue }
        if ([string]$row.name -ieq $Name -or [string]$row.sessionId -ieq $Name -or [string]$row.address -ieq $Name) {
            $result.Row = $row
            break
        }
    }
    return [pscustomobject]$result
}

function Get-OrchCodexChatRowByName {
    param([string] $Root, [string] $Name)
    return ((Get-OrchCodexChatLookup -Root $Root -Name $Name).Row)
}

function Send-OrchCodexChatMail {
    param([string] $Root, [string] $Name, [string] $Address, [string] $Text, [string] $ClientSendId = '',
        [string] $ClientPayloadHash = '', [string] $ServerMessageId = '')
    Assert-OrchThreadName $Name | Out-Null
    if ([string]::IsNullOrWhiteSpace($Address) -or -not (Test-OrchMailAddress $Address)) {
        Throw-Orch 3 'chat-send: the Codex row has no valid mailbox address'
    }
    if ([string]::IsNullOrWhiteSpace($Text)) { Throw-Orch 3 'chat-send: text is required' }
    if ($Text.Length -gt 8000) { Throw-Orch 3 'chat-send: text is limited to 8000 characters' }
    Set-OrchMailConsumerProvider $Root $Address 'codex'
    $id = Send-OrchMailMessage -Root $Root -From 'user-dashboard' -To $Address -Text $Text -Urgent $false
    $parsed = Add-OrchChatParsed @() @{ words = $Text; chat = $Name }
    $say = Invoke-UserSay $parsed $Root 'user-dashboard'
    $delivery = Get-OrchChatMailDelivery $Root $id
    $extra = @{ mailId = [string]$id; delivery = [string]$delivery.status; address = $Address; userSeq = [int]$say.Data.seq }
    if (-not [string]::IsNullOrWhiteSpace($ClientSendId)) {
        $extra['clientSendId'] = $ClientSendId; $extra['clientPayloadHash'] = $ClientPayloadHash
    }
    $messageArgs = @{ Root=$Root; Name=$Name; From='user'; Route='none'; Text=$Text; Status=[string]$delivery.status; SourceId=('chat-mail:' + [string]$id); Extra=$extra }
    if (-not [string]::IsNullOrWhiteSpace($ServerMessageId)) { $messageArgs.Id = $ServerMessageId }
    $message = Add-OrchThreadMessage @messageArgs
    return [ordered]@{
        ok = $true; action = 'chat-send'; id = [string]$id; to = $Address; name = $Name; text = $Text
        status = [string]$delivery.status; userSeq = [int]$say.Data.seq
        messageId = [string]$message.Message.id
        note = 'queued mailbox message for ' + $Address + '; not delivered until an address consumer runs'
    }
}
