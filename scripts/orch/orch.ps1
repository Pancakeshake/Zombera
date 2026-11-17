# orch.ps1 - phase 1 CLI entry point. Windows PowerShell 5.1 only.
[CmdletBinding(PositionalBinding = $false)]
param([Parameter(ValueFromRemainingArguments = $true)][string[]] $RawArgs)

$ErrorActionPreference = 'Stop'
try { [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false) } catch { }
. (Join-Path $PSScriptRoot 'OrchStore.ps1')
. (Join-Path $PSScriptRoot 'OrchCommands.ps1')
. (Join-Path $PSScriptRoot 'OrchFleetCommon.ps1')
. (Join-Path $PSScriptRoot 'OrchOwners.ps1')
. (Join-Path $PSScriptRoot 'OrchAsset.ps1')
. (Join-Path $PSScriptRoot 'OrchLab.ps1')
. (Join-Path $PSScriptRoot 'OrchFleetStore.ps1')
. (Join-Path $PSScriptRoot 'OrchDigest.ps1')
. (Join-Path $PSScriptRoot 'OrchFleetStart.ps1')
. (Join-Path $PSScriptRoot 'OrchFleetFinish.ps1')
. (Join-Path $PSScriptRoot 'OrchFleet.ps1')
. (Join-Path $PSScriptRoot 'OrchDispatch.ps1')
. (Join-Path $PSScriptRoot 'OrchMailCommand.ps1')
. (Join-Path $PSScriptRoot 'OrchGateCommands.ps1')
. (Join-Path $PSScriptRoot 'OrchMcp.ps1')
. (Join-Path $PSScriptRoot 'OrchEvidence.ps1')
. (Join-Path $PSScriptRoot 'OrchPreflight.ps1')
. (Join-Path $PSScriptRoot 'OrchSigmap.ps1')
. (Join-Path $PSScriptRoot 'OrchLintEditorCalls.ps1')
. (Join-Path $PSScriptRoot 'OrchClassify.ps1')
. (Join-Path $PSScriptRoot 'OrchResults.ps1')
. (Join-Path $PSScriptRoot 'OrchCheck.ps1')
. (Join-Path $PSScriptRoot 'OrchUsageRead.ps1')
. (Join-Path $PSScriptRoot 'OrchUsageReadCursor.ps1')
. (Join-Path $PSScriptRoot 'OrchUsageReadSources.ps1')
. (Join-Path $PSScriptRoot 'OrchUsageTotals.ps1')
. (Join-Path $PSScriptRoot 'OrchUsagePrices.ps1')
. (Join-Path $PSScriptRoot 'OrchUsageCli.ps1')
. (Join-Path $PSScriptRoot 'OrchUsageCliView.ps1')
. (Join-Path $PSScriptRoot 'OrchUsageCliPage.ps1')
. (Join-Path $PSScriptRoot 'OrchUsageNow.ps1')
. (Join-Path $PSScriptRoot 'OrchUsageResources.ps1')
. (Join-Path $PSScriptRoot 'OrchUsagePageStyle.ps1')
. (Join-Path $PSScriptRoot 'OrchUsagePageScript.ps1')
. (Join-Path $PSScriptRoot 'OrchUsagePageHtml.ps1')
. (Join-Path $PSScriptRoot 'OrchUsagePage.ps1')
. (Join-Path $PSScriptRoot 'OrchUsage.ps1')
. (Join-Path $PSScriptRoot 'OrchServeDispatch.ps1')
. (Join-Path $PSScriptRoot 'OrchServeDecisions.ps1')
. (Join-Path $PSScriptRoot 'OrchServeActions.ps1')
. (Join-Path $PSScriptRoot 'OrchServeHttp.ps1')
. (Join-Path $PSScriptRoot 'OrchServe.ps1')
. (Join-Path $PSScriptRoot 'OrchMode.ps1')
. (Join-Path $PSScriptRoot 'OrchManagerBudget.ps1')
. (Join-Path $PSScriptRoot 'OrchManagerPacket.ps1')
. (Join-Path $PSScriptRoot 'OrchManagerActions.ps1')
. (Join-Path $PSScriptRoot 'OrchManager.ps1')
. (Join-Path $PSScriptRoot 'OrchReviewSuites.ps1')
. (Join-Path $PSScriptRoot 'OrchReviewer.ps1')
. (Join-Path $PSScriptRoot 'OrchSlot.ps1')

$script:OrchResultExit = $null
try {
    $tokens = New-Object 'System.Collections.Generic.List[string]'
    if ($null -ne $RawArgs) { foreach ($a in $RawArgs) { $tokens.Add([string]$a) } }
    $stateRoot = $null
    $json = $false
    $actor = $null
    $rest = New-Object 'System.Collections.Generic.List[string]'
    for ($i = 0; $i -lt $tokens.Count; $i++) {
        $t = $tokens[$i]
        if ($t -eq '--') {
            # Everything after -- belongs to the gated child command, verbatim. (The
            # powershell.exe -File host consumes a bare -- before this script sees it, so
            # -UnityArgs is the separator that survives; both are accepted here.)
            $rest.Add($t)
            for ($j = $i + 1; $j -lt $tokens.Count; $j++) { $rest.Add($tokens[$j]) }
            break
        }
        if ($t -ieq '-UnityArgs') {
            # One argument per token. Put -StateRoot/-Actor before -UnityArgs.
            $rest.Add($t)
            for ($j = $i + 1; $j -lt $tokens.Count; $j++) { $rest.Add($tokens[$j]) }
            break
        }
        if ($t -ieq '-StateRoot') {
            if ($i + 1 -ge $tokens.Count) { Throw-Orch 3 'usage: -StateRoot needs a path' }
            $i++; $stateRoot = $tokens[$i]
        } elseif ($t -ieq '-Json') {
            $json = $true
        } elseif ($t -ieq '-Actor') {
            if ($i + 1 -ge $tokens.Count) { Throw-Orch 3 'usage: -Actor needs a value' }
            $i++; $actor = $tokens[$i]
        } elseif ($t -ieq '-Offline' -or $t -ieq '-NoDirtyAssets' -or $t -ieq '-AllowUnproven' -or $t -ieq '-All' -or $t -ieq '-Html' -or $t -ieq '-Stop' -or $t -ieq '-Urgent' -or $t -ieq '-Execute' -or $t -ieq '-Clear') {
            # Value-less flags: keep them for the command parser, don't eat the next token.
            # -Html and -Stop must not swallow a following -StateRoot.
            $rest.Add($t)
        } elseif ($t -match '^-[A-Za-z][A-Za-z0-9]*$') {
            # Keep command options and their values together, even if a value looks like a flag.
            $rest.Add($t)
            if ($i + 1 -lt $tokens.Count) { $i++; $rest.Add($tokens[$i]) }
        } else {
            $rest.Add($t)
        }
    }
    if ($rest.Count -lt 1) {
        Throw-Orch 3 'usage: orch.ps1 <noun> <verb> [options]'
    }
    $noun = ([string]$rest[0]).ToLowerInvariant()
    $verb = ''
    $commandTokens = @()
    if ($noun -eq 'log') {
        if ($rest.Count -lt 2) { Throw-Orch 3 'usage: log "<text>"' }
        $commandTokens = @($rest.GetRange(1, $rest.Count - 1).ToArray())
    } elseif ($noun -eq 'preflight' -or $noun -eq 'usage' -or $noun -eq 'evidence') {
        # These nouns may have no verb (`orch usage -Html`); their options start with '-'.
        if ($rest.Count -ge 2 -and -not ([string]$rest[1]).StartsWith('-')) {
            $verb = ([string]$rest[1]).ToLowerInvariant()
            if ($rest.Count -gt 2) { $commandTokens = @($rest.GetRange(2, $rest.Count - 2).ToArray()) }
        } else {
            if ($rest.Count -gt 1) { $commandTokens = @($rest.GetRange(1, $rest.Count - 1).ToArray()) }
        }
    } elseif ($noun -eq 'serve') {
        # `orch serve` has options only; there is no verb to peel off.
        if ($rest.Count -gt 1) { $commandTokens = @($rest.GetRange(1, $rest.Count - 1).ToArray()) }
    } elseif ($noun -eq 'mode') {
        # `orch mode` shows; `orch mode deepseek` switches.
        if ($rest.Count -ge 2 -and -not ([string]$rest[1]).StartsWith('-')) {
            $verb = ([string]$rest[1]).ToLowerInvariant()
            if ($rest.Count -gt 2) { $commandTokens = @($rest.GetRange(2, $rest.Count - 2).ToArray()) }
        } elseif ($rest.Count -gt 1) {
            $commandTokens = @($rest.GetRange(1, $rest.Count - 1).ToArray())
        }
    } elseif ($noun -eq 'unity' -or $noun -eq 'commit' -or $noun -eq 'check' -or $noun -eq 'sigmap') {
        # sigmap's first token is its question, not a verb.
        if ($rest.Count -lt 2) { Throw-Orch 3 "usage: $noun needs its options" }
        $commandTokens = @($rest.GetRange(1, $rest.Count - 1).ToArray())
    } else {
        if ($rest.Count -eq 1 -and $noun -eq 'status') {
            $verb = ''
            $commandTokens = @()
        } else {
            if ($rest.Count -lt 2) { Throw-Orch 3 "usage: $noun needs a verb" }
            $verb = ([string]$rest[1]).ToLowerInvariant()
            if ($rest.Count -gt 2) { $commandTokens = @($rest.GetRange(2, $rest.Count - 2).ToArray()) }
        }
    }
    $rootInfo = Resolve-OrchRootInfo -StateRoot $stateRoot
    $root = $rootInfo.Root
    $result = Invoke-OrchDispatch -Noun $noun -Verb $verb -Tokens $commandTokens -Actor $actor -Root $root -Explicit $rootInfo.Explicit
    if ($json) {
        $text = ConvertTo-Json -InputObject $result.Data -Depth 10 -Compress
        [Console]::Out.WriteLine($text)
    } elseif ($result.Text) {
        foreach ($line in @($result.Text)) { [Console]::Out.WriteLine([string]$line) }
    }
    if ($null -ne $script:OrchResultExit) { exit [int]$script:OrchResultExit }
    exit 0
} catch {
    $ex = $_.Exception
    $code = 1
    while ($null -ne $ex) {
        if ($ex.Data.Contains('OrchExit')) { $code = [int]$ex.Data['OrchExit']; break }
        $ex = $ex.InnerException
    }
    if ($null -ne $ex) { [Console]::Error.WriteLine($ex.Message) } else { [Console]::Error.WriteLine($_.Exception.Message) }
    exit $code
}
