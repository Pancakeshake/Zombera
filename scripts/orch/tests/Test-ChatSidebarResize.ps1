# Test-ChatSidebarResize.ps1 - T22b: drag the chat sidebar edge, remember it safely.
# Windows PowerShell 5.1 only. Built-in cscript/JScript extracts and runs the pure JS width
# helpers, so no node/network is used. Every fixture is under the lab test-state.
[CmdletBinding()]
param([string] $StateRoot = '')
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$testState = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\') + '\'
if ([string]::IsNullOrWhiteSpace($StateRoot)) {
    $StateRoot = Join-Path (Join-Path $labRoot 'test-state') ('chat-sidebar-resize-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
}
function Assert-TestPath([string] $Path) {
    $full = [IO.Path]::GetFullPath($Path)
    if (-not $full.StartsWith($testState, [StringComparison]::OrdinalIgnoreCase)) {
        throw "refusing a path outside the lab test-state: $full"
    }
    return $full
}
$StateRoot = Assert-TestPath $StateRoot
$null = New-Item -ItemType Directory -Path $StateRoot -Force
function Write-Text([string] $Path, [string] $Text) {
    $full = Assert-TestPath $Path
    $dir = [IO.Path]::GetDirectoryName($full)
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    [IO.File]::WriteAllText($full, $Text, (New-Object Text.UTF8Encoding($false)))
}
$script:passes = 0
$script:failures = 0
function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}
function MustDetect([string] $What, [bool] $Good, [bool] $Broken) {
    Check ("must-detect: {0} (broken copy fails)" -f $What) (-not $Broken)
    Check ("{0} (real copy passes)" -f $What) $Good
}

. (Join-Path $PSScriptRoot 'ChatViewFixture.ps1')
foreach ($f in @('OrchUsagePageChatCss.ps1', 'OrchUsagePageChatHtml.ps1', 'OrchUsagePageChatScript.ps1')) {
    . (Join-Path $labRoot ('scripts\orch\' + $f))
}
$data = New-OrchChatViewFixture
$html = Get-OrchUsageChatTabHtml -Data $data -IncludeData
$css = Get-OrchUsageChatCss
$js = Get-OrchUsageChatScript
Write-Text (Join-Path $StateRoot 'page.html') ('<style>' + $css + '</style>' + $html + '<script>' + $js + '</script>')

function Test-LayoutVariables([string] $Css) {
    $base = [regex]::Match($Css, '(?sm)^\.chat-view\{(?:(?!\}).)*?grid-template-columns:\s*var\(--chat-sidebar-w,[^)]*\)[^;}]*minmax\(0,1fr\)\s*[;}]')
    $default = $Css.Contains('--chat-sidebar-w:250px')
    $mid = $Css.Contains('--chat-sidebar-w:218px')
    return ($base.Success -and $default -and $mid)
}
function Test-Handle([string] $Html) {
    $tag = [regex]::Match($Html, '<div\b[^>]*class="chat-sidebar-resizer"[^>]*>')
    if (-not $tag.Success) { return $false }
    $t = $tag.Value
    $aside = [regex]::Match($Html, '(?s)<aside class="chat-sidebar".*?</aside>')
    return ($aside.Success -and $aside.Value.Contains($t) -and
        $t.Contains('role="separator"') -and $t.Contains('aria-orientation="vertical"') -and
        $t.Contains('aria-valuemin="180"') -and $t.Contains('aria-valuemax="640"') -and
        $t.Contains('aria-valuenow="250"') -and $t.Contains('tabindex="0"'))
}
function Test-NarrowHides([string] $Css) {
    return [regex]::IsMatch($Css, '(?s)@media\s*\(max-width:760px\)\{(?:(?!@media).)*?\.chat-sidebar-resizer\{[^}]*display\s*:\s*none')
}
function Test-InteractionScript([string] $Js) {
    $needed = @('pointerdown', 'setPointerCapture', 'pointermove', 'pointerup', 'pointercancel',
        'ArrowLeft', 'ArrowRight', 'dblclick', 'orch.chatSidebarW', 'localStorage', 'try{',
        '__orchChatLive', 'applyWidth', 'matchMedia("(max-width:760px)")', 'removeProperty("--chat-sidebar-w")')
    foreach ($n in $needed) { if (-not $Js.Contains($n)) { return $false } }
    return ($Js -match 'function\s+clampSidebarWidth\s*\(' -and $Js -match 'function\s+readSidebarWidth\s*\(')
}

Write-Host 'chat sidebar resize: rendered handle, CSS column variable and narrow rule'
$baseOld = $css.Replace('grid-template-columns:var(--chat-sidebar-w,250px) minmax(0,1fr)', 'grid-template-columns:250px minmax(0,1fr)')
$noHandle = $html.Replace('class="chat-sidebar-resizer"', 'class="chat-sidebar-resizer-old"')
$noRole = $html.Replace(' role="separator"', '')
$noNarrow = $css.Replace('.chat-sidebar-resizer{display:none!important}', '')
MustDetect 'the base two-column rule is driven by --chat-sidebar-w' (Test-LayoutVariables $css) (Test-LayoutVariables $baseOld)
MustDetect 'the sidebar renders a separator handle' (Test-Handle $html) ((Test-Handle $noHandle) -or (Test-Handle $noRole))
MustDetect 'the drawer breakpoint hides the handle' (Test-NarrowHides $css) (Test-NarrowHides $noNarrow)
Check 'the handle is inside the sidebar' ((Test-Handle $html) -and -not $html.Contains('class="chat-rail"'))
Check 'the resizer CSS has a 6px col-resize hit area and a visible hover/drag line' (
    [regex]::IsMatch($css, '(?s)\.chat-sidebar-resizer\{[^}]*width\s*:\s*6px[^}]*cursor\s*:\s*col-resize') -and
    [regex]::IsMatch($css, '(?s)\.chat-sidebar-resizer:hover::before[^{]*\{[^}]*background\s*:\s*var\(--accent\)') -and
    $css.Contains('data-dragging="true"') -and $css.Contains('touch-action:none') -and $css.Contains('user-select:none'))
Check 'the script uses pointer capture, arrow keys, double-click reset and a live reapply hook' (Test-InteractionScript $js)
Check 'the stored key is read and written through try/catch helpers' (
    $js.Contains('SIDEBAR_KEY="orch.chatSidebarW"') -and
    [regex]::IsMatch($js, '(?s)function readStored\(\).*?try\{') -and
    [regex]::IsMatch($js, '(?s)function readSidebarWidth\(.*?try\{.*?getItem') -and
    [regex]::IsMatch($js, '(?s)function writeStored\([^)]*\).*?try\{.*?(setItem|removeItem)'))

Write-Host 'chat sidebar resize: clamp/parse helpers executed by cscript/JScript'
$marker = [regex]::Match($js, '(?s)/\* T22b width helpers:start \*/(.*?)/\* T22b width helpers:end \*/')
$helperBlock = ''
if ($marker.Success) { $helperBlock = $marker.Groups[1].Value }
$cscript = Join-Path $env:WINDIR 'System32\cscript.exe'
function Invoke-ClampProbe([string] $Block, [string] $Tag) {
    if ([string]::IsNullOrWhiteSpace($Block) -or -not (Test-Path -LiteralPath $cscript)) { return @() }
    $probe = Assert-TestPath (Join-Path $StateRoot ('clamp-' + $Tag + '.js'))
    $body = "var SIDEBAR_KEY=""orch.chatSidebarW"",SIDEBAR_MIN=180,SIDEBAR_HARD_MAX=640,SIDEBAR_DEFAULT=250;`r`n" + $Block + "`r`n" + @'
function line(v){WScript.Echo(String(v));}
line(clampSidebarWidth(5000,640,250));
line(clampSidebarWidth(20,640,250));
line(clampSidebarWidth("abc",640,250));
line(readSidebarWidth({getItem:function(){throw new Error("blocked");}},640,250));
line(readSidebarWidth({getItem:function(){return "5000";}},640,250));
'@
    Write-Text $probe $body
    $out = & $cscript '//nologo' '//E:JScript' $probe 2>&1
    if ($LASTEXITCODE -ne 0) { return @() }
    return @($out | ForEach-Object { ([string]$_).Trim() } | Where-Object { $_ -ne '' })
}
$clamp = @(Invoke-ClampProbe $helperBlock 'good')
$clampBroken = @(Invoke-ClampProbe ($helperBlock.Replace('Math.max(SIDEBAR_MIN,n)', 'n')) 'broken')
$clampOk = ($clamp.Count -eq 5 -and $clamp[0] -eq '640' -and $clamp[1] -eq '180' -and
    $clamp[2] -eq '250' -and $clamp[3] -eq '250' -and $clamp[4] -eq '640')
$clampBrokenOk = ($clampBroken.Count -eq 5 -and $clampBroken[1] -eq '180')
Check 'pure clamp: stored 5000 -> max 640' ($clamp.Count -ge 1 -and $clamp[0] -eq '640') ('got: ' + ($clamp -join ','))
Check 'pure clamp: stored 20 -> minimum 180' ($clamp.Count -ge 2 -and $clamp[1] -eq '180') ('got: ' + ($clamp -join ','))
Check 'pure clamp: stored "abc" -> default 250' ($clamp.Count -ge 3 -and $clamp[2] -eq '250') ('got: ' + ($clamp -join ','))
Check 'read survives localStorage.getItem throwing -> default 250' ($clamp.Count -ge 4 -and $clamp[3] -eq '250') ('got: ' + ($clamp -join ','))
Check 'read clamps a stored 5000 from storage -> max 640' ($clamp.Count -ge 5 -and $clamp[4] -eq '640') ('got: ' + ($clamp -join ','))
Check 'must-detect: removing the clamp makes stored 20 fail' (-not $clampBrokenOk) ('broken got: ' + ($clampBroken -join ','))

Write-Host ''
Write-Host "$script:passes passed, $script:failures failed. Evidence: $StateRoot"
if ($script:failures -gt 0) { exit 1 }
exit 0
