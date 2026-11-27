[CmdletBinding()]
param([string] $CssPath = '')
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'TestLabGuard.ps1'); Assert-OrchLabSuite $PSScriptRoot
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
$state = Join-Path $root ('test-state\usage-typography-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $state -Force
. (Join-Path $root 'scripts\orch\OrchUsageTypography.ps1')
function Check([string] $Name, [bool] $Ok) { if (-not $Ok) { throw "FAIL: $Name" }; Write-Host "ok $Name" }
$base = @'
.a{font:14px/1.45 system-ui;font-size:9px;line-height:18px;padding:10px;width:100px;margin:0}
.b{font:italic 600 12px/18px Arial;font-size:7px;font-size:0;font-size:0px;font-size:0.0px;font-size:1em;font-size:1rem;font-size:90%}
.c{--font-size:10px;--font:italic 12px Arial;content:"font-size:9px";background:URL(data:image/svg+xml,font-size:9px)}/* font-size: 9px; font: 14px Arial */
.d{content:__ORCH_CSS_PROTECTED_0__}
'@
$scaled = ConvertTo-OrchUsageTypographyCss $base
$again = ConvertTo-OrchUsageTypographyCss $base
Check 'standard and weighted italic shorthands scale but line heights do not' ($scaled.Contains('font:15.5px/1.45') -and $scaled.Contains('font:italic 600 13.5px/18px'))
Check 'visible nine-pixel text reaches twelve pixels' ($scaled.Contains('font-size:12px'))
Check 'pixel scaling retains fractional sizes and tiny helpers' ((Get-OrchTypographyScaledPx '14px') -eq '15.5px' -and (Get-OrchTypographyScaledPx '12px') -eq '13.5px' -and (Get-OrchTypographyScaledPx '9px') -eq '12px' -and (Get-OrchTypographyScaledPx '8px') -eq '9px' -and (Get-OrchTypographyScaledPx '7px') -eq '7px')
Check 'tiny, zero, relative sizes, custom properties and layout pixels remain unchanged' ($scaled.Contains('font-size:7px') -and $scaled.Contains('font-size:0;') -and $scaled.Contains('font-size:0px') -and $scaled.Contains('font-size:0.0px') -and $scaled.Contains('font-size:1em') -and $scaled.Contains('font-size:1rem') -and $scaled.Contains('font-size:90%') -and $scaled.Contains('--font-size:10px') -and $scaled.Contains('--font:italic 12px Arial') -and $scaled.Contains('line-height:18px') -and $scaled.Contains('padding:10px') -and $scaled.Contains('width:100px') -and $scaled.Contains('margin:0'))
Check 'comments, strings, uppercase URLs and old marker text remain unchanged' ($scaled.Contains('content:"font-size:9px"') -and $scaled.Contains('URL(data:image/svg+xml,font-size:9px)') -and $scaled.Contains('/* font-size: 9px; font: 14px Arial */') -and $scaled.Contains('__ORCH_CSS_PROTECTED_0__'))
Check 'repeated page builds from the same base do not compound' ($scaled -ceq $again)
if (-not [string]::IsNullOrWhiteSpace($CssPath)) {
    $actual = [IO.File]::ReadAllText([IO.Path]::GetFullPath($CssPath))
    $converted = ConvertTo-OrchUsageTypographyCss $actual
    $visible = [regex]::Replace($actual, '(?s)/\*.*?\*/|"(?:\\.|[^"\\])*"|''(?:\\.|[^''\\])*''|url\([^)]*\)', ' ')
    $pattern = '(?i)\bfont-size\s*:\s*(?<a>\d+(?:\.\d+)?px)|\bfont\s*:\s*(?:(?:normal|italic|oblique|small-caps|bold|bolder|lighter|[1-9]00|condensed|expanded|ultra-condensed|extra-condensed|semi-condensed|semi-expanded|extra-expanded|ultra-expanded)\s+)*(?<b>\d+(?:\.\d+)?px)'
    $before = @([regex]::Matches($visible, $pattern))
    $convertedVisible = [regex]::Replace($converted, '(?s)/\*.*?\*/|"(?:\\.|[^"\\])*"|''(?:\\.|[^''\\])*''|url\([^)]*\)', ' ')
    $after = @([regex]::Matches($convertedVisible, $pattern))
    $ok = $before.Count -gt 0 -and $before.Count -eq $after.Count
    for ($i = 0; $i -lt $before.Count -and $ok; $i++) {
        $beforeValue = [string]$before[$i].Groups['a'].Value; if (-not $beforeValue) { $beforeValue = [string]$before[$i].Groups['b'].Value }
        $afterValue = [string]$after[$i].Groups['a'].Value; if (-not $afterValue) { $afterValue = [string]$after[$i].Groups['b'].Value }
        if ($afterValue -cne (Get-OrchTypographyScaledPx $beforeValue)) { $ok = $false }
    }
    Check 'assembled CSS preserves every declaration and scales font sizes by policy' $ok
    Check 'assembled stylesheet includes chat and slots' ($actual.Contains('chat-') -and $actual.ToLowerInvariant().Contains('slot'))
}
Write-Host 'Typography checks complete.'
