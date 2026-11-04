# orch.ps1 - phase 1 CLI entry point. Windows PowerShell 5.1 only.
[CmdletBinding(PositionalBinding = $false)]
param([Parameter(ValueFromRemainingArguments = $true)][string[]] $RawArgs)

$ErrorActionPreference = 'Stop'
try { [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding($false) } catch { }
. (Join-Path $PSScriptRoot 'OrchStore.ps1')
. (Join-Path $PSScriptRoot 'OrchCommands.ps1')

try {
    $tokens = New-Object 'System.Collections.Generic.List[string]'
    if ($null -ne $RawArgs) { foreach ($a in $RawArgs) { $tokens.Add([string]$a) } }
    $stateRoot = $null
    $json = $false
    $actor = $null
    $rest = New-Object 'System.Collections.Generic.List[string]'
    for ($i = 0; $i -lt $tokens.Count; $i++) {
        $t = $tokens[$i]
        if ($t -ieq '-StateRoot') {
            if ($i + 1 -ge $tokens.Count) { Throw-Orch 3 'usage: -StateRoot needs a path' }
            $i++; $stateRoot = $tokens[$i]
        } elseif ($t -ieq '-Json') {
            $json = $true
        } elseif ($t -ieq '-Actor') {
            if ($i + 1 -ge $tokens.Count) { Throw-Orch 3 'usage: -Actor needs a value' }
            $i++; $actor = $tokens[$i]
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
    $root = Resolve-OrchRoot -StateRoot $stateRoot
    $result = Invoke-OrchDispatch -Noun $noun -Verb $verb -Tokens $commandTokens -Actor $actor -Root $root
    if ($json) {
        $text = ConvertTo-Json -InputObject $result.Data -Depth 10 -Compress
        [Console]::Out.WriteLine($text)
    } else {
        foreach ($line in @($result.Text)) { [Console]::Out.WriteLine([string]$line) }
    }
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
