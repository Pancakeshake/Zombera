# Exercise composer profile, worker and image flows in the generated Chat client.
[CmdletBinding()]
param([string] $SourceRoot = '')
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
if ([string]::IsNullOrWhiteSpace($SourceRoot)) { $SourceRoot = $labRoot }
$SourceRoot = [IO.Path]::GetFullPath($SourceRoot).TrimEnd('\')
$allowedSource = @($labRoot, 'A:\ZomberaTemp\orch-lab-live-progress')
if ($allowedSource -notcontains $SourceRoot) { throw "SourceRoot not allowlisted: $SourceRoot" }
$outputRoot = Join-Path $labRoot 'test-state\composer-profiles'
$null = New-Item -ItemType Directory -Path $outputRoot -Force
$sourceFiles = @(
    'scripts\orch\OrchUsagePageChatScript.ps1',
    'scripts\orch\OrchUsagePageChatRailScript.ps1',
    'scripts\orch\OrchUsagePageChatMediaScript.ps1',
    'scripts\orch\OrchUsagePageChatSidebarScript.ps1',
    'scripts\orch\OrchUsagePageChatLogosScript.ps1',
    'scripts\orch\OrchUsagePageChatMarks.ps1',
    'scripts\orch\OrchUsagePageChatLogo.ps1',
    'scripts\orch\OrchUsagePageChatComposerScript.ps1',
    'scripts\orch\OrchUsagePageChatProgressScript.ps1',
    'scripts\orch\OrchUsagePageChatResultCardsScript.ps1',
    'scripts\orch\OrchUsagePageChatSearchScript.ps1',
    'scripts\orch\OrchUsagePageChatResultsCss.ps1',
    'scripts\orch\OrchUsagePageChatProgressScript.ps1',
    'scripts\orch\OrchUsagePageChatHtml.ps1',
    'scripts\orch\OrchUsagePageChatCss.ps1',
    'scripts\orch\OrchUsagePageChatComposerCss.ps1',
    'scripts\orch\OrchUsagePageChatPrototypeCss.ps1',
    'scripts\orch\OrchUsagePageChatComposerHtml.ps1',
    'scripts\orch\OrchUsagePageChatDate.ps1'
)
function Get-SourceFingerprint {
    $parts = foreach ($relative in $sourceFiles) {
        $path = Join-Path $SourceRoot $relative
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { throw "Missing input source: $path" }
        $hash = (Get-FileHash -Algorithm SHA256 -LiteralPath $path).Hash.ToLowerInvariant()
        "$hash  $relative"
    }
    return ($parts -join "`n")
}
function Save-Utf8([string] $Path, [string] $Text) {
    [IO.File]::WriteAllText($Path, $Text, (New-Object Text.UTF8Encoding($false)))
}

$before = Get-SourceFingerprint
. (Join-Path $SourceRoot 'scripts\orch\OrchUsagePageChatScript.ps1')
$clientJs = Get-OrchUsageChatScript
if ([string]::IsNullOrWhiteSpace($clientJs) -or $clientJs.Contains('/*__ORCH_CHAT_')) { throw 'Generated client script missing or has an unreplaced placeholder.' }
. (Join-Path $SourceRoot 'scripts\orch\OrchUsagePageChatHtml.ps1')
. (Join-Path $SourceRoot 'scripts\orch\OrchUsagePageChatCss.ps1')
$sampleChat = [ordered]@{
    serverMode = $true; selected = 'grandplan'; mode = 'claude'; root = $outputRoot
    sidebar = @([ordered]@{ group = 'Grand Orchestrator'; rows = @(
        [ordered]@{ name = 'grandplan'; title = 'Grand Orchestrator'; state = 'idle'; carrier = 'claude' }
    ) })
    threads = [ordered]@{ grandplan = @() }; info = @{}
    orch = [ordered]@{ ops = [ordered]@{ unity = $null; blender = @{ count = 0 }; balance = $null; weekly = $null; agents = @() }; holds = @(); queue = @(); decisions = @(); delegations = @(); fleet = @(); budget = '' }
}
$serverHtml = Get-OrchUsageChatTabHtml -Data ([ordered]@{ chat = $sampleChat }) -IncludeData
$composerCss = Get-OrchUsageChatCss
$sampleChat.serverMode = $false
$staticHtml = Get-OrchUsageChatTabHtml -Data ([ordered]@{ chat = $sampleChat }) -IncludeData
$htmlChecks = @(
    ($serverHtml.Contains('id="chat-profile"') -and $serverHtml.Contains('Orchestrator')),
    ($serverHtml.Contains('gpt62-astra-medium') -and $serverHtml.Contains('deepseek-flash') -and $serverHtml.Contains('claude55-opus-high') -and $serverHtml.Contains('gpt62-astra-high')),
    ($serverHtml.Contains('id="chat-worker-auto"') -and $serverHtml.Contains('value="local"') -and $serverHtml.Contains('value="luna"') -and $serverHtml.Contains('value="deepseek"')),
    ($serverHtml.Contains('id="chat-file-input"') -and $serverHtml.Contains('multiple') -and $serverHtml -notmatch '(?i)image/svg'),
    ($serverHtml.Contains('id="chat-attachments"') -and $serverHtml.Contains('id="chat-routing-notice"') -and $serverHtml.Contains('id="chat-send"')),
    ($serverHtml.Contains('id="chat-clean"') -and $serverHtml.Contains('id="chat-clean-preview"') -and $serverHtml.Contains('id="chat-clean-use"') -and $serverHtml.Contains('id="chat-clean-original"')),
    ($serverHtml.Contains('id="chat-search-mount"') -and $serverHtml.IndexOf('id="chat-search-mount"') -lt $serverHtml.IndexOf('id="chat-messages"') -and $serverHtml.Contains('id="chat-result-card-mount"')),
    ($serverHtml -notmatch 'id="chat-route"' -and $serverHtml.Contains('id="chat-pinned-row"') -and $serverHtml.Contains('id="chat-compose"')),
    ($staticHtml.Contains('Copy command') -and $staticHtml.Contains('id="chat-profile"')),
    ($composerCss.Contains('.chat-attachment img') -and $composerCss.Contains('.chat-routing-notice')),
    ($composerCss.Contains('.orch-rc') -and $composerCss.Contains('.orch-search'))
)
if (@($htmlChecks | Where-Object { -not $_ }).Count -gt 0) { throw ('Composer HTML/CSS check failed: ' + (ConvertTo-Json $htmlChecks -Compress)) }
$clientPath = Join-Path $outputRoot 'client.js'
Save-Utf8 $clientPath $clientJs
$fixturePath = Join-Path $labRoot 'scripts\orch\tests\ComposerProfiles.fixture.js'
$priorErrorAction = $ErrorActionPreference
try {
    $ErrorActionPreference = 'Continue'
    $nodeOutput = @(& node $fixturePath $clientPath 2>&1)
    $nodeExit = $LASTEXITCODE
} finally { $ErrorActionPreference = $priorErrorAction }
$after = Get-SourceFingerprint
$timestamp = [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ssZ', [Globalization.CultureInfo]::InvariantCulture)
$outputText = $nodeOutput -join "`n"
$nodeResult = $null
try { $nodeResult = ConvertFrom-Json -InputObject $outputText -ErrorAction Stop } catch { }
$status = if ($before -ne $after) { 'INCONCLUSIVE_SOURCE_CHANGED' } elseif ($nodeExit -ne 0) { 'FAIL' } else { 'PASS' }
$totalChecks = [int]$htmlChecks.Count + [int]$(if ($null -ne $nodeResult) { $nodeResult.checks } else { 0 })
$evidence = @(
    "status: $status"
    "utc: $timestamp"
    "sourceRoot: $SourceRoot"
    "nodeExit: $nodeExit"
    "htmlCssChecks: $($htmlChecks.Count) passed"
    "totalChecks: $totalChecks"
    'sourceFingerprintsBeforeAndAfter:'
    $before
    '--- after ---'
    $after
    'nodeOutput:'
    $outputText
    'limitations: Node vm with a synthetic DOM models the DOM operations used by this client; it does not prove browser layout, image decoding, or pixel rendering.'
) -join "`n"
Save-Utf8 (Join-Path $outputRoot 'composer-profiles-evidence.txt') $evidence
Write-Output $evidence
if ($status -eq 'INCONCLUSIVE_SOURCE_CHANGED') { throw 'Inconclusive: client source changed during the run.' }
if ($nodeExit -ne 0) { throw "Client runtime fixture failed with exit $nodeExit." }
