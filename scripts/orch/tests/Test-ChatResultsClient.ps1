# Test-ChatResultsClient.ps1 - executes the generated result-card and search modules in a
# Node VM with a synthetic DOM. Source fingerprints prove the generated client is the code
# under test. No browser, network, model or live state is involved.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$testBase = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\')
$outRoot = Join-Path $testBase ('chat-results-client-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
$null = New-Item -ItemType Directory -Path $outRoot -Force
$sourceFiles = @(
    'scripts\orch\OrchUsagePageChatResultCardsScript.ps1',
    'scripts\orch\OrchUsagePageChatSearchScript.ps1',
    'scripts\orch\OrchUsagePageChatResultsCss.ps1',
    'scripts\orch\OrchChatResultPaths.ps1',
    'scripts\orch\OrchChatResultEvidence.ps1',
    'scripts\orch\OrchChatJobs.ps1',
    'scripts\orch\OrchChatSearch.ps1',
    'scripts\orch\tests\ChatResults.fixture.js',
    'scripts\orch\tests\ChatResultsHarness.js'
)
function Get-Fingerprint {
    $parts = foreach ($rel in $sourceFiles) {
        $path = Join-Path $labRoot $rel
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { throw "missing source: $path" }
        ((Get-FileHash -Algorithm SHA256 -LiteralPath $path).Hash.ToLowerInvariant() + '  ' + $rel)
    }
    return ($parts -join "`n")
}
function Save-Text([string] $Path, [string] $Text) {
    [IO.File]::WriteAllText($Path, $Text, (New-Object Text.UTF8Encoding($false)))
}
$before = Get-Fingerprint
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageChatResultCardsScript.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageChatSearchScript.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageChatResultsCss.ps1')
$cardsJs = Get-OrchUsageChatResultCardsScript
$searchJs = Get-OrchUsageChatSearchScript
$cardsCss = Get-OrchUsageChatResultCardsCss
$searchCss = Get-OrchUsageChatSearchCss
if ([string]::IsNullOrWhiteSpace($cardsJs) -or [string]::IsNullOrWhiteSpace($searchJs)) { throw 'generated client module is empty' }
if ($cardsJs.Contains('/*__ORCH_CHAT_') -or $searchJs.Contains('/*__ORCH_CHAT_')) { throw 'generated client still has a placeholder' }
if ([string]::IsNullOrWhiteSpace($cardsCss) -or [string]::IsNullOrWhiteSpace($searchCss)) { throw 'generated CSS is empty' }
if (-not $cardsJs.Contains('__ORCH_CHAT_RESULT_CARDS__') -or -not $searchJs.Contains('__ORCH_CHAT_SEARCH__')) { throw 'module global is missing' }
$cardsPath = Join-Path $outRoot 'result-cards.js'
$searchPath = Join-Path $outRoot 'search.js'
Save-Text $cardsPath $cardsJs
Save-Text $searchPath $searchJs
Save-Text (Join-Path $outRoot 'result-cards.css') $cardsCss
Save-Text (Join-Path $outRoot 'search.css') $searchCss
$fixture = Join-Path $labRoot 'scripts\orch\tests\ChatResults.fixture.js'
$prior = $ErrorActionPreference
try {
    $ErrorActionPreference = 'Continue'
    $nodeOutput = @(& node $fixture $cardsPath $searchPath 2>&1)
    $nodeExit = $LASTEXITCODE
} finally { $ErrorActionPreference = $prior }
$after = Get-Fingerprint
$text = ($nodeOutput -join "`n")
$result = $null
try { $result = ConvertFrom-Json -InputObject $text -ErrorAction Stop } catch { }
$status = if ($before -ne $after) { 'INCONCLUSIVE_SOURCE_CHANGED' } elseif ($nodeExit -ne 0 -or $null -eq $result -or @($result.failures).Count -gt 0) { 'FAIL' } else { 'PASS' }
$checks = if ($null -ne $result) { [int]$result.checks } else { 0 }
$evidence = @(
    "status: $status"
    "utc: $([DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ssZ', [Globalization.CultureInfo]::InvariantCulture))"
    "nodeExit: $nodeExit"
    "checks: $checks"
    "moduleBytes: result-cards=$($cardsJs.Length) search=$($searchJs.Length)"
    "cssBytes: result-cards=$($cardsCss.Length) search=$($searchCss.Length)"
    'sourceFingerprintsBeforeAndAfter:'
    $before
    '--- after ---'
    $after
    'nodeOutput:'
    $text
    'limitations: Node VM with a synthetic DOM models DOM operations, fetch ordering and timers used by these modules; it does not prove browser layout, CSS paint, image decoding or real HttpListener serving.'
) -join "`n"
Save-Text (Join-Path $outRoot 'evidence.txt') $evidence
Write-Output $evidence
if ($status -eq 'INCONCLUSIVE_SOURCE_CHANGED') { throw 'inconclusive: a source file changed during the run' }
if ($status -ne 'PASS') { throw "client fixture failed: $text" }
exit 0
