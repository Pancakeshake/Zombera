# Test-ChatPlayground.ps1 - Verification suite for the Chat Workflow Playground Controller.
# Checks HTML shell (no Transcript toggle, workflow command bar, fleet hold/refresh),
# CSS rules (subtle step/stalled animations, Transcript hidden), JS syntax (node --check),
# zero innerHTML, zero external URLs, and <500 line budgets.
$ErrorActionPreference = 'Stop'
$orchRoot = Split-Path -Parent $PSScriptRoot
$pass = 0; $fail = 0
function Assert-True {
    param([bool] $Cond, [string] $Name)
    if ($Cond) { $script:pass++; Write-Host "  PASS  $Name" }
    else       { $script:fail++; Write-Host "  FAIL  $Name" -ForegroundColor Red }
}

. (Join-Path $orchRoot 'OrchUsagePageHtml.ps1')
. (Join-Path $orchRoot 'OrchUsagePageChatHtml.ps1')
. (Join-Path $orchRoot 'OrchUsagePageScript.ps1')
. (Join-Path $orchRoot 'OrchPlaygroundData.ps1')
. (Join-Path $orchRoot 'OrchPlaygroundCss.ps1')
. (Join-Path $orchRoot 'OrchPlaygroundAnnotatorHtml.ps1')
. (Join-Path $orchRoot 'OrchPlaygroundAnnotatorScript.ps1')
. (Join-Path $orchRoot 'OrchPlaygroundScript.ps1')

$pgFiles = @(
    'OrchPlaygroundSessions.ps1', 'OrchPlaygroundData.ps1', 'OrchPlaygroundHtml.ps1', 'OrchPlaygroundCss.ps1',
    'OrchPlaygroundAnnotatorHtml.ps1', 'OrchPlaygroundAnnotatorDrawScript.ps1', 'OrchPlaygroundAnnotatorScript.ps1', 'OrchTopBarBugScript.ps1',
    'OrchPlaygroundModelScript.ps1', 'OrchPlaygroundRenderScript.ps1', 'OrchPlaygroundInspectorScript.ps1', 'OrchPlaygroundScript.ps1'
)
foreach ($f in $pgFiles) {
    $p = Join-Path $orchRoot $f
    $exists = Test-Path $p
    Assert-True $exists "file exists: $f"
    if ($exists) {
        $cnt = (Get-Content $p).Count
        Assert-True ($cnt -lt 500) "$f under 500 lines ($cnt)"
    }
}

$html = Get-OrchPlaygroundHtml -IsServer $true
Assert-True ($html.Contains('id="pg-workspace"')) 'playground root id present'
Assert-True (-not $html.Contains('pg-mode-transcript')) 'Transcript toggle removed from UI'
Assert-True (-not $html.Contains('id="pg-cmdbar"')) 'bottom workflow command bar removed from UI'
Assert-True ($html.Contains('id="pg-fleet-hold"') -and $html.Contains('id="pg-refresh-btn"')) 'fleet pause and refresh controls present'
Assert-True ($html.Contains('id="pg-systems-list"') -and $html.Contains('id="pg-jobs-list"')) 'left systems & jobs rail present'
Assert-True ($html.Contains('id="pg-edges"') -and $html.Contains('id="pg-nodes"')) 'canvas SVG edges and nodes container present'
Assert-True ($html.Contains('id="pg-inspector"')) 'right workflow controller drawer present'
Assert-True (-not $html.Contains('id="pg-activity"')) 'bottom recent activity bar removed from UI'
Assert-True ($html.Contains('id="pg-canvas-header"') -and $html.Contains('class="pg-canvas-title-wrap"')) 'canvas header uses inline title+tree-bar row'
Assert-True (-not $html.Contains('data-action="decide-answer"')) 'no forbidden static decide-answer attribute'
Assert-True (-not [regex]::IsMatch($html, 'https?://')) 'no external URLs in playground HTML'

$css = Get-OrchPlaygroundCss
Assert-True (-not [regex]::IsMatch($css, 'https?://')) 'no external URLs in playground CSS'
Assert-True ($css.Contains('#panel-chat #chat-view{display:none!important}')) 'legacy chat-view hidden completely'
Assert-True ($css.Contains('@keyframes pg-flow-dash')) 'subtle active arrow flow animation present'
Assert-True ($css.Contains('@keyframes pg-stall-edge')) 'subtle stalled arrow pulse animation present'
Assert-True ($css.Contains('@keyframes pg-stall-node')) 'subtle stalled node glow animation present'
Assert-True ($css.Contains('flex-wrap:nowrap') -and $css.Contains('flex:1 1 0%;min-width:0;overflow-x:auto')) 'canvas header keeps tree-bar inline beside title without wrapping underneath'
Assert-True ($css.Contains('prefers-reduced-motion')) 'reduced-motion accessibility guard present'

$js = Get-OrchPlaygroundScript
Assert-True (-not $js.Contains('innerHTML')) 'zero innerHTML in playground JS'
Assert-True (-not [regex]::IsMatch($js, 'https?://')) 'zero literal http(s):// in playground JS'
Assert-True ($js.Contains('window.__ORCH_CTRL__')) 'reads live server token from window.__ORCH_CTRL__'
Assert-True ($js.Contains('window.__orchPlaygroundSync')) 'live sync hook exported'
Assert-True ($js.Contains('decide-answer')) 'inspector decision answer action wired'
Assert-True ($js.Contains('chat-ask-close')) 'inspector 1-click decision dismiss wired'
Assert-True ($js.Contains('chat-send')) 'workflow command bar and inline thread reply wired'
Assert-True ($js.Contains('pg-edge-flow') -and $js.Contains('pg-edge-stalled')) 'animated edge classes emitted'
Assert-True ($js.Contains('nodeDrag') -and $js.Contains('state.nodePos')) 'individual node dragging with live arrow re-routing wired'
Assert-True ($js.Contains('/api/playground-live') -and $js.Contains('renderPlanList')) 'live Claude session & plan checklist wired'
Assert-True ($html.Contains('id="pg-annotator"') -and $html.Contains('data-ann-tool="bug"') -and $html.Contains('data-ann-tool="circle"') -and $html.Contains('id="pg-ann-back"') -and $html.Contains('id="pg-ann-expand"') -and $html.Contains('id="pg-ann-copy"') -and $html.Contains('Copy Annotated Image')) 'world-tree image annotator with Circle, Bug, Back, Fullscreen & Copy Annotated Image present'
$annCss = Get-OrchPlaygroundAnnotatorCss
Assert-True ($annCss.Contains('.pg-ann-overlay[hidden]{display:none!important}')) 'annotator overlay hidden attribute respected'
Assert-True ($annCss.Contains('--pg-card:#171b26')) 'annotator overlay defines self-contained --pg-* CSS vars for body portal'
Assert-True (-not [regex]::IsMatch($annCss, 'https?://')) 'no external URLs in annotator CSS'
$annJs = Get-OrchPlaygroundAnnotatorScript
Assert-True (-not $annJs.Contains('innerHTML')) 'zero innerHTML in annotator JS'
Assert-True (-not [regex]::IsMatch($annJs, 'https?://')) 'zero literal http(s):// in annotator JS'
Assert-True ($annJs.Contains('media\\chat\\blobs\\') -and $annJs.Contains('orch-dev')) 'annotator routes orch-dev bugs with valid media/chat/blobs path'
Assert-True ($annJs.Contains('buildCopyListText') -and $annJs.Contains('"text/plain"') -and $annJs.Contains('"image/png"')) 'annotator copies both annotated PNG and numbered text list to clipboard'
$bugJs = Get-OrchTopBarBugScript
Assert-True (-not $bugJs.Contains('innerHTML')) 'zero innerHTML in top-bar bug capture JS'
Assert-True (-not [regex]::IsMatch($bugJs, 'https?://')) 'zero literal http(s):// in top-bar bug capture JS'
Assert-True ($bugJs.Contains('orch-capture-ui') -and $bugJs.Contains('getDisplayMedia') -and $bugJs.Contains('__orchPlaygroundAnnotate')) 'top-bar bug capture supports WebView2, DisplayMedia, and Annotator handoff'
$usageHtmlSrc = Get-Content (Join-Path $orchRoot 'OrchUsagePageHtml.ps1') -Raw
Assert-True ($usageHtmlSrc.Contains('id="orch-bug-btn"') -and $usageHtmlSrc.Contains('id="theme-header-btn"')) 'top-bar bug button rendered next to theme toggle'
$fullJs = $script:OrchUsagePageJs
Assert-True ($fullJs.Contains('__orchPlaygroundAnnotate') -and $fullJs.Contains('/api/chat-media') -and $fullJs.Contains('attachmentIds') -and $fullJs.Contains('__orchTriggerUiBugMarker')) 'annotator upload, chat-send, and top-bar bug trigger wired'

$tmpJs = Join-Path $env:TEMP 'orch_pg_syntax_check.js'
[System.IO.File]::WriteAllText($tmpJs, $fullJs)
$nodeOut = & node --check $tmpJs 2>&1
$nodeCode = $LASTEXITCODE
Remove-Item $tmpJs -ErrorAction SilentlyContinue
Assert-True ($nodeCode -eq 0) "full page JS passes node --check ($nodeOut)"

$liveOrchRoot = 'A:\Zombera\artifacts\orch'
if (Test-Path $liveOrchRoot) {
    $pgData = Get-OrchPlaygroundData -Root $liveOrchRoot
    Assert-True (@($pgData.systems).Count -ge 7) "game systems in catalog ($(@($pgData.systems).Count))"
    Assert-True ($pgData.highlightCount -ge 1) "highlights loaded from live root ($($pgData.highlightCount))"
    Assert-True ($pgData.captureCount -ge 1) "capture thumbnails found ($($pgData.captureCount))"
}
. (Join-Path $orchRoot 'OrchAntigravityUsage.ps1')
$agySample = [pscustomobject]@{ available = $true; window5h = [pscustomobject]@{ total = 99200000 }; week = [pscustomobject]@{ total = 335100000 }; quota = [pscustomobject]@{ calibrated = $false; window5h = [pscustomobject]@{ known = $false }; weekly = [pscustomobject]@{ known = $false } } }
$agyChip = Format-OrchAntigravityChipValue $agySample
Assert-True ($agyChip -eq '99.2M 5h · 335.1M wk') "uncalibrated Antigravity chip shows live tokens ($agyChip)"

Write-Host "`nPlayground checks: $pass passed, $fail failed"
if ($fail -gt 0) { exit 1 }
