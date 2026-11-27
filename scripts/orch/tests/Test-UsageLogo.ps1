# Test-UsageLogo.ps1 - the Code Orchestrator icon in the page header and as the tab icon.
# Must-detect controls run first on deliberately broken copies. Every write stays under
# the lab test-state. Exit 0 only when every check passes. Windows PowerShell 5.1 only.
[CmdletBinding()]
param([string] $StateRoot = '')

$ErrorActionPreference = 'Stop'

# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot
Add-Type -AssemblyName System.Drawing
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
if ([string]::IsNullOrWhiteSpace($StateRoot)) {
    $StateRoot = Join-Path (Join-Path $labRoot 'test-state') ('usage-logo-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
}
$testState = [IO.Path]::GetFullPath((Join-Path $labRoot 'test-state')).TrimEnd('\') + '\'
function Assert-TestPath([string] $Path) {
    $full = [IO.Path]::GetFullPath($Path)
    if (-not $full.StartsWith($testState, [StringComparison]::OrdinalIgnoreCase)) {
        throw "refusing a path outside the lab test-state: $full"
    }
    return $full
}
$StateRoot = Assert-TestPath $StateRoot
$null = New-Item -ItemType Directory -Path $StateRoot -Force
$orch = Join-Path $labRoot 'scripts\orch\orch.ps1'
$assetDir = Join-Path $labRoot 'scripts\orch\assets'
$psExe = Join-Path $PSHOME 'powershell.exe'
$script:passes = 0
$script:failures = 0
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageLogo.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageChatCss.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageChatHtml.ps1')

function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}

function Quote-Arg([string] $A) {
    if ($A -match '[\s"]') { return '"' + ($A -replace '"', '\"') + '"' }
    return $A
}

function Start-Host([string[]] $HostArgs, [hashtable] $Vars = @{}) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $psExe
    $psi.Arguments = (@('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File') + $HostArgs | ForEach-Object { Quote-Arg $_ }) -join ' '
    $psi.WorkingDirectory = $labRoot
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    foreach ($k in $Vars.Keys) { $psi.EnvironmentVariables[$k] = $Vars[$k] }
    $p = New-Object System.Diagnostics.Process
    $p.StartInfo = $psi
    $null = $p.Start()
    $p.StandardInput.Close()
    return [pscustomobject]@{ Process = $p; Out = $p.StandardOutput.ReadToEndAsync(); Err = $p.StandardError.ReadToEndAsync() }
}

function Wait-Host($Hosted, [int] $Seconds) {
    $exited = $Hosted.Process.WaitForExit($Seconds * 1000)
    $out = ''; $err = ''
    try { if ($Hosted.Out.Wait(5000)) { $out = $Hosted.Out.Result } } catch { }
    try { if ($Hosted.Err.Wait(5000)) { $err = $Hosted.Err.Result } } catch { }
    $code = -999; if ($Hosted.Process.HasExited) { $code = $Hosted.Process.ExitCode }
    return [pscustomobject]@{ exit = $code; out = $out; err = $err; exited = $exited }
}

function Invoke-OrchAt([string] $OrchPath, [string] $Root, [string[]] $OrchArgs, [hashtable] $Vars = @{}) {
    $all = @($OrchPath) + $OrchArgs + @('-StateRoot', $Root)
    return (Wait-Host (Start-Host $all $Vars) 180)
}

function New-Case([string] $Name) {
    $dir = Assert-TestPath (Join-Path $StateRoot $Name)
    $null = New-Item -ItemType Directory -Path $dir -Force
    $null = New-Item -ItemType Directory -Path (Join-Path $dir 'claude\A--Zombera-fixture') -Force
    $null = New-Item -ItemType Directory -Path (Join-Path $dir 'bridge') -Force
    return $dir
}

function Get-Vars([string] $CaseRoot) {
    return @{
        ORCH_TEST_USAGE_CLAUDE_ROOTS = (Join-Path $CaseRoot 'claude\A--Zombera-fixture')
        ORCH_TEST_USAGE_BRIDGE_ROOTS = (Join-Path $CaseRoot 'bridge')
        ORCH_TEST_USAGE_EDITOR_JOB = (Join-Path $CaseRoot 'last-job.txt')
        ORCH_TEST_USAGE_HIDE_NVIDIA_SMI = '1'
    }
}

function New-Page([string] $CaseRoot) {
    $r = Invoke-OrchAt $orch $CaseRoot @('usage', '-Html') (Get-Vars $CaseRoot)
    $path = Join-Path $CaseRoot 'usage\index.html'
    $text = ''
    if ([IO.File]::Exists($path)) { $text = [IO.File]::ReadAllText($path) }
    return [pscustomobject]@{ exit = $r.exit; err = $r.err; text = $text; path = $path }
}

function Test-IconLink([string] $Html) {
    $links = [regex]::Matches($Html, '(?is)<link\b[^>]*\brel\s*=\s*["'']icon["''][^>]*>')
    if ($links.Count -ne 1) { return $false }
    $link = $links[0].Value
    if ($link -notmatch '(?is)\btype\s*=\s*["'']image/png["'']') { return $false }
    return ($link -match '(?is)\bhref\s*=\s*["'']data:image/png;base64,[A-Za-z0-9+/=]+["'']')
}

function Test-HeaderImg([string] $Html) {
    $h = [regex]::Match($Html, '(?is)<header\b[^>]*class\s*=\s*["'']top["''][^>]*>(.*?)</header>')
    if (-not $h.Success) { return $false }
    $body = $h.Groups[1].Value
    $img = [regex]::Match($body, '(?is)<img\b[^>]*class\s*=\s*["'']brand-icon["''][^>]*>')
    if (-not $img.Success) { return $false }
    if ($img.Value -notmatch '(?is)\bsrc\s*=\s*["'']data:image/png;base64,[A-Za-z0-9+/=]+["'']') { return $false }
    if ($img.Value -notmatch '(?is)\bwidth\s*=\s*["'']32["'']') { return $false }
    if ($img.Value -notmatch '(?is)\bheight\s*=\s*["'']32["'']') { return $false }
    $h1 = $body.IndexOf('<h1>ORCH / LAB</h1>')
    $pos = $body.IndexOf($img.Value)
    return ($h1 -ge 0 -and $pos -ge 0 -and $pos -lt $h1)
}

function Test-NoLogoImages([string] $Html) {
    $icons = [regex]::Matches($Html, '(?is)<link\b[^>]*\brel\s*=\s*["'']icon["'']').Count
    $imgs = [regex]::Matches($Html, '(?is)<img\b').Count
    return ($icons -eq 0 -and $imgs -eq 0)
}

function Test-NoExternalImageUrl([string] $Html) {
    $urls = @()
    foreach ($m in [regex]::Matches($Html, '(?is)<img\b[^>]*\bsrc\s*=\s*["'']([^"'']+)["'']')) { $urls += $m.Groups[1].Value }
    foreach ($m in [regex]::Matches($Html, '(?is)<link\b[^>]*\brel\s*=\s*["'']icon["''][^>]*\bhref\s*=\s*["'']([^"'']+)["'']')) { $urls += $m.Groups[1].Value }
    foreach ($m in [regex]::Matches($Html, '(?is)url\(\s*["'']?([^"'')]+)')) { $urls += $m.Groups[1].Value }
    foreach ($u in $urls) {
        if ($u -match '^(?i)(?:file:|https?://|//)') { return $false }
    }
    return $true
}

function Test-LogoPng([string] $Path, [int] $Width, [int] $Height, [int] $Limit = 25600) {
    if (-not [IO.File]::Exists($Path)) { return $false }
    $file = Get-Item -LiteralPath $Path
    if ($file.Length -ge $Limit) { return $false }
    $bmp = $null
    try {
        $bmp = New-Object System.Drawing.Bitmap -ArgumentList $Path
        return ($bmp.Width -eq $Width -and $bmp.Height -eq $Height)
    } catch { return $false } finally { if ($null -ne $bmp) { $bmp.Dispose() } }
}

function Test-NoExternalPage([string] $Html) {
    return (-not [regex]::IsMatch($Html, '(?i)https?://') -and -not [regex]::IsMatch($Html, '(?i)<script\s+src'))
}

function New-ProviderChatFixture {
    param([switch] $Topics)
    $stamp = [DateTime]::UtcNow.ToString('yyyy-MM-ddTHH:mm:ssZ', [Globalization.CultureInfo]::InvariantCulture)
    $rows = @(
        [ordered]@{ name = 'grandplan'; title = 'Grand Orchestrator'; state = 'working'; carrier = 'claude'; driver = 'claude'; depth = 0; parent = ''; lastUtc = $stamp; hasChildren = $true },
        [ordered]@{ name = 'claude-chat'; title = 'Claude chat'; state = 'idle'; carrier = 'claude'; driver = 'claude'; depth = 1; parent = 'grandplan'; lastUtc = $stamp; hasChildren = $true },
        [ordered]@{ name = 'deep-thread'; title = 'DeepSeek thread'; state = 'idle'; carrier = 'deepseek'; driver = 'deepseek'; depth = 2; parent = 'claude-chat'; lastUtc = $stamp },
        [ordered]@{ name = 'fleet-j1'; title = 'fleet job j1'; state = 'idle'; carrier = 'deepseek'; driver = 'deepseek'; depth = 2; parent = 'claude-chat'; lastUtc = $stamp },
        [ordered]@{ name = 'run-20261106-120000-1'; title = 'bridge run'; state = 'idle'; carrier = 'deepseek'; driver = 'deepseek'; depth = 2; parent = 'claude-chat'; lastUtc = $stamp },
        [ordered]@{ name = 'lab-run-20261106-130000-2'; title = 'lab run'; state = 'idle'; carrier = 'deepseek'; driver = 'deepseek'; depth = 2; parent = 'claude-chat'; lastUtc = $stamp }
    )
    $chat = [ordered]@{
        generatedUtc = $stamp; serverMode = $false; mode = 'deepseek'; selected = 'grandplan'; root = ''; chatsError = ''
        sidebar = @([ordered]@{ group = 'Grand Orchestrator'; rows = $rows }); board = @() ; info = [ordered]@{}; threads = [ordered]@{}; orch = [ordered]@{}
    }
    if ($Topics) {
        $assign = [ordered]@{}
        foreach ($r in $rows) { $assign[[string]$r.name] = [ordered]@{ topic = 'Orchestration & tooling' } }
        $chat['topics'] = [ordered]@{
            labels = @('Orchestration & tooling')
            topics = @([ordered]@{ id = 'orchestration-tooling'; label = 'Orchestration & tooling' })
            assign = $assign; related = [ordered]@{}
        }
    }
    return $chat
}

function Get-ChatRowSegment([string] $Html, [string] $Name) {
    $needle = 'data-chat-node="' + $Name + '"'
    $at = $Html.IndexOf($needle, [StringComparison]::Ordinal)
    if ($at -lt 0) { return '' }
    $end = $Html.IndexOf('data-chat-node="', $at + $needle.Length, [StringComparison]::Ordinal)
    if ($end -lt 0) { $end = $Html.Length }
    return $Html.Substring($at, $end - $at)
}

function Get-ChatRowMarkTag([string] $Html, [string] $Name) {
    $segment = Get-ChatRowSegment $Html $Name
    return [regex]::Match($segment, '<span class="provider-mark[^"]*"[^>]*>')
}

function Test-ChatProviderLogos([string] $Html) {
    $problems = @()
    $expected = [ordered]@{
        'grandplan' = 'root'; 'claude-chat' = 'claude'; 'deep-thread' = 'deepseek'
        'fleet-j1' = 'deepseek'; 'run-20261106-120000-1' = 'deepseek'; 'lab-run-20261106-130000-2' = 'deepseek'
    }
    foreach ($name in @($expected.Keys)) {
        $kind = [string]$expected[$name]
        $segment = Get-ChatRowSegment $Html $name
        $mark = Get-ChatRowMarkTag $Html $name
        if (-not $mark.Success) { $problems += ($name + ': no provider mark'); continue }
        $classMatch = [regex]::Match($mark.Value, 'class="([^"]*)"')
        $classes = @($classMatch.Groups[1].Value -split '\s+')
        if ($kind -eq 'root') {
            if ($classes -notcontains 'provider-root') { $problems += ($name + ': expected the orch root mark, got [' + ($classes -join ' ') + ']') }
            if ($classes -contains 'ico-claude' -or $classes -contains 'ico-deepseek') { $problems += ($name + ': root used a provider logo class') }
            if ($segment.Contains('<svg')) { $problems += ($name + ': root used the SVG fallback') }
        } elseif ($kind -eq 'claude') {
            if ($classes -notcontains 'ico-claude') { $problems += ($name + ': expected the Claude logo, got [' + ($classes -join ' ') + ']') }
            if ($classes -contains 'ico-deepseek') { $problems += ($name + ': Claude row used the DeepSeek logo') }
            if ($segment.Contains('<svg')) { $problems += ($name + ': Claude row used the SVG fallback') }
        } else {
            if ($classes -notcontains 'ico-deepseek') { $problems += ($name + ': expected the DeepSeek logo, got [' + ($classes -join ' ') + ']') }
            if ($classes -contains 'ico-claude') { $problems += ($name + ': DeepSeek row used the Claude logo') }
            if ($segment.Contains('<svg')) { $problems += ($name + ': DeepSeek row used the SVG fallback') }
        }
    }
    return [pscustomobject]@{ Ok = ($problems.Count -eq 0); Detail = ($problems -join '; ') }
}

function Set-ChatRowMarkClass([string] $Html, [string] $Name, [string] $Class) {
    $segment = Get-ChatRowSegment $Html $Name
    $mark = [regex]::Match($segment, '<span class="provider-mark[^"]*"[^>]*>')
    if (-not $mark.Success) { return $Html }
    $newTag = $mark.Value -replace 'class="[^"]*"', ('class="' + $Class + '"')
    $newSegment = $segment.Substring(0, $mark.Index) + $newTag + $segment.Substring($mark.Index + $mark.Length)
    return $Html.Replace($segment, $newSegment)
}

function Get-HeaderMarkTag([string] $Html) {
    $header = [regex]::Match($Html, '(?s)<header class="chat-head"[^>]*>.*?</header>')
    if (-not $header.Success) { return [regex]::Match('', '<span class="provider-mark') }
    return [regex]::Match($header.Value, '<span class="provider-mark[^"]*"[^>]*>')
}

Write-Host 'logo: build the page and inspect its head and header'
$case = New-Case 'page'
$page = New-Page $case
Check 'usage -Html exits 0 with the logo assets present' ($page.exit -eq 0 -and -not [string]::IsNullOrWhiteSpace($page.text)) "exit=$($page.exit) $($page.err)"
if ([string]::IsNullOrWhiteSpace($page.text)) { Write-Host "FAILED: no page"; exit 1 }
$html = $page.text

Write-Host 'must-detect: tab icon link'
$brokenLink = $html.Replace('rel="icon"', 'rel="shortcut icon"')
Check 'broken copy (rel="shortcut icon") is rejected' (-not (Test-IconLink $brokenLink))
Check 'the page has exactly one rel="icon" with a data PNG href' (Test-IconLink $html)
Check 'the tab icon is the 64 px asset' ($html.Contains('href="' + (Get-OrchUsageLogoDataUri 'orch-icon-64') + '"'))

Write-Host 'must-detect: header image before the title'
$brokenOrder = $html.Replace('<img class="brand-icon"', '<h1>ORCH / LAB</h1><img class="brand-icon"')
Check 'broken copy (h1 before the image) is rejected' (-not (Test-HeaderImg $brokenOrder))
$brokenHeaderSrc = $html -replace '(<img class="brand-icon"[^>]*\bsrc=")data:image/png;base64,[^"]*(")', '${1}assets/orch-icon-96.png${2}'
Check 'broken copy (file path instead of data URI) is rejected' (-not (Test-HeaderImg $brokenHeaderSrc))
Check 'the header img is before the h1 and uses a data URI' (Test-HeaderImg $html)
Check 'the header icon is the 96 px asset' ($html.Contains('src="' + (Get-OrchUsageLogoDataUri 'orch-icon-96') + '"'))

Write-Host 'must-detect: no external image URL'
$brokenExternal = $html -replace '(<img class="brand-icon"[^>]*\bsrc=")data:image/png;base64,[^"]*(")', '${1}file:///C:/code-orch.png${2}'
Check 'broken copy (file: image URL) is rejected' (-not (Test-NoExternalImageUrl $brokenExternal))
Check 'the page has no file: or http image URL' (Test-NoExternalImageUrl $html)

Write-Host 'T22f: provider logos on chat rows'
$parentHtml = Get-OrchUsageChatTabHtml -Data ([ordered]@{ chat = (New-ProviderChatFixture) }) -IncludeData
$parentLogos = Test-ChatProviderLogos $parentHtml
Check 'by parent: every DeepSeek row, every Claude row and the root show their real mark' $parentLogos.Ok $parentLogos.Detail
$topicHtml = Get-OrchUsageChatTabHtml -Data ([ordered]@{ chat = (New-ProviderChatFixture -Topics) }) -IncludeData
$topicLogos = Test-ChatProviderLogos $topicHtml
Check 'by topic: every DeepSeek row, every Claude row and the root show their real mark' $topicLogos.Ok $topicLogos.Detail

$rootHeaderChat = New-ProviderChatFixture
$rootHeader = Get-HeaderMarkTag (Get-OrchUsageChatTabHtml -Data ([ordered]@{ chat = $rootHeaderChat }) -IncludeData)
Check 'the Grand Orchestrator header uses the orch mark' ($rootHeader.Success -and $rootHeader.Value.Contains('provider-root') -and -not $rootHeader.Value.Contains('ico-claude') -and -not $rootHeader.Value.Contains('ico-deepseek')) $rootHeader.Value
$deepHeaderChat = New-ProviderChatFixture
$deepHeaderChat.selected = 'deep-thread'
$deepHeader = Get-HeaderMarkTag (Get-OrchUsageChatTabHtml -Data ([ordered]@{ chat = $deepHeaderChat }) -IncludeData)
Check 'a DeepSeek thread header uses the DeepSeek logo' ($deepHeader.Success -and $deepHeader.Value.Contains('ico-deepseek') -and -not $deepHeader.Value.Contains('ico-claude')) $deepHeader.Value

$brokenClaude = Set-ChatRowMarkClass $parentHtml 'deep-thread' 'provider-mark driver-claude provider-logo ico ico-claude'
$brokenClaudeResult = Test-ChatProviderLogos $brokenClaude
Check 'must-detect: a DeepSeek row given the Claude mark is rejected and names the row' ((-not $brokenClaudeResult.Ok) -and $brokenClaudeResult.Detail -match 'deep-thread') $brokenClaudeResult.Detail
$brokenSvg = Set-ChatRowMarkClass $parentHtml 'deep-thread' 'provider-mark driver-deepseek'
$brokenSvgResult = Test-ChatProviderLogos $brokenSvg
Check 'must-detect: a DeepSeek row left on the SVG mark is rejected and names the row' ((-not $brokenSvgResult.Ok) -and $brokenSvgResult.Detail -match 'deep-thread') $brokenSvgResult.Detail

$deepUri = Get-OrchUsageLogoDataUri 'deepseek-logo-64'
$claudeUri = Get-OrchUsageLogoDataUri 'claude-logo-64'
$orchUri = Get-OrchUsageLogoDataUri 'orch-icon-64'
Check 'the page embeds the DeepSeek logo data URI exactly as the helper returns it' ((-not [string]::IsNullOrWhiteSpace($deepUri)) -and $html.Contains($deepUri)) ''
Check 'the page embeds the Claude logo data URI exactly as the helper returns it' ((-not [string]::IsNullOrWhiteSpace($claudeUri)) -and $html.Contains($claudeUri)) ''
Check 'each provider logo data URI appears exactly once in the page' (([regex]::Matches($html, [regex]::Escape($deepUri))).Count -eq 1 -and ([regex]::Matches($html, [regex]::Escape($claudeUri))).Count -eq 1) ("deep=" + ([regex]::Matches($html, [regex]::Escape($deepUri))).Count + " claude=" + ([regex]::Matches($html, [regex]::Escape($claudeUri))).Count)
Check 'the chat CSS maps the root mark to the orch icon' ($html.Contains('--provider-orch:url(' + $orchUri + ')') -and $html.Contains('.provider-mark.provider-root{background-image:var(--provider-orch)}')) ''
Check 'the page has no http(s) URL and no script src' (Test-NoExternalPage $html) ''

$missingLogoRoot = Assert-TestPath (Join-Path $StateRoot 'missing-logo-assets')
$null = New-Item -ItemType Directory -Path $missingLogoRoot -Force
$savedLogoRoot = $script:OrchUsageLogoRoot
$savedLogoCache = $script:OrchUsageLogoCache
$missingMark = ''
try {
    $script:OrchUsageLogoRoot = $missingLogoRoot
    $script:OrchUsageLogoCache = @{}
    $missingMark = Get-OrchUsageProviderMark 'deepseek'
} finally {
    $script:OrchUsageLogoRoot = $savedLogoRoot
    $script:OrchUsageLogoCache = $savedLogoCache
}
Check 'a missing DeepSeek logo falls back to the SVG mark' ($missingMark.Contains('<svg') -and $missingMark.Contains('aria-label="DeepSeek"') -and -not $missingMark.Contains('ico-deepseek')) $missingMark

Write-Host 'must-detect: missing asset folder'
Check 'broken copy (assets present) still has an image' (-not (Test-NoLogoImages $html))
$copyRoot = Assert-TestPath (Join-Path $StateRoot 'missing')
if (Test-Path -LiteralPath $copyRoot) { Remove-Item -LiteralPath $copyRoot -Recurse -Force }
$null = New-Item -ItemType Directory -Path $copyRoot -Force
Copy-Item -LiteralPath (Join-Path $labRoot 'scripts') -Destination (Join-Path $copyRoot 'scripts') -Recurse -Force
$copyAssets = Assert-TestPath (Join-Path $copyRoot 'scripts\orch\assets')
Check 'the copied assets folder exists before deletion' (Test-Path -LiteralPath $copyAssets)
Remove-Item -LiteralPath $copyAssets -Recurse -Force
$copyOrch = Join-Path $copyRoot 'scripts\orch\orch.ps1'
$missingState = Join-Path $StateRoot 'missing-state'
$missing = Invoke-OrchAt $copyOrch $missingState @('usage', '-Html') (Get-Vars $case)
$missingPage = Join-Path $missingState 'usage\index.html'
Check 'the copied orch exits 0 with no assets folder' ($missing.exit -eq 0) "exit=$($missing.exit) $($missing.err)"
Check 'the copied page still builds' ([IO.File]::Exists($missingPage)) $missing.err
if ([IO.File]::Exists($missingPage)) {
    $missingText = [IO.File]::ReadAllText($missingPage)
    Check 'the page with no assets has no img and no icon link' (Test-NoLogoImages $missingText)
    Check 'the page with no assets has no file: or http image URL' (Test-NoExternalImageUrl $missingText)
    Check 'the page with no assets has no http(s) URL and no script src' (Test-NoExternalPage $missingText) ''
    Check 'the page with no assets reports no error' ($missing.err -notmatch '(?i)exception|error') $missing.err
}

Write-Host 'must-detect: derived PNG checks'
$badDir = Assert-TestPath (Join-Path $StateRoot 'assets-bad')
$null = New-Item -ItemType Directory -Path $badDir -Force
# The original source logo is intentionally not committed; synthesise an over-25 KB 96x96 PNG
# so the size gate is still must-detected without reading any file outside the test state.
$big = New-Object System.Drawing.Bitmap 96, 96
$rnd = New-Object System.Random 20261105
for ($y = 0; $y -lt 96; $y++) {
    for ($x = 0; $x -lt 96; $x++) { $big.SetPixel($x, $y, [System.Drawing.Color]::FromArgb($rnd.Next(256), $rnd.Next(256), $rnd.Next(256), $rnd.Next(256))) }
}
$big.Save((Join-Path $badDir 'orch-icon-96.png'), [System.Drawing.Imaging.ImageFormat]::Png)
$big.Dispose()
Copy-Item -LiteralPath (Join-Path $assetDir 'orch-icon-64.png') -Destination (Join-Path $badDir 'orch-icon-96-small.png') -Force
Check 'broken copy (over 25 KB) is rejected' (-not (Test-LogoPng (Join-Path $badDir 'orch-icon-96.png') 96 96))
Check 'broken copy (wrong dimensions) is rejected' (-not (Test-LogoPng (Join-Path $badDir 'orch-icon-96-small.png') 96 96))
$icon64 = Join-Path $assetDir 'orch-icon-64.png'
$icon96 = Join-Path $assetDir 'orch-icon-96.png'
$wordmark = Join-Path $assetDir 'orch-wordmark-h80.png'
Check 'orch-icon-64.png exists, is under 25 KB and decodes to 64x64' (Test-LogoPng $icon64 64 64)
Check 'orch-icon-96.png exists, is under 25 KB and decodes to 96x96' (Test-LogoPng $icon96 96 96)
Check 'orch-wordmark-h80.png exists and is under 25 KB' ([IO.File]::Exists($wordmark) -and (Get-Item -LiteralPath $wordmark).Length -lt 25600)
foreach ($name in @('orch-icon-64.png', 'orch-icon-96.png', 'orch-wordmark-h80.png')) {
    $file = Get-Item -LiteralPath (Join-Path $assetDir $name)
    Write-Host ("  asset {0} {1} bytes" -f $name, $file.Length)
}

Write-Host 'helper: cached data URI'
$first = Get-OrchUsageLogoDataUri 'orch-icon-64'
$second = Get-OrchUsageLogoDataUri 'orch-icon-64'
Check 'the helper returns a PNG data URI' ($first -match '^data:image/png;base64,[A-Za-z0-9+/=]+$')
Check 'the helper caches per process' ($first -eq $second -and $script:OrchUsageLogoCache.ContainsKey('orch-icon-64'))
Check 'a missing logo name returns nothing' ($null -eq (Get-OrchUsageLogoDataUri 'does-not-exist'))

$previewDir = Assert-TestPath (Join-Path (Join-Path $labRoot 'test-state') 'preview')
$null = New-Item -ItemType Directory -Path $previewDir -Force
$preview = Join-Path $previewDir 'logo.html'
[IO.File]::Copy($page.path, $preview, $true)
$previewBytes = (Get-Item -LiteralPath $preview).Length
Check 'the preview page exists and is under 2 MB' ([IO.File]::Exists($preview) -and $previewBytes -lt (2 * 1024 * 1024))
Write-Host ("preview {0} {1} bytes" -f $preview, $previewBytes)

if ($script:failures -gt 0) {
    Write-Host ("FAILED {0} checks, {1} passed" -f $script:failures, $script:passes)
    exit 1
}
Write-Host ("PASS usage-logo {0} checks" -f $script:passes)
exit 0
