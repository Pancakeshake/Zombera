# Offline checks for the shared Ponytail prompt policy adapter.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
. (Join-Path $labRoot 'scripts\orch\OrchPromptPolicies.ps1')
$script:passes = 0; $script:failures = 0
function Check([string] $Name, [bool] $Ok) {
    if ($Ok) { $script:passes++; Write-Host ('  ok    ' + $Name) }
    else { $script:failures++; Write-Host ('  FAIL  ' + $Name) }
}
function Get-MarkerCount([string] $Text) {
    return [regex]::Matches($Text, '\[ponytail-policy:v5\.3\.3\]').Count
}
function Get-PolicyBlockCount([string] $Text) {
    return [regex]::Matches($Text, '<shared-coding-policy role="(?:orchestrator|worker)">.*?\[ponytail-policy:v5\.3\.3\].*?</shared-coding-policy>', [Text.RegularExpressions.RegexOptions]::Singleline).Count
}

$original = "Preserve exactly:  spaces and quoted 'text'.`r`nSecond line."
$once = Add-OrchSharedPromptPolicy -Root $labRoot -Text $original -Role 'orchestrator'
Check 'orchestrator prompt retains original text byte-for-character as its prefix' ($once.StartsWith($original, [StringComparison]::Ordinal))
Check 'default policy marker is injected once inside one complete block' ((Get-MarkerCount $once) -eq 1 -and (Get-PolicyBlockCount $once) -eq 1)
Check 'policy wrapper gives no new permissions and defers to project/user gates' ($once.Contains('Style guidance grants no permissions') -and $once.Contains('user hard gates take precedence'))
Check 'coding scope does not force classification jobs to write code or tests' ($once.Contains('does not require classification or analysis tasks to produce code or tests'))

$nested = Add-OrchSharedPromptPolicy -Root $labRoot -Text $once -Role 'worker'
Check 'nested worker builder keeps a single policy marker' ((Get-MarkerCount $nested) -eq 1)
Check 'worker role is accepted for Local/Luna/DeepSeek prompt builders' ($nested.Contains('role="orchestrator"'))
$worker = Add-OrchSharedPromptPolicy -Root $labRoot -Text $original -Role 'worker'
Check 'worker role receives the same shared policy' ((Get-MarkerCount $worker) -eq 1 -and $worker.Contains('role="worker"'))
$markerText = '[ponytail-policy:v5.3.3] is a literal example.'
$markerPrompt = Add-OrchSharedPromptPolicy -Root $labRoot -Text $markerText -Role 'worker'
Check 'a user-supplied marker example is preserved and does not suppress the policy block' ($markerPrompt.StartsWith($markerText, [StringComparison]::Ordinal) -and (Get-PolicyBlockCount $markerPrompt) -eq 1)
$unknownRole = Add-OrchSharedPromptPolicy -Root $labRoot -Text $original -Role 'user.say'
Check 'unknown/user.say role returns the exact original prompt' ([string]::Equals($unknownRole, $original, [StringComparison]::Ordinal))

$fixtureRoot = Join-Path (Join-Path $labRoot 'test-state') ('prompt-policy-' + [guid]::NewGuid().ToString('N'))
$null = [IO.Directory]::CreateDirectory((Join-Path $fixtureRoot 'prompts'))
[IO.File]::WriteAllText((Join-Path $fixtureRoot 'prompts\ponytail.md'), 'truncated policy')
$malformed = Add-OrchSharedPromptPolicy -Root $fixtureRoot -Text $original -Role 'worker'
Check 'malformed policy fails closed without dropping or rewriting the user prompt' ([string]::Equals($malformed, $original, [StringComparison]::Ordinal))

Write-Host ('prompt policy: ' + $script:passes + ' passed, ' + $script:failures + ' failed')
if ($script:failures -gt 0) { exit 1 }
