<#
.SYNOPSIS
    Offline tests for the generic [hidden] guard on the Chat page menus.
.DESCRIPTION
    Parses the real page CSS/HTML/JS, asserts one page-wide [hidden] rule, and runs the
    generic display/hidden guard on a broken copy with that rule removed. The broken copy
    must name .chat-action-menu, so the guard cannot pass vacuously on the old CSS.
    Nothing outside the lab test-state is written; no server is started.
#>
[CmdletBinding()]
param([string] $StateRoot = '')
$ErrorActionPreference = 'Stop'

# T19a: an orch suite refuses before any fixture write outside a lab.
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot

$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
if ([string]::IsNullOrWhiteSpace($StateRoot)) {
    $StateRoot = Join-Path (Join-Path $labRoot 'test-state') ('chat-menu-guard-' + (Get-Date -Format 'yyyyMMdd-HHmmssfff') + '-' + $PID)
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

# T21a U2 helper first: it must be loaded before the page style snapshots the CSS.
$chatMenuCss = Join-Path $PSScriptRoot 'ChatMenuCss.ps1'
if (-not (Test-Path -LiteralPath $chatMenuCss -PathType Leaf)) {
    throw "missing T21a helper: $chatMenuCss"
}
. $chatMenuCss
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageChatCss.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageChatHtml.ps1')
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageChatScript.ps1')
if (-not (Get-Command Get-OrchUsageIconCss -ErrorAction SilentlyContinue)) {
    function Get-OrchUsageIconCss { return '' }
}
. (Join-Path $labRoot 'scripts\orch\OrchUsagePageStyle.ps1')
. (Join-Path $PSScriptRoot 'ChatViewFixture.ps1')

$script:passes = 0
$script:failures = 0
function Check([string] $What, [bool] $Ok, [string] $Detail = '') {
    if ($Ok) { $script:passes++; Write-Host "  ok    $What" }
    else { $script:failures++; Write-Host "  FAIL  $What  $Detail" }
}

# The helper may return strings, objects or one nested array; normalize all to class names.
function ConvertTo-GuardNameList {
    param($Items)
    $out = @()
    foreach ($item in @($Items)) {
        if ($null -eq $item) { continue }
        if ($item -is [string]) {
            $out += $item.Trim().TrimStart('.')
            continue
        }
        if ($item -is [System.Collections.IEnumerable] -and -not ($item -is [System.Collections.IDictionary])) {
            $out += @(ConvertTo-GuardNameList $item)
            continue
        }
        $name = ''
        if ($item -is [System.Collections.IDictionary]) {
            foreach ($key in @('Class', 'ClassName', 'Name', 'Selector', 'Rule')) {
                if ($item.Contains($key) -and $null -ne $item[$key]) {
                    $name = (@($item[$key]) | ForEach-Object { [string]$_ }) -join ', '
                    break
                }
            }
        }
        else {
            foreach ($key in @('Class', 'ClassName', 'Name', 'Selector', 'Rule')) {
                $prop = $item.PSObject.Properties[$key]
                if ($null -ne $prop -and $null -ne $prop.Value) {
                    $name = (@($prop.Value) | ForEach-Object { [string]$_ }) -join ', '
                    break
                }
            }
        }
        if ([string]::IsNullOrWhiteSpace($name)) { $name = [string]$item }
        foreach ($part in @($name -split ',')) {
            if (-not [string]::IsNullOrWhiteSpace($part)) { $out += $part.Trim().TrimStart('.') }
        }
    }
    return $out
}
function Test-GuardClass {
    param([string[]] $Names, [string] $Class)
    $pattern = '(^|[^A-Za-z0-9_-])' + [regex]::Escape($Class) + '($|[^A-Za-z0-9_-])'
    foreach ($name in @($Names)) {
        if ([string]$name -match $pattern) { return $true }
    }
    return $false
}
# Flatten the helper's comma-wrapped string[] output so one violation stays one line.
function Expand-GuardItems {
    param($Items)
    $out = @()
    foreach ($item in @($Items)) {
        if ($null -eq $item) { continue }
        if ($item -is [string] -or $item -is [System.Collections.IDictionary]) { $out += ,$item; continue }
        if ($item -is [System.Collections.IEnumerable]) { $out += @(Expand-GuardItems $item); continue }
        $out += ,$item
    }
    return $out
}
function Get-GuardViolationLines {
    param($Items)
    $lines = @()
    foreach ($item in @($Items)) {
        if ($null -eq $item) { continue }
        if ($item -is [string]) { $lines += $item; continue }
        $fields = @()
        foreach ($key in @('Class', 'ClassName', 'Name', 'Selector', 'Display', 'Script', 'Reason', 'Detail')) {
            $value = $null
            if ($item -is [System.Collections.IDictionary]) {
                if ($item.Contains($key)) { $value = $item[$key] }
            }
            else {
                $prop = $item.PSObject.Properties[$key]
                if ($null -ne $prop) { $value = $prop.Value }
            }
            if ($null -ne $value -and -not [string]::IsNullOrWhiteSpace([string]$value)) {
                $fields += ($key + '=' + [string]$value)
            }
        }
        if ($fields.Count -gt 0) { $lines += ($fields -join ' | ') }
        else { $lines += [string]$item }
    }
    return $lines
}
function Write-Evidence([string] $Path, [string] $Text) {
    $full = Assert-TestPath $Path
    $utf8 = New-Object Text.UTF8Encoding($false)
    [IO.File]::WriteAllText($full, $Text, $utf8)
    return $full
}

# Real page data, built once.
$data = New-OrchChatViewFixture
$html = Get-OrchUsageChatTabHtml -Data $data -IncludeData
$js = Get-OrchUsageChatScript
$css = $script:OrchUsagePageCss

$oldRule = '[hidden]{display:none !important}'
$brokenCss = $css.Replace($oldRule, '')
$ruleWasPresent = ($brokenCss -ne $css)
$brokenPath = Assert-TestPath (Join-Path $StateRoot 'broken-page-style.css')
$utf8NoBom = New-Object Text.UTF8Encoding($false)
[IO.File]::WriteAllText($brokenPath, $brokenCss, $utf8NoBom)
$brokenCssRead = [IO.File]::ReadAllText($brokenPath)
$ruleStillPresent = [bool](Test-ChatPageHiddenRule $brokenCssRead)

$toggledClasses = @(ConvertTo-GuardNameList (Get-ChatHiddenToggledClasses $html $js))
$realViolations = @(Expand-GuardItems @(Get-ChatHiddenViolations $css $html $js))
$realViolationLines = @(Get-GuardViolationLines $realViolations)
$brokenViolations = @(Expand-GuardItems @(Get-ChatHiddenViolations $brokenCssRead $html $js))
$brokenViolationLines = @(Get-GuardViolationLines $brokenViolations)
$brokenNames = @(ConvertTo-GuardNameList $brokenViolations)

Write-Host 'chat menu guard: page-wide rule and generic display/hidden guard'

# 1. The one page-wide rule that makes [hidden] beat every author display rule.
Check 'page-wide [hidden] rule is present' ([bool](Test-ChatPageHiddenRule $css))

# 2. The helper must see the script toggling this class with .hidden.
Check 'the script toggles .chat-action-menu with .hidden' (Test-GuardClass $toggledClasses 'chat-action-menu') ('toggled classes: ' + ($toggledClasses -join ', '))

# 3. The real page has no display class that wins against .hidden.
Check 'real page: no display class toggled with .hidden can win' ($realViolations.Count -eq 0) ('violations: ' + ($realViolationLines -join '; '))

# 4. Must-detect the OLD CSS: the page-wide rule was removed from the copy on disk.
Check 'old CSS: page-wide [hidden] rule is absent (must-detect)' (-not $ruleStillPresent) ('rule removed from source: ' + $ruleWasPresent + '; re-read: ' + $brokenPath)

# 5. Must-detect the BROKEN COPY: the generic guard must name .chat-action-menu.
$guardText = @()
$guardText += 'broken-page-style.css (removed: ' + $oldRule + ')'
$guardText += 'violations: ' + [string]$brokenViolations.Count
foreach ($line in $brokenViolationLines) { $guardText += ('  ' + $line) }
$guardPath = Write-Evidence (Join-Path $StateRoot 'guard-broken.txt') (($guardText -join "`r`n") + "`r`n")
Write-Host ('  broken-copy violations: ' + ($brokenViolationLines -join '; '))
Check 'broken copy: removing the page-wide rule names .chat-action-menu (must-detect)' (Test-GuardClass $brokenNames 'chat-action-menu') ('evidence: ' + $guardPath + '; violations: ' + ($brokenViolationLines -join '; '))

# 6. The menu opens only from its own row toggle and closes on an outside click.
$acts = @(
    @{ Action = 'chat-send'; Label = 'Send message' },
    @{ Action = 'chat-handoff'; Label = 'Request handoff' },
    @{ Action = 'chat-pause'; Label = 'Pause' },
    @{ Action = 'chat-resume'; Label = 'Resume' }
)
$labelsOk = $true
foreach ($act in $acts) {
    if (-not $js.Contains('action:"' + $act.Action + '",label:"' + $act.Label + '"')) { $labelsOk = $false }
}
$toggleOk = $js.Contains('toggle.addEventListener("click"') -and $js.Contains('menu.hidden=!show')
$outsideOk = $js.Contains('document.addEventListener("click"') -and $js.Contains('querySelectorAll(".chat-action-menu")') -and $js.Contains('m.hidden=true')
Check 'the menu opens only from its own row toggle and closes on outside click' ($toggleOk -and $outsideOk -and $labelsOk) ('toggle: ' + $toggleOk + '; outside: ' + $outsideOk + '; labels unchanged: ' + $labelsOk)

Write-Host ''
Write-Host "$script:passes passed, $script:failures failed. Evidence: $StateRoot"
if ($script:failures -gt 0) { exit 1 }
exit 0
