# OrchThreadGrandPlanReply.ps1 - trusted reply lineage and action dispatch.

function Get-OrchThreadActionBlock {
    param([string] $Text)
    $empty = [pscustomobject]@{ ok=$false; actions=@(); error='no actions block' }
    if ([string]::IsNullOrWhiteSpace($Text)) { return $empty }
    $starts = @([regex]::Matches($Text, '\{\s*"actions"\s*:'))
    if ($starts.Count -eq 0) { return $empty }
    $start = $starts[$starts.Count - 1].Index; $depth = 0; $inString = $false; $escape = $false; $end = -1
    for ($i = $start; $i -lt $Text.Length; $i++) {
        $ch = $Text[$i]
        if ($inString) {
            if ($escape) { $escape = $false } elseif ($ch -eq '\') { $escape = $true } elseif ($ch -eq '"') { $inString = $false }
            continue
        }
        if ($ch -eq '"') { $inString = $true; continue }
        if ($ch -eq '{') { $depth++ } elseif ($ch -eq '}') { $depth--; if ($depth -eq 0) { $end = $i; break } }
    }
    if ($end -lt 0) { return [pscustomobject]@{ ok=$false; actions=@(); error='unbalanced actions block' } }
    try { $obj = ConvertFrom-Json -InputObject $Text.Substring($start, $end - $start + 1) -ErrorAction Stop }
    catch { return [pscustomobject]@{ ok=$false; actions=@(); error='malformed actions JSON' } }
    if ($null -eq $obj -or $null -eq $obj.PSObject.Properties['actions']) { return [pscustomobject]@{ ok=$false; actions=@(); error='no actions array' } }
    return [pscustomobject]@{ ok=$true; actions=@($obj.actions); error='' }
}

function Get-OrchGrandPlanReplyLineage {
    param([string] $Root, [string] $MessageId)
    $lineage = [pscustomobject]@{ parentMessageId=''; parentClientSendId=''; parentMedia=@()
        claimedMessageId=[string]$MessageId; rowFound=$false; fromUser=$false; nonceValid=$false; failure='' }
    if ([string]::IsNullOrWhiteSpace($MessageId)) { return $lineage }
    $parent = $null
    try {
        foreach ($row in @(Read-OrchThreadMessagesTail -Root $Root -Name 'grandplan' -Last 2000 -MaxBytes 1048576)) {
            if ([string]$row.id -ceq $MessageId) { $parent = $row; break }
        }
    } catch { return $lineage }
    if ($null -eq $parent) { return $lineage }
    $lineage.rowFound = $true
    if ([string]$parent.from -cne 'user') {
        $lineage.failure = 'the row is not a user message'
        return $lineage
    }
    $lineage.fromUser = $true
    $lineage.parentMessageId = $MessageId
    if ($null -ne $parent.PSObject.Properties['media'] -and $null -ne $parent.media) {
        $lineage.parentMedia = @($parent.media)
    }
    $clientId = [string]$parent.clientSendId
    if ([string]::IsNullOrWhiteSpace($clientId)) {
        $lineage.failure = 'the user message has no client nonce'
        return $lineage
    }
    $lineage.parentClientSendId = $clientId
    if (-not (Test-Path function:Read-OrchChatSendNonce)) {
        . (Join-Path $PSScriptRoot 'OrchChatSendNonces.ps1')
    }
    try { $nonce = Read-OrchChatSendNonce -Root $Root -ClientSendId $clientId } catch { $nonce = $null }
    if ($null -eq $nonce -or [string]$nonce.name -cne 'grandplan' -or [string]$nonce.messageId -cne $MessageId -or
        [string]$nonce.clientSendId -cne $clientId) {
        $lineage.failure = 'the user message nonce does not bind this message'
        return $lineage
    }
    $lineage.nonceValid = $true
    return $lineage
}

# Freeze only the validated original human row's ordered user-upload IDs. The reply's
# own provider media and every model-supplied path/id/field are deliberately ignored.
function Get-OrchGrandPlanReplyInputContext {
    param($Lineage)
    if ($null -eq $Lineage) { return (New-OrchThreadActionInputContext) }
    $claimedId = [string]$Lineage.claimedMessageId
    if (-not [bool]$Lineage.rowFound -or -not [bool]$Lineage.fromUser) {
        if ([string]::IsNullOrWhiteSpace($claimedId)) { return (New-OrchThreadActionInputContext) }
        $why = [string]$Lineage.failure
        if ([string]::IsNullOrWhiteSpace($why)) {
            $why = if (-not [bool]$Lineage.rowFound) { 'the claimed original human message is absent from the bounded lineage lookup' } else { 'the claimed original human message is not a user row' }
        }
        return (New-OrchThreadActionInputContext -Failure ('original human message ownership could not be verified: ' + $why))
    }
    $parentMessageId = [string]$Lineage.parentMessageId
    $parentClientSendId = [string]$Lineage.parentClientSendId
    $media = @()
    if ($null -ne $Lineage.PSObject.Properties['parentMedia'] -and $null -ne $Lineage.parentMedia) {
        $media = @($Lineage.parentMedia)
    }
    if (-not [bool]$Lineage.nonceValid) {
        if ($media.Count -eq 0) { return (New-OrchThreadActionInputContext) }
        $why = [string]$Lineage.failure
        if ([string]::IsNullOrWhiteSpace($why)) { $why = 'the user message nonce could not be verified' }
        return (New-OrchThreadActionInputContext -ParentMessageId $parentMessageId -ParentClientSendId $parentClientSendId `
            -Failure ('original human message ownership could not be verified: ' + $why))
    }
    if ($media.Count -eq 0) {
        return (New-OrchThreadActionInputContext -ParentMessageId $parentMessageId -ParentClientSendId $parentClientSendId)
    }
    if ($media.Count -gt 4) {
        return (New-OrchThreadActionInputContext -ParentMessageId $parentMessageId -ParentClientSendId $parentClientSendId `
            -Failure 'original human message has more than four registered images')
    }
    if (-not (Test-Path function:Test-OrchChatMediaId)) {
        . (Join-Path $PSScriptRoot 'OrchChatUploads.ps1')
    }
    $allowedMimes = @('image/png', 'image/jpeg', 'image/webp', 'image/gif')
    $ids = @()
    foreach ($item in $media) {
        if ($null -eq $item -or $null -eq $item.PSObject.Properties['id']) {
            return (New-OrchThreadActionInputContext -ParentMessageId $parentMessageId -ParentClientSendId $parentClientSendId `
                -Failure 'original human message image metadata is malformed')
        }
        $id = [string]$item.id
        $kind = [string]$item.kind
        $mime = [string]$item.mime
        $source = [string]$item.source
        if (-not (Test-OrchChatMediaId $id)) {
            return (New-OrchThreadActionInputContext -ParentMessageId $parentMessageId -ParentClientSendId $parentClientSendId `
                -Failure 'original human message image id is not an opaque registered id')
        }
        if ((-not [string]::IsNullOrWhiteSpace($kind) -and $kind -cne 'image') -or
            $source -cne 'user-upload' -or $allowedMimes -notcontains $mime) {
            return (New-OrchThreadActionInputContext -ParentMessageId $parentMessageId -ParentClientSendId $parentClientSendId `
                -Failure 'original human message image metadata is not a user upload')
        }
        $ids += $id
    }
    return (New-OrchThreadActionInputContext -ParentMessageId $parentMessageId -ParentClientSendId $parentClientSendId -ImageIds @($ids))
}

# Persist the action plan first so a recorded reply can always be reconciled.
function Invoke-OrchThreadGrandPlanReply {
    param([string] $Root, [string] $Text, [string] $RunDir = '', [string] $MessageId = '',
        [string] $Provider = 'deepseek', [string] $SessionId = '', $Usage = $null, [string] $Model = '', $Media = @(),
        [string] $ProfileId = '', [string] $RequestedProfile = '', [string] $EffectiveProfile = '', [string] $Effort = '',
        [string] $RoutingReason = '', [string] $Role = 'orchestrator')
    $key = $RunDir
    if ([string]::IsNullOrWhiteSpace($key)) { $key = $MessageId }
    if ([string]::IsNullOrWhiteSpace($key)) { $key = [guid]::NewGuid().ToString('N') }
    if ($Provider -notin @('deepseek','claude','codex','antigravity')) { $Provider = 'deepseek' }
    $reply = Get-OrchThreadReplyFromText $Text
    $extra = @{ provider=$Provider; role=$Role }
    if ($null -ne $Usage) { $extra.usage = $Usage }
    if ($Model) { $extra.model = $Model }; if ($ProfileId) { $extra.profileId = $ProfileId }
    if ($RequestedProfile) { $extra.requestedProfile = $RequestedProfile }; if ($EffectiveProfile) { $extra.effectiveProfile = $EffectiveProfile }
    if ($Effort) { $extra.effort = $Effort }; if ($RoutingReason) { $extra.routingReason = $RoutingReason }
    if (@($Media).Count -gt 0) { $extra.media = @($Media) }
    $sourceId = 'run:' + $key
    $actionSource = 'gp:' + $key
    $block = Get-OrchThreadActionBlock $Text
    $legacyReply = $false
    $lineage = Get-OrchGrandPlanReplyLineage -Root $Root -MessageId $MessageId
    $actionParentMessageId = [string]$lineage.parentMessageId
    $actionParentClientSendId = [string]$lineage.parentClientSendId
    if ($block.ok -and @($block.actions).Count -gt 0) {
        if (-not (Test-Path function:Read-OrchThreadActionLedger)) { . (Join-Path $PSScriptRoot 'OrchThreadActionLedger.ps1') }
        $ledgerPath = Get-OrchThreadActionLedgerPath $Root $actionSource
        $ledgerExists = [IO.File]::Exists($ledgerPath)
        $exists = $false
        $messages = @()
        if (-not $ledgerExists) {
            $messages = @(Read-OrchThreadMessages -Root $Root -Name 'grandplan')
            foreach ($message in $messages) {
                if ([string]$message.sourceId -ceq $sourceId) { $exists = $true; break }
            }
        }
        $legacyReply = $exists -and -not $ledgerExists
        $visibleIndices = @()
        if ($legacyReply) {
            for ($i = 1; $i -le @($block.actions).Count; $i++) {
                $actionLineId = $actionSource + ':action:' + [string]$i
                if (@($messages | Where-Object { [string]$_.sourceId -ceq $actionLineId }).Count -gt 0) { $visibleIndices += $i }
            }
        }
        # Only a brand-new ledger freezes the original human image input. An existing
        # ledger is authoritative: changed human/media rows can never rebind it.
        $inputContext = $null
        if (-not $legacyReply -and -not $ledgerExists) {
            try { $inputContext = Get-OrchGrandPlanReplyInputContext $lineage }
            catch {
                $inputContext = New-OrchThreadActionInputContext -ParentMessageId ([string]$lineage.parentMessageId) `
                    -ParentClientSendId ([string]$lineage.parentClientSendId) -Failure ([string]$_.Exception.Message)
            }
        }
        $prepared = Read-OrchThreadActionLedger -Root $Root -SourceId $actionSource -Actions $block.actions `
            -Legacy $legacyReply -LegacyVisibleIndices $visibleIndices -InputContext $inputContext `
            -ParentMessageId ([string]$lineage.parentMessageId) -ParentClientSendId ([string]$lineage.parentClientSendId)
        if ($null -ne $prepared.Ledger.PSObject.Properties['input']) {
            $actionParentMessageId = [string]$prepared.Ledger.input.parentMessageId
            $actionParentClientSendId = [string]$prepared.Ledger.input.parentClientSendId
        }
    }
    $added = Add-OrchThreadMessage -Root $Root -Name 'grandplan' -From $Provider -Route $Provider -Text $reply `
        -RunDir $RunDir -SessionId $SessionId -Status 'done' -SourceId $sourceId -Extra $extra
    if ($Provider -in @('codex', 'antigravity') -and $SessionId) { try { Set-OrchThreadProviderSession -Root $Root -Provider $Provider -SessionId $SessionId } catch { } }
    $count = 0; $recovered = 0; $repairedLines = 0
    if ($block.ok -and @($block.actions).Count -gt 0) {
        $actionRun = Invoke-OrchThreadActions -Root $Root -Actions $block.actions -SourceId $actionSource `
            -ParentMessageId $actionParentMessageId -ParentClientSendId $actionParentClientSendId -LegacyReply:$legacyReply
        $count = [int]$actionRun.attemptedCount
        $recovered = [int]$actionRun.recoveredCount
        $repairedLines = [int]$actionRun.repairedLines
    }
    return [pscustomobject]@{ Added=[bool]$added.Added; actions=$count; recovered=$recovered; repairedLines=$repairedLines; reply=$reply; provider=$Provider; sessionId=$SessionId }
}
