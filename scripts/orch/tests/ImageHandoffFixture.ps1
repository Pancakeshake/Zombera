# ImageHandoffFixture.ps1 - shared fake seams/helpers for the image-handoff suites.
# Dot-source ONLY after the production orch modules are imported; this file defines no
# production behaviour. Windows PowerShell 5.1 only. All state stays in test-state.

if (-not (Get-Command Read-OrchThreadMessages -ErrorAction SilentlyContinue)) {
    throw 'ImageHandoffFixture: import the production orch modules first'
}

$script:fakeMarker = 'TEST_IMAGE_HANDOFF_SEAMS'
$script:available = @{ local=$true; luna=$true; deepseek=$true }
$script:resolverCalls = New-Object System.Collections.Generic.List[object]
$script:resolverMode = 'normal'
$script:resolverCore = (Get-Command Resolve-OrchChatUploadIds).ScriptBlock
$script:allowStart = $false
$script:startAttempts = 0
$script:httpAttempts = 0
$script:systemCore = (Get-Command Add-OrchThreadSystem).ScriptBlock
$script:actionCore = (Get-Command Invoke-OrchThreadActions).ScriptBlock
$script:messageCore = (Get-Command Add-OrchThreadMessage).ScriptBlock
$script:interruptSource = ''
$script:interruptReplySource = ''
$script:interrupted = $false
$script:throwActionsOnce = $false

function Check([string] $Name, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $Name" }
    else { $script:failures++; Write-Host "  FAIL  $Name  $Detail" }
}
function Write-Text([string] $Path, [string] $Text) {
    $dir = [IO.Path]::GetDirectoryName($Path)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($Path, $Text, (New-Object Text.UTF8Encoding($false)))
}
function Write-Json([string] $Path, $Value) { Write-Text $Path ((ConvertTo-Json -InputObject $Value -Depth 10) + "`n") }

function Get-OrchMode {
    param([string] $Root)
    if ($script:fakeMarker -cne 'TEST_IMAGE_HANDOFF_SEAMS') { throw 'fixture mode seam lost' }
    return 'deepseek'
}
function Get-OrchWorkerAvailability {
    param([string] $Root, [string] $Id, [DateTime] $NowUtc = [DateTime]::UtcNow)
    if ($script:fakeMarker -cne 'TEST_IMAGE_HANDOFF_SEAMS') { throw 'fixture availability seam lost' }
    $models = @{ local='qwen2.5-coder:7b'; luna='gpt-6.2-astra'; deepseek='deepseek-flash' }
    $ok = [bool]$script:available[$Id]
    return [pscustomobject]@{ available=$ok; reason=$(if($ok){''}else{'fixture worker unavailable'}); provider=$(if($Id -eq 'luna'){'codex'}else{$Id}); model=$models[$Id] }
}
function Resolve-OrchChatUploadIds {
    param([string] $Root, [string[]] $Ids)
    if ($script:fakeMarker -cne 'TEST_IMAGE_HANDOFF_SEAMS') { throw 'fixture resolver seam lost' }
    $script:resolverCalls.Add(@($Ids))
    if ($script:resolverMode -eq 'throw') { throw 'RESOLVER_TRIPWIRE' }
    return (& $script:resolverCore -Root $Root -Ids $Ids)
}
function Start-Process {
    [CmdletBinding()]
    param([string] $FilePath, $ArgumentList, $WorkingDirectory, [switch] $PassThru, $WindowStyle,
        $RedirectStandardOutput, $RedirectStandardError)
    if ($script:fakeMarker -cne 'TEST_IMAGE_HANDOFF_SEAMS') { throw 'fixture process seam lost' }
    if (-not $script:allowStart) { $script:startAttempts++; throw 'PROVIDER_START_TRIPWIRE' }
    return Microsoft.PowerShell.Management\Start-Process @PSBoundParameters
}
function Invoke-WebRequest { $script:httpAttempts++; throw 'HTTP_TRIPWIRE' }
function Invoke-RestMethod { $script:httpAttempts++; throw 'HTTP_TRIPWIRE' }
function Add-OrchThreadSystem {
    param([string] $Root, [string] $Name, [string] $Text, [string] $SourceId = '', [string] $Ref = '', $Extra = $null, [int] $DedupeLast = 0)
    if ($script:fakeMarker -cne 'TEST_IMAGE_HANDOFF_SEAMS') { throw 'fixture system seam lost' }
    if (-not [string]::IsNullOrWhiteSpace($script:interruptSource) -and $SourceId -ceq $script:interruptSource -and -not $script:interrupted) {
        $script:interrupted = $true
        throw 'INJECTED_VISIBLE_LINE_INTERRUPTION'
    }
    return (& $script:systemCore -Root $Root -Name $Name -Text $Text -SourceId $SourceId -Ref $Ref -Extra $Extra -DedupeLast $DedupeLast)
}
function Invoke-OrchThreadActions {
    param([string] $Root, $Actions, [string] $SourceId = '', [string] $ParentMessageId = '',
        [string] $ParentClientSendId = '', [switch] $LegacyReply, $InputContext = $null)
    if ($script:fakeMarker -cne 'TEST_IMAGE_HANDOFF_SEAMS') { throw 'fixture action seam lost' }
    if ($script:throwActionsOnce) { $script:throwActionsOnce = $false; throw 'INJECTED_BEFORE_ACTIONS' }
    return (& $script:actionCore -Root $Root -Actions $Actions -SourceId $SourceId -ParentMessageId $ParentMessageId `
        -ParentClientSendId $ParentClientSendId -LegacyReply:$LegacyReply -InputContext $InputContext)
}
function Add-OrchThreadMessage {
    param([string] $Root, [string] $Name, [string] $From = 'system', [string] $Route = 'none',
        [string] $Text = '', [string] $RunDir = '', [string] $SessionId = '', [string] $Status = 'done',
        [string] $Ref = '', [string] $SourceId = '', [string] $Id = '', $Extra = $null, [int] $DedupeLast = 0)
    if ($script:fakeMarker -cne 'TEST_IMAGE_HANDOFF_SEAMS') { throw 'fixture message seam lost' }
    if (-not [string]::IsNullOrWhiteSpace($script:interruptReplySource) -and $From -ne 'user' -and $SourceId -ceq $script:interruptReplySource) {
        $script:interruptReplySource = ''
        throw 'INJECTED_BEFORE_REPLY'
    }
    return (& $script:messageCore -Root $Root -Name $Name -From $From -Route $Route -Text $Text -RunDir $RunDir `
        -SessionId $SessionId -Status $Status -Ref $Ref -SourceId $SourceId -Id $Id -Extra $Extra -DedupeLast $DedupeLast)
}
function Assert-FixtureSeams {
    foreach ($name in @('Get-OrchMode', 'Get-OrchWorkerAvailability', 'Resolve-OrchChatUploadIds',
        'Add-OrchThreadSystem', 'Invoke-OrchThreadActions', 'Add-OrchThreadMessage')) {
        if ((Get-Command $name).ScriptBlock.ToString().IndexOf('TEST_IMAGE_HANDOFF_SEAMS', [StringComparison]::Ordinal) -lt 0) {
            throw ('fixture seam replaced: ' + $name)
        }
    }
    if ((Get-Command Start-Process).ScriptBlock.ToString() -notmatch 'PROVIDER_START_TRIPWIRE' -or
        (Get-Command Invoke-WebRequest).ScriptBlock.ToString() -notmatch 'HTTP_TRIPWIRE' -or
        (Get-Command Invoke-RestMethod).ScriptBlock.ToString() -notmatch 'HTTP_TRIPWIRE') { throw 'lower tripwire replaced' }
}

function Set-WorkerConfig([bool] $Auto, [string[]] $Workers) {
    Write-Json (Join-Path $root 'usage\orchestrator-profiles.json') ([ordered]@{
        selectedProfile='gpt62-astra-high'; lowUsageThresholdPercent=15; workerAuto=$Auto; workers=@($Workers)
    })
}
function New-Upload {
    $bytes = $png + [byte[]]@(0, 0, 0, [byte]$script:uploadCounter)
    $script:uploadCounter++
    $result = Add-OrchChatUpload -Root $root -Body ([pscustomobject]@{
        name=('fixture-' + $script:uploadCounter + '.png'); mime='image/png'; data=[Convert]::ToBase64String($bytes)
    })
    return [string]$result.media.id
}
function New-Human {
    param([string] $Id, [string[]] $ImageIds = @(), [string] $Text = 'Please review the attached images.',
        [switch] $SkipNonce, [string] $NonceMessageId = '')
    $media = @()
    if (@($ImageIds).Count -gt 0) {
        $resolved = @(Resolve-OrchChatUploadIds -Root $root -Ids @($ImageIds))
        $media = @(Get-OrchThreadAttachmentPublicMetadata $resolved)
    }
    return (New-HumanRaw -Id $Id -Media $media -Text $Text -SkipNonce:$SkipNonce -NonceMessageId $NonceMessageId)
}
function New-HumanRaw {
    param([string] $Id, $Media = @(), [string] $Text = 'Please review this request.',
        [switch] $SkipNonce, [string] $NonceMessageId = '')
    $client = [guid]::NewGuid().ToString()
    $extra = @{ clientSendId=$client }
    if (@($Media).Count -gt 0) { $extra['media'] = @($Media) }
    $null = Add-OrchThreadMessage -Root $root -Name 'grandplan' -From 'user' -Route 'codex' -Text $Text -Id $Id -Extra $extra
    if (-not $SkipNonce) {
        $boundId = if ([string]::IsNullOrWhiteSpace($NonceMessageId)) { $Id } else { $NonceMessageId }
        $hash = Get-OrchChatSendPayloadHash -Name 'grandplan' -Text $Text -Route 'auto' -ProfileId '' -WorkerAuto $true -Workers @() -AttachmentIds @($Media | ForEach-Object { [string]$_.id })
        $null = Begin-OrchChatSendNonce -Root $root -ClientSendId $client -PayloadHash $hash -Name 'grandplan' -ServerMessageId $boundId
    }
    return [pscustomobject]@{ id=$Id; client=$client; media=@($Media); text=$Text }
}
function New-Actions([string] $Name, [string] $Text, [string] $Worker = '', $Extra = $null) {
    $action = [ordered]@{ action='thread-send'; name=$Name; text=$Text }
    if ($Worker) { $action['worker'] = $Worker }
    if ($null -ne $Extra) { foreach ($key in $Extra.Keys) { $action[$key] = $Extra[$key] } }
    return @([pscustomobject]$action)
}
function New-ReplyText($Actions) { 'REPLY: fake orchestrator answer' + "`n" + (ConvertTo-Json -InputObject ([ordered]@{ actions=@($Actions) }) -Compress -Depth 8) }
function Get-Captures([string] $Address = '') {
    $items = @(Get-ChildItem -LiteralPath $captureDir -Filter '*.json' -File -ErrorAction SilentlyContinue)
    if ([string]::IsNullOrWhiteSpace($Address)) { return $items }
    $out = @()
    foreach ($item in $items) {
        try { $record = ConvertFrom-Json ([IO.File]::ReadAllText($item.FullName, [Text.Encoding]::UTF8)) } catch { continue }
        if ([string]$record.address -ceq $Address) { $out += [pscustomobject]@{ Path=$item.FullName; Record=$record } }
    }
    return $out
}
function Wait-Captures([string] $Address, [int] $Count = 1, [int] $Seconds = 15) {
    $deadline = [DateTime]::UtcNow.AddSeconds($Seconds)
    do {
        $items = @(Get-Captures $Address)
        if ($items.Count -ge $Count) { return $items }
        Start-Sleep -Milliseconds 100
    } while ([DateTime]::UtcNow -lt $deadline)
    return @(Get-Captures $Address)
}
function Get-Ledger([string] $Run, $Actions) {
    return (Read-OrchThreadActionLedger -Root $root -SourceId ('gp:' + $Run) -Actions @($Actions))
}
function Set-HumanMedia([string] $Id, [string[]] $ImageIds) {
    $rows = @(Read-OrchThreadMessages -Root $root -Name 'grandplan')
    $out = @()
    foreach ($row in $rows) {
        if ([string]$row.id -ceq $Id) {
            $media = @()
            if (@($ImageIds).Count -gt 0) {
                $resolved = @(Resolve-OrchChatUploadIds -Root $root -Ids @($ImageIds))
                $media = @(Get-OrchThreadAttachmentPublicMetadata $resolved)
            }
            $row | Add-Member -NotePropertyName media -NotePropertyValue @($media) -Force
        }
        $out += (ConvertTo-Json -InputObject $row -Compress -Depth 12)
    }
    [IO.File]::WriteAllText((Get-OrchThreadPath $root 'grandplan'), (($out -join "`n") + "`n"), (New-Object Text.UTF8Encoding($false)))
}
