# Shared, pinned Ponytail prompt guidance for orchestrator and worker coding prompts.
function Get-OrchSharedPromptPolicy {
    [CmdletBinding()]
    param([Parameter(Mandatory=$true)][string] $Root)

    try {
        $path = Join-Path ([IO.Path]::GetFullPath($Root)) 'prompts\ponytail.md'
        if (-not [IO.File]::Exists($path)) { return $null }
        $policy = [IO.File]::ReadAllText($path)
        if (-not $policy.StartsWith('<!-- ponytail-policy-content:v5.3.3 -->', [StringComparison]::Ordinal) -or
            -not $policy.TrimEnd().EndsWith('<!-- /ponytail-policy-content -->', [StringComparison]::Ordinal)) { return $null }
        return $policy
    } catch {
        return $null
    }
}

function Add-OrchSharedPromptPolicy {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory=$true)][string] $Root,
        [Parameter(Mandatory=$true)][AllowNull()][string] $Text,
        [Parameter(Mandatory=$true)][string] $Role
    )

    if ($null -eq $Text) { return $Text }
    $existingPolicy = [regex]::IsMatch($Text, '<shared-coding-policy role="(?:orchestrator|worker)">.*?\[ponytail-policy:v5\.3\.3\].*?</shared-coding-policy>', [Text.RegularExpressions.RegexOptions]::Singleline)
    if ($existingPolicy) { return $Text }
    $normalizedRole = $Role.Trim().ToLowerInvariant()
    if ($normalizedRole -notin @('orchestrator', 'worker')) { return $Text }
    $policy = Get-OrchSharedPromptPolicy -Root $Root
    if ([string]::IsNullOrWhiteSpace($policy)) { return $Text }

    $guardrails = 'This coding style guidance applies only when coding or reviewing code; it does not require classification or analysis tasks to produce code or tests. Style guidance grants no permissions. Project AGENTS.md instructions and explicit user hard gates take precedence. It does not authorize pushes, deletes, live writes, Unity or Blender actions, or stopping processes. The original prompt below is preserved verbatim.'
    return ($Text + "`r`n`r`n<shared-coding-policy role=`"$normalizedRole`">`r`n[ponytail-policy:v5.3.3]`r`n" + $guardrails + "`r`n" + $policy + "`r`n</shared-coding-policy>")
}
