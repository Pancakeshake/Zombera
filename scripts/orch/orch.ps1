# orch.ps1 - phase 1 CLI entry point. Windows PowerShell 5.1 only.
# Uses noun-scoped lazy loading via OrchModuleLoader.ps1 so CLI and lightweight
# background collectors avoid dot-sourcing all 92 modules on every startup.
[CmdletBinding(PositionalBinding = $false)]
param([Parameter(ValueFromRemainingArguments = $true)][string[]] $RawArgs)

$ErrorActionPreference = 'Stop'
try { [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false) } catch { }
. (Join-Path $PSScriptRoot 'OrchStore.ps1')
. (Join-Path $PSScriptRoot 'OrchModuleLoader.ps1')

$script:OrchResultExit = $null
$isDotSourced = ($MyInvocation.InvocationName -eq '.')
if ($isDotSourced -and ($null -eq $RawArgs -or $RawArgs.Count -eq 0)) {
    foreach ($mod in (Get-OrchAllModuleList)) {
        . (Join-Path $PSScriptRoot $mod)
    }
    return
}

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
            $rest.Add($t)
            for ($j = $i + 1; $j -lt $tokens.Count; $j++) { $rest.Add($tokens[$j]) }
            break
        }
        if ($t -ieq '-UnityArgs') {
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
        } elseif ($t -ieq '-Offline' -or $t -ieq '-NoDirtyAssets' -or $t -ieq '-AllowUnproven' -or $t -ieq '-All' -or $t -ieq '-Html' -or $t -ieq '-Stop' -or $t -ieq '-Urgent' -or $t -ieq '-Show' -or $t -ieq '-State' -or $t -ieq '-Refresh' -or $t -ieq '-Disable' -or $t -ieq '-Enable' -or $t -ieq '-Once' -or $t -ieq '-Rebuild' -or $t -ieq '-Apply' -or $t -ieq '-Execute' -or $t -ieq '-Clear') {
            $rest.Add($t)
        } elseif ($t -match '^-[A-Za-z][A-Za-z0-9]*$') {
            $rest.Add($t)
            $optional = ($t -ieq '-Brain' -and $i + 1 -lt $tokens.Count -and ([string]$tokens[$i + 1]).StartsWith('-'))
            if (-not $optional -and $i + 1 -lt $tokens.Count) { $i++; $rest.Add($tokens[$i]) }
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
    } elseif ($noun -eq 'preflight' -or $noun -eq 'usage' -or $noun -eq 'cost' -or $noun -eq 'land' -or $noun -eq 'evidence') {
        if ($rest.Count -ge 2 -and -not ([string]$rest[1]).StartsWith('-')) {
            $verb = ([string]$rest[1]).ToLowerInvariant()
            if ($rest.Count -gt 2) { $commandTokens = @($rest.GetRange(2, $rest.Count - 2).ToArray()) }
        } else {
            if ($rest.Count -gt 1) { $commandTokens = @($rest.GetRange(1, $rest.Count - 1).ToArray()) }
        }
    } elseif ($noun -eq 'serve' -or $noun -eq 'chats') {
        if ($rest.Count -gt 1) { $commandTokens = @($rest.GetRange(1, $rest.Count - 1).ToArray()) }
    } elseif ($noun -eq 'handoff' -or $noun -eq 'chat') {
        if ($rest.Count -ge 2 -and -not ([string]$rest[1]).StartsWith('-')) {
            $verb = ([string]$rest[1]).ToLowerInvariant()
            if ($rest.Count -gt 2) { $commandTokens = @($rest.GetRange(2, $rest.Count - 2).ToArray()) }
        } elseif ($rest.Count -gt 1) {
            $commandTokens = @($rest.GetRange(1, $rest.Count - 1).ToArray())
        }
    } elseif ($noun -eq 'mode') {
        if ($rest.Count -ge 2 -and -not ([string]$rest[1]).StartsWith('-')) {
            $verb = ([string]$rest[1]).ToLowerInvariant()
            if ($rest.Count -gt 2) { $commandTokens = @($rest.GetRange(2, $rest.Count - 2).ToArray()) }
        } elseif ($rest.Count -gt 1) {
            $commandTokens = @($rest.GetRange(1, $rest.Count - 1).ToArray())
        }
    } elseif ($noun -eq 'unity' -or $noun -eq 'commit' -or $noun -eq 'check' -or $noun -eq 'sigmap') {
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
    foreach ($mod in (Get-OrchNounModules -Noun $noun -Tokens $commandTokens)) {
        . (Join-Path $PSScriptRoot $mod)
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
