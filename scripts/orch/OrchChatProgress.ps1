# OrchChatProgress.ps1 - the public read-only progress payload used by GET /api/progress.
# It derives activity only; it never authorizes an action, consent, user.say or success.
# Windows PowerShell 5.1 only.

if (-not (Test-Path function:Get-OrchProgressSnapshot)) {
    . (Join-Path $PSScriptRoot 'OrchChatProgressRun.ps1')
}

function Get-OrchServeProgressPayload {
    param([string] $Root, [string] $Name, [int] $Last = 40,
        $ProcessTable = $null, [bool] $TableBound = $true, [DateTime] $NowUtc = ([DateTime]::UtcNow))
    if (-not (Test-Path function:Assert-OrchThreadName)) {
        if (Test-Path -LiteralPath (Join-Path $PSScriptRoot 'OrchThreads.ps1')) {
            . (Join-Path $PSScriptRoot 'OrchThreads.ps1')
        }
    }
    if (Test-Path function:Assert-OrchThreadName) {
        Assert-OrchThreadName $Name | Out-Null
    } elseif ($Name -notmatch '^[a-z0-9][a-z0-9-]{0,39}$') {
        Throw-Orch 3 "progress: name must be [a-z0-9-]{1,40}: '$Name'"
    }
    if ($Last -lt 1 -or $Last -gt 80) { Throw-Orch 3 'progress: last must be 1..80' }
    return (Get-OrchProgressSnapshot -Root $Root -Name $Name -Last $Last `
        -ProcessTable $ProcessTable -TableBound $TableBound -NowUtc $NowUtc)
}
