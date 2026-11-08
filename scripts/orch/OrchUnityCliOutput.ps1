<#
.SYNOPSIS
    Parse stdout from `unity.exe command <name>`.

.DESCRIPTION
    The CLI prints one of three shapes:
      table    - header "Command<TAB>Success<TAB>Result<TAB>Parameters", then one row per command.
                 Result may be JSON or plain text; the last data row is the main row.
      envelope - one JSON object {"success":..,"command":..,"data":..,"errors":[..],"warnings":[]}
                 (--format json; data.result is the result, drilled once for run_script/eval_file).
      bare     - a plain line ("MCP_OK ...") or a small JSON object ({"result":"..."}).
    Parse unity CLI stdout only through this file; callers must not re-implement these shapes.
    Windows PowerShell 5.1 only; this file dot-sources nothing.
#>

function New-OrchUnityCliOutput {
    param([string] $Raw)
    return [pscustomobject]@{
        Format  = 'bare'
        Command = $null
        Success = $null
        Json    = $null
        Result  = $null
        Error   = $null
        Document = $null
        Rows    = @()
        Raw     = $Raw
    }
}

function Get-OrchUnityCliLines {
    param([string] $Text)
    $clean = $Text
    if ($clean.Length -gt 0 -and [int]$clean[0] -eq 0xFEFF) { $clean = $clean.Substring(1) }
    return @($clean -split "`r?`n")
}

function Get-OrchUnityCliProperty {
    param($Object, [string] $Name)
    if ($null -eq $Object) { return $null }
    $prop = $Object.PSObject.Properties[$Name]
    if ($null -eq $prop) { return $null }
    return $prop.Value
}

function Test-OrchUnityCliHasProperty {
    param($Object, [string] $Name)
    if ($null -eq $Object) { return $false }
    return ($null -ne $Object.PSObject.Properties[$Name])
}

function ConvertTo-OrchUnityCliSuccess {
    param($Value)
    if ($Value -is [bool]) { return $Value }
    $text = [string]$Value
    if ($text -eq 'true') { return $true }
    if ($text -eq 'false') { return $false }
    return $null
}

function ConvertTo-OrchUnityCliJson {
    param([string] $Text)
    if ([string]::IsNullOrWhiteSpace($Text)) { return $null }
    $trim = $Text.Trim()
    if (-not $trim.StartsWith('{') -and -not $trim.StartsWith('[')) { return $null }
    try { return (ConvertFrom-Json -InputObject $trim) } catch { return $null }
}

function Join-OrchUnityCliMessages {
    param([object[]] $Messages)
    $clean = @($Messages | Where-Object { -not [string]::IsNullOrWhiteSpace([string]$_) })
    if ($clean.Count -eq 0) { return $null }
    return ($clean -join '; ')
}

function Get-OrchUnityCliDiagnosticMessages {
    param($Json)
    if ($null -eq $Json) { return @() }
    $messages = @()
    foreach ($source in @($Json, (Get-OrchUnityCliProperty $Json 'data'), (Get-OrchUnityCliProperty $Json 'result'))) {
        $items = Get-OrchUnityCliProperty $source 'diagnostics'
        if ($null -eq $items) { continue }
        foreach ($item in @($items)) {
            $message = [string](Get-OrchUnityCliProperty $item 'message')
            if (-not [string]::IsNullOrWhiteSpace($message)) { $messages += $message }
        }
    }
    return @($messages | Select-Object -Unique)
}

function Merge-OrchUnityCliError {
    param([string] $ErrorText, $Json, [bool] $IncludeDiagnostics)
    $parts = @()
    if (-not [string]::IsNullOrWhiteSpace($ErrorText)) { $parts += $ErrorText }
    if ($IncludeDiagnostics) { $parts += @(Get-OrchUnityCliDiagnosticMessages $Json) }
    return (Join-OrchUnityCliMessages $parts)
}

function Find-OrchUnityCliTableHeader {
    param([string[]] $Lines)
    for ($i = 0; $i -lt $Lines.Count; $i++) {
        $line = $Lines[$i].TrimStart()
        if ($line.StartsWith("Command`tSuccess`tResult", [StringComparison]::OrdinalIgnoreCase)) { return $i }
    }
    return -1
}

function ConvertTo-OrchUnityCliRow {
    param([string] $Line)
    $fields = @($Line -split "`t", 4)
    $command = [string]$fields[0]
    $success = $null
    $resultText = ''
    $json = $null
    if ($fields.Count -ge 2) { $success = ConvertTo-OrchUnityCliSuccess $fields[1] }
    if ($fields.Count -ge 3) {
        $resultText = [string]$fields[2]
        $json = ConvertTo-OrchUnityCliJson $resultText
    }
    return [pscustomobject]@{
        Command    = $command
        Success    = $success
        ResultText = $resultText
        Json       = $json
    }
}

function Get-OrchUnityCliTableResult {
    param($Row)
    if ($null -eq $Row.Json) { return $Row.ResultText }
    if (Test-OrchUnityCliHasProperty $Row.Json 'result') { return (Get-OrchUnityCliProperty $Row.Json 'result') }
    return $null
}

function Get-OrchUnityCliTableError {
    param($Row)
    $parts = @()
    if ($null -eq $Row.Json) {
        if (-not [string]::IsNullOrWhiteSpace($Row.ResultText)) { $parts += $Row.ResultText }
    } else {
        $message = [string](Get-OrchUnityCliProperty $Row.Json 'message')
        if ([string]::IsNullOrWhiteSpace($message)) {
            $message = [string](Get-OrchUnityCliProperty $Row.Json 'error')
        }
        if (-not [string]::IsNullOrWhiteSpace($message)) { $parts += $message }
    }
    $parts += @(Get-OrchUnityCliDiagnosticMessages $Row.Json)
    return (Join-OrchUnityCliMessages $parts)
}

function ConvertFrom-OrchUnityCliTable {
    param([string[]] $Lines, [int] $HeaderIndex, [string] $Raw)
    $out = New-OrchUnityCliOutput $Raw
    $out.Format = 'table'
    $rows = @()
    for ($i = $HeaderIndex + 1; $i -lt $Lines.Count; $i++) {
        if ([string]::IsNullOrWhiteSpace($Lines[$i])) { continue }
        $rows += ConvertTo-OrchUnityCliRow $Lines[$i]
    }
    $out.Rows = @($rows)
    if ($rows.Count -eq 0) { return $out }
    $main = $rows[$rows.Count - 1]
    $out.Command = $main.Command
    $out.Success = $main.Success
    $out.Json = $main.Json
    $out.Result = Get-OrchUnityCliTableResult $main
    if ($main.Success -eq $false) { $out.Error = Get-OrchUnityCliTableError $main }
    return $out
}

function Get-OrchUnityCliEnvelopeResult {
    param($Data)
    $value = Get-OrchUnityCliProperty $Data 'result'
    if ($null -ne $value -and (Test-OrchUnityCliHasProperty $value 'result')) {
        return (Get-OrchUnityCliProperty $value 'result')
    }
    return $value
}

function Get-OrchUnityCliEnvelopeError {
    param($Doc)
    $messages = @()
    foreach ($item in @(Get-OrchUnityCliProperty $Doc 'errors')) {
        $message = [string](Get-OrchUnityCliProperty $item 'message')
        if (-not [string]::IsNullOrWhiteSpace($message)) { $messages += $message }
    }
    return (Join-OrchUnityCliMessages $messages)
}

function Get-OrchUnityCliBareResult {
    param($Doc, [string] $LastLine)
    if ($null -ne $Doc -and (Test-OrchUnityCliHasProperty $Doc 'result')) {
        return (Get-OrchUnityCliProperty $Doc 'result')
    }
    return $LastLine
}

function ConvertFrom-OrchUnityCliJsonDocument {
    param($Doc, [string] $Raw, [string] $LastLine)
    $out = New-OrchUnityCliOutput $Raw
    $out.Document = $Doc
    $isEnvelope = (
        (Test-OrchUnityCliHasProperty $Doc 'data') -or
        (Test-OrchUnityCliHasProperty $Doc 'errors') -or
        (Test-OrchUnityCliHasProperty $Doc 'command') -or
        (Test-OrchUnityCliHasProperty $Doc 'warnings')
    )
    if (-not $isEnvelope) {
        $out.Format = 'bare'
        $out.Json = $Doc
        $out.Success = ConvertTo-OrchUnityCliSuccess (Get-OrchUnityCliProperty $Doc 'success')
        $out.Command = [string](Get-OrchUnityCliProperty $Doc 'command')
        $out.Result = Get-OrchUnityCliBareResult $Doc $LastLine
        return $out
    }
    $out.Format = 'envelope'
    $out.Command = [string](Get-OrchUnityCliProperty $Doc 'command')
    $out.Success = ConvertTo-OrchUnityCliSuccess (Get-OrchUnityCliProperty $Doc 'success')
    $out.Json = Get-OrchUnityCliProperty $Doc 'data'
    $out.Result = Get-OrchUnityCliEnvelopeResult $out.Json
    $out.Error = Get-OrchUnityCliEnvelopeError $Doc
    if ($out.Success -eq $false) {
        $out.Error = Merge-OrchUnityCliError $out.Error $Doc $true
    }
    return $out
}

# Test hook only: the old whole-text parse, never honoured outside a lab test-state path.
function Test-OrchUnityCliOldParse {
    param([string] $TestStateRoot)
    if ($env:ORCH_TEST_CLI_OLD_PARSE -ne '1') { return $false }
    if ([string]::IsNullOrWhiteSpace($TestStateRoot)) { return $false }
    try { $full = [IO.Path]::GetFullPath($TestStateRoot) } catch { return $false }
    $normalized = $full.Replace('/', '\')
    if ($normalized -match '(?i)\\test-state\\') { return $true }
    return $normalized.TrimEnd('\').EndsWith('\test-state', [StringComparison]::OrdinalIgnoreCase)
}

function Get-OrchUnityCliJsonStart {
    param([string[]] $Lines)
    for ($i = 0; $i -lt $Lines.Count; $i++) {
        if ($Lines[$i].TrimStart().StartsWith('{')) { return $i }
    }
    return -1
}

function Get-OrchUnityCliJsonText {
    param([string[]] $Lines, [bool] $WholeTextOnly)
    if ($WholeTextOnly) { return ($Lines -join "`n") }
    $start = Get-OrchUnityCliJsonStart $Lines
    if ($start -lt 0) { return $null }
    $tail = (@($Lines[$start..($Lines.Count - 1)]) -join "`n")
    # shortcut: a trailing stderr line containing '}' still breaks the parse; upgrade if banners carry braces.
    $end = $tail.LastIndexOf('}')
    if ($end -lt 0) { return $tail }
    return $tail.Substring(0, $end + 1)
}

function ConvertFrom-OrchUnityCliOutput {
    [CmdletBinding()]
    param([string] $Text, [string] $TestStateRoot)
    $out = New-OrchUnityCliOutput $Text
    $lines = @(Get-OrchUnityCliLines $Text)
    $nonBlank = @($lines | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
    if ($nonBlank.Count -eq 0) {
        $out.Format = 'empty'
        return $out
    }
    $old = Test-OrchUnityCliOldParse $TestStateRoot
    if (-not $old) {
        $headerIndex = Find-OrchUnityCliTableHeader $lines
        if ($headerIndex -ge 0) { return (ConvertFrom-OrchUnityCliTable $lines $headerIndex $Text) }
    }
    $lastLine = $nonBlank[$nonBlank.Count - 1]
    $jsonText = Get-OrchUnityCliJsonText $lines $old
    $doc = ConvertTo-OrchUnityCliJson $jsonText
    if ($null -ne $doc) {
        return (ConvertFrom-OrchUnityCliJsonDocument $doc $Text $lastLine)
    }
    $out.Format = 'bare'
    $out.Result = $lastLine
    return $out
}
