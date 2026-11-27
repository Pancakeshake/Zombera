# OrchServeChatSendIdempotency.ps1 - request validation, nonce replay and stable receipt.
# The body never supplies a server message ID, payload hash, path or command.
# Windows PowerShell 5.1 only.

function New-OrchServeChatSendReceipt {
    param($Sent, [string] $ClientSendId = '', [string] $ServerMessageId = '')
    if ([string]::IsNullOrWhiteSpace($ClientSendId)) { return $Sent }
    $messageId=Get-OrchServeChatReceiptValue $Sent 'messageId'
    if ([string]::IsNullOrWhiteSpace($messageId)) { $messageId=$ServerMessageId }
    if ([string]::IsNullOrWhiteSpace($messageId)) { $messageId=Get-OrchServeChatReceiptValue $Sent 'id' }
    $receipt=[ordered]@{
        ok=[bool](Get-OrchServeChatReceiptValue $Sent 'ok')
        action='chat-send'; clientSendId=$ClientSendId; id=$messageId; serverMessageId=$messageId
        status=(Get-OrchServeChatReceiptValue $Sent 'status')
        note=(Get-OrchServeChatReceiptValue $Sent 'note')
        route=(Get-OrchServeChatReceiptValue $Sent 'route')
        target=(Get-OrchServeChatReceiptValue $Sent 'target')
        requestedProfile=(Get-OrchServeChatReceiptValue $Sent 'requestedProfile')
        effectiveProfile=(Get-OrchServeChatReceiptValue $Sent 'effectiveProfile')
        routingReason=(Get-OrchServeChatReceiptValue $Sent 'routingReason')
    }
    $mailId=Get-OrchServeChatReceiptValue $Sent 'id'
    if (-not [string]::IsNullOrWhiteSpace($mailId) -and $mailId -cne $messageId) { $receipt.mailId=$mailId }
    $userSeq=Get-OrchServeChatReceiptValue $Sent 'userSeq'
    if (-not [string]::IsNullOrWhiteSpace($userSeq)) { $receipt.userSeq=$userSeq }
    return $receipt
}

function Invoke-OrchServeChatSend {
    param($Body, [string] $Root)
    $name=[string]$Body.name
    Assert-OrchThreadName $name | Out-Null
    $options=Get-OrchServeChatSendOptions -Body $Body -Root $Root
    $text=[string]$Body.text
    if ([string]::IsNullOrWhiteSpace($text) -and $options.Attachments.Count -eq 0) { Throw-Orch 3 'chat-send: text or an image is required' }
    if ($text.Length -gt 8000) { Throw-Orch 3 'chat-send: text is limited to 8000 characters' }
    $route=[string]$Body.route
    if ([string]::IsNullOrWhiteSpace($route)) { $route='auto' }
    $route=$route.ToLowerInvariant()
    if ($route -notin @('auto','deepseek','claude','codex')) { Throw-Orch 3 'chat-send: route must be auto|deepseek|claude|codex' }
    $isCodexChat=Test-OrchServeCodexChatTarget $Root $name
    if (($isCodexChat -or $name -ne 'grandplan') -and
        ($options.Attachments.Count -gt 0 -or -not [string]::IsNullOrWhiteSpace($options.ProfileId) -or $options.WorkerAuto -or $options.Workers.Count -gt 0)) {
        Throw-Orch 3 'chat-send: image and orchestrator options are only available on grandplan'
    }
    $draftId=''; $draft=''
    if ($null -ne $Body.PSObject.Properties['promptDraftId']) {
        $draftId=[string]$Body.promptDraftId
        if (-not [string]::IsNullOrWhiteSpace($draftId)) { $draft=Resolve-OrchPromptDraft -Root $Root -Id $draftId -OriginalText $text }
    }
    $clientSendId=''
    $hasClientSendId = $null -ne $Body.PSObject.Properties['clientSendId']
    if ($hasClientSendId) { $clientSendId=[string]$Body.clientSendId }
    if (-not $hasClientSendId) {
        return (Invoke-OrchServeChatSendCore -Body $Body -Root $Root -PromptDraft $draft)
    }
    if ([string]::IsNullOrWhiteSpace($clientSendId)) { Throw-Orch 3 'chat-send: clientSendId must be a UUID' }
    $clientSendId=ConvertTo-OrchChatSendNonceId $clientSendId
    $attachmentIds=@($options.Attachments | ForEach-Object { [string]$_.id })
    $hash=Get-OrchChatSendPayloadHash -Name $name -Text $text -Route $route -ProfileId $options.ProfileId `
        -WorkerAuto ([bool]$options.WorkerAuto) -Workers @($options.Workers) -AttachmentIds $attachmentIds -PromptDraftId $draftId
    $execute={
        param([string] $ServerId, [string] $Nonce, [string] $PayloadHash)
        $sent=Invoke-OrchServeChatSendCore -Body $Body -Root $Root -ClientSendId $Nonce `
            -PayloadHash $PayloadHash -ServerMessageId $ServerId -PromptDraft $draft
        return (New-OrchServeChatSendReceipt -Sent $sent -ClientSendId $Nonce -ServerMessageId $ServerId)
    }.GetNewClosure()
    return (Invoke-OrchChatSendIdempotent -Root $Root -ClientSendId $clientSendId -PayloadHash $hash -Name $name -Execute $execute)
}
