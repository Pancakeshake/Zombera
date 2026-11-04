# OrchClassify.ps1 - T2b: turn one failed requirement's log text into located errors.
# Formats seen (source):
#   compile:   A:\Zombera\tools\offline-combat\compile\out\...\Zombera.World.log
#              "A:\Zombera\Assets\...(376,18): error CS0103: ... [Zombera.World.csproj]"
#              Unity Editor.log: "Assets/...cs(142,17): error CS0103: ..."
#   shader:    %LOCALAPPDATA%\Unity\Editor\Editor.log
#              "Shader error in 'Vefects/...': 'OUTPUT_SH4': ... at Assets/...shader(405)"
#   test:      dotnet test + NUnit adapter console (tools\offline\logic-tests\Run-All.ps1):
#              "  Failed <name> [12 ms]" then "Error Message:" and "Stack Trace:" with
#              "at ... in <path>:line <n>"; NUnit console uses "Failed => <name>".
#   exception: Editor.log "SocketException: ..." followed by "(at Assets/...cs:24)" frames.
#   lint:      A:\Zombera\tools\offline\lint\Program.cs, Model.cs and Rules.cs:
#              "BUG file-length - Assets/...cs:500  [symbol]" (BUG/RISK -> errors).
#   editor-call: scripts\orch\OrchLintEditorCalls.ps1 output:
#              "FINDING <path>:<line> <text>".

function ConvertTo-OrchClassifyMessage {
    param([string] $Message)
    $text = ''
    if ($null -ne $Message) { $text = ([string]$Message) -replace '\s+', ' ' }
    $text = $text.Trim()
    # The brief caps a classified message at 200 characters so one bad line cannot
    # carry a whole log into the ledger.
    if ($text.Length -gt 200) { $text = $text.Substring(0, 200) }
    return $text
}

function Split-OrchClassifyLines {
    param([string] $LogText)
    if ([string]::IsNullOrEmpty($LogText)) { return @() }
    return @([regex]::Split([string]$LogText, "`r`n|`r|`n"))
}

function ConvertTo-OrchClassifyRelativePath {
    param([string] $Path, [string] $Repo)
    if ([string]::IsNullOrWhiteSpace($Path)) { return '' }
    $text = ([string]$Path).Trim().Trim('"').Replace('/', '\')
    if ([string]::IsNullOrWhiteSpace($Repo)) { return $text.Replace('\', '/') }
    $repoFull = [IO.Path]::GetFullPath($Repo).TrimEnd('\')
    $full = $null
    if ([IO.Path]::IsPathRooted($text)) {
        try { $full = [IO.Path]::GetFullPath($text) } catch { return $text.Replace('\', '/') }
    } elseif ($text -match '(^|\\)\.\.(\\|$)') {
        try { $full = [IO.Path]::GetFullPath((Join-Path $repoFull $text)) } catch { $full = $null }
    }
    if ($null -ne $full) {
        if ($full.StartsWith($repoFull + '\', [StringComparison]::OrdinalIgnoreCase)) {
            $text = $full.Substring($repoFull.Length + 1)
        } else {
            return $full.Replace('\', '/')
        }
    }
    $text = $text -replace '^\.\\', ''
    $text = $text.TrimStart('\')
    return $text.Replace('\', '/')
}

function Test-OrchClassifyRepoPath {
    param([string] $Path, [string] $Repo)
    $rel = ConvertTo-OrchClassifyRelativePath -Path $Path -Repo $Repo
    if ([string]::IsNullOrWhiteSpace($rel)) { return $false }
    if ([IO.Path]::IsPathRooted($rel)) { return $false }
    return -not ($rel -match '^\.\./')
}

function Get-OrchClassifyAsmdefName {
    param([string] $DirRel, [string] $Repo)
    $dir = $Repo
    if (-not [string]::IsNullOrWhiteSpace($DirRel)) { $dir = Join-Path $Repo $DirRel }
    if (-not [IO.Directory]::Exists($dir)) { return '' }
    try { $files = @([IO.Directory]::EnumerateFiles($dir, '*.asmdef') | Sort-Object) } catch { return '' }
    foreach ($file in $files) {
        try {
            $json = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($file, [Text.Encoding]::UTF8)) -ErrorAction Stop
            if ($null -ne $json -and $null -ne $json.PSObject.Properties['name']) {
                $name = [string]$json.name
                if (-not [string]::IsNullOrWhiteSpace($name)) { return $name }
            }
        } catch { }
    }
    return ''
}

function Get-OrchClassifyFallbackSystem {
    param([string] $Rel)
    if ([string]::IsNullOrWhiteSpace($Rel)) { return '' }
    $parts = @($Rel -split '/')
    if ($parts.Count -lt 2) { return '' }
    if ($parts[0] -ieq 'Assets') {
        if ($parts.Count -ge 4 -and $parts[1] -ieq '01_Game') { return [string]$parts[2] }
        return [string]$parts[1]
    }
    return [string]$parts[0]
}

# Walks up to the nearest .asmdef and caches the answer for every folder visited, so a
# 15-error log from one folder reads the disk once. Files outside Assets fall back to
# the top folder (tools, scripts).
function Get-OrchClassifySystem {
    param([string] $File, [string] $Repo, [hashtable] $Cache)
    if ([string]::IsNullOrWhiteSpace($File)) { return '' }
    $rel = ConvertTo-OrchClassifyRelativePath -Path $File -Repo $Repo
    if ([string]::IsNullOrWhiteSpace($rel) -or [IO.Path]::IsPathRooted($rel)) { return '' }
    $repoFull = [IO.Path]::GetFullPath($Repo).TrimEnd('\')
    $dir = [IO.Path]::GetDirectoryName($rel.Replace('/', '\'))
    if ($null -eq $dir) { $dir = '' }
    $visited = @()
    $found = ''
    while ($true) {
        if ($Cache.ContainsKey($dir)) { $found = [string]$Cache[$dir]; break }
        $visited += $dir
        $name = Get-OrchClassifyAsmdefName -DirRel $dir -Repo $repoFull
        if (-not [string]::IsNullOrWhiteSpace($name)) { $found = $name; break }
        if ([string]::IsNullOrWhiteSpace($dir)) { break }
        $parent = [IO.Path]::GetDirectoryName($dir)
        if ([string]::IsNullOrWhiteSpace($parent) -or $parent -eq $dir) { $dir = '' }
        else { $dir = $parent }
    }
    foreach ($folder in $visited) { $Cache[$folder] = $found }
    if (-not [string]::IsNullOrWhiteSpace($found)) { return $found }
    return (Get-OrchClassifyFallbackSystem -Rel $rel)
}

function New-OrchClassifyError {
    param([string] $Kind, [string] $Code, [string] $File, [int] $Line,
        [string] $Message, [string] $Repo, [hashtable] $Cache)
    $rel = ''
    $system = ''
    if (-not [string]::IsNullOrWhiteSpace($File)) {
        $rel = ConvertTo-OrchClassifyRelativePath -Path $File -Repo $Repo
        $system = Get-OrchClassifySystem -File $rel -Repo $Repo -Cache $Cache
    }
    return [ordered]@{
        kind = $Kind; code = $Code; system = $system; file = $rel; line = [int]$Line
        message = (ConvertTo-OrchClassifyMessage $Message); count = 1
    }
}

# Unity and dotnet share the CS shape. dotnet appends " [<project>.csproj]" to the
# message; that suffix is build plumbing, not the error, so it is stripped. Shader
# compile errors are included so the known-issues file can retire the recurring
# third-party ones instead of flooding the error list.
function Get-OrchClassifyCompile {
    param([string[]] $Lines, [string] $Repo, [hashtable] $Cache)
    $out = @()
    $cs = [regex]'^\s*(?<file>.+?\.cs)\((?<line>\d+),(?<col>\d+)\):\s*error\s+(?<code>CS\d+):\s*(?<message>.*)$'
    $shader = [regex]"^\s*Shader error in '(?<shader>[^']+)':\s*(?<message>.*?)\s+at\s+(?<file>.+?)\((?<line>\d+)\)"
    foreach ($line in @($Lines)) {
        $m = $cs.Match([string]$line)
        if ($m.Success) {
            $msg = $m.Groups['message'].Value -replace '\s*\[[^\]]*\.csproj\]\s*$', ''
            $out += New-OrchClassifyError -Kind 'compile' -Code $m.Groups['code'].Value.ToUpperInvariant() `
                -File $m.Groups['file'].Value -Line ([int]$m.Groups['line'].Value) -Message $msg `
                -Repo $Repo -Cache $Cache
            continue
        }
        $m = $shader.Match([string]$line)
        if ($m.Success) {
            $msg = $m.Groups['shader'].Value + ': ' + $m.Groups['message'].Value
            $out += New-OrchClassifyError -Kind 'compile' -Code 'SHADER' `
                -File $m.Groups['file'].Value -Line ([int]$m.Groups['line'].Value) -Message $msg `
                -Repo $Repo -Cache $Cache
        }
    }
    return @($out)
}

# A failed NUnit test block from dotnet test. Passed/Skipped headers never start a
# block, so their text cannot become an error. Only the first in-repo "in <path>:line"
# frame is kept; adapter frames outside the repo are noise.
function Get-OrchClassifyTest {
    param([string[]] $Lines, [string] $Repo, [hashtable] $Cache)
    $out = @()
    $header = [regex]'^\s*Failed\s+(?<name>[^\s\[]+)(?:\s+\[[^\]]*\])?\s*$'
    $nextHeader = [regex]'^\s*(?:Passed|Failed|Skipped)\s+\S+'
    $frame = [regex]'\bin\s+(?<file>.+?):line\s+(?<line>\d+)'
    for ($i = 0; $i -lt @($Lines).Count; $i++) {
        $m = $header.Match([string]$Lines[$i])
        if (-not $m.Success) { continue }
        $name = $m.Groups['name'].Value
        $message = @()
        $frameFile = ''
        $frameLine = 0
        $phase = 'message'
        $sawBody = $false
        $limit = [Math]::Min($i + 120, @($Lines).Count)
        for ($j = $i + 1; $j -lt $limit; $j++) {
            $line = [string]$Lines[$j]
            if ($j -gt $i + 1 -and $nextHeader.IsMatch($line)) { break }
            if ($line -match '^\s*Error Message:\s*(?<rest>.*)$') {
                $phase = 'message'; $sawBody = $true
                if (-not [string]::IsNullOrWhiteSpace($Matches['rest'])) { $message += $Matches['rest'].Trim() }
                continue
            }
            if ($line -match '^\s*Stack Trace:\s*$') { $phase = 'stack'; $sawBody = $true; continue }
            if ($line -match '^\s*(?:Failed!|Test Run Summary|Results File:)') { break }
            if ($phase -eq 'message') {
                if ($line -match '^\s+at\s') { $phase = 'stack' }
                elseif (-not [string]::IsNullOrWhiteSpace($line)) { $message += $line.Trim(); $sawBody = $true }
            }
            if ($phase -eq 'stack' -and [string]::IsNullOrWhiteSpace($frameFile)) {
                $fm = $frame.Match($line)
                if ($fm.Success -and (Test-OrchClassifyRepoPath -Path $fm.Groups['file'].Value -Repo $Repo)) {
                    $frameFile = $fm.Groups['file'].Value
                    $frameLine = [int]$fm.Groups['line'].Value
                }
            }
        }
        if (-not $sawBody) { continue }
        $out += New-OrchClassifyError -Kind 'test' -Code $name -File $frameFile -Line $frameLine `
            -Message ($message -join ' ') -Repo $Repo -Cache $Cache
    }
    return @($out)
}

# Unity exception line plus its first frame inside the repo. A frame from Library or
# Program Files is skipped; the next Assets frame is the one the agent can open.
function Get-OrchClassifyException {
    param([string[]] $Lines, [string] $Repo, [hashtable] $Cache)
    $out = @()
    $head = [regex]'^(?<code>[A-Za-z_][A-Za-z0-9_.]*(?:Exception|Error)):\s*(?<message>.*)$'
    $frame = [regex]'\(at\s+(?<file>.+?):(?<line>\d+)\)'
    for ($i = 0; $i -lt @($Lines).Count; $i++) {
        $m = $head.Match(([string]$Lines[$i]).TrimEnd())
        if (-not $m.Success) { continue }
        $frameFile = ''
        $frameLine = 0
        $limit = [Math]::Min($i + 80, @($Lines).Count)
        for ($j = $i + 1; $j -lt $limit; $j++) {
            $line = [string]$Lines[$j]
            if ($j -gt $i + 1 -and $head.IsMatch($line.TrimEnd())) { break }
            $fm = $frame.Match($line)
            if ($fm.Success) {
                # Unity also emits relative PackageCache frames ("(at ./Library/...)").
                # Only an Assets/ frame names a file the agent can open in the project.
                $candidate = ConvertTo-OrchClassifyRelativePath -Path $fm.Groups['file'].Value -Repo $Repo
                if ($candidate -match '^Assets/') {
                    $frameFile = $candidate
                    $frameLine = [int]$fm.Groups['line'].Value
                    break
                }
            }
        }
        $out += New-OrchClassifyError -Kind 'exception' -Code $m.Groups['code'].Value `
            -File $frameFile -Line $frameLine -Message $m.Groups['message'].Value -Repo $Repo -Cache $Cache
    }
    return @($out)
}

# The C# lint prints "SEVERITY rule - path:line  [symbol]". NOTE and LEGACY are
# deliberately not errors; only BUG and RISK fail the gate.
function Get-OrchClassifyLint {
    param([string[]] $Lines, [string] $Repo, [hashtable] $Cache)
    $out = @()
    $finding = [regex]'^\s*(?<severity>BUG|RISK|NOTE|LEGACY)\s+(?<rule>[A-Za-z0-9_.-]+)\s+-\s+(?<file>.+?):(?<line>\d+)\s+\[(?<symbol>[^\]]*)\]'
    foreach ($line in @($Lines)) {
        $m = $finding.Match([string]$line)
        if (-not $m.Success) { continue }
        $severity = $m.Groups['severity'].Value
        if ($severity -ne 'BUG' -and $severity -ne 'RISK') { continue }
        $msg = $m.Groups['symbol'].Value
        if ([string]::IsNullOrWhiteSpace($msg)) { $msg = $m.Groups['rule'].Value }
        $out += New-OrchClassifyError -Kind 'lint' -Code $m.Groups['rule'].Value `
            -File $m.Groups['file'].Value -Line ([int]$m.Groups['line'].Value) -Message $msg `
            -Repo $Repo -Cache $Cache
    }
    return @($out)
}

function Get-OrchClassifyEditorCall {
    param([string[]] $Lines, [string] $Repo, [hashtable] $Cache)
    $out = @()
    $finding = [regex]'^\s*FINDING\s+(?<file>.+?):(?<line>\d+)\s+(?<text>.*)$'
    foreach ($line in @($Lines)) {
        $m = $finding.Match([string]$line)
        if (-not $m.Success) { continue }
        $out += New-OrchClassifyError -Kind 'editor-call' -Code 'editor-call' `
            -File $m.Groups['file'].Value -Line ([int]$m.Groups['line'].Value) -Message $m.Groups['text'].Value `
            -Repo $Repo -Cache $Cache
    }
    return @($out)
}

function Get-OrchClassifyField {
    param($Item, [string] $Name)
    if ($null -eq $Item) { return '' }
    if ($Item -is [System.Collections.IDictionary]) {
        if ($Item.Contains($Name)) { return [string]$Item[$Name] }
        return ''
    }
    $prop = $Item.PSObject.Properties[$Name]
    if ($null -ne $prop) { return [string]$prop.Value }
    return ''
}

function Read-OrchClassifyKnownIssues {
    param([string] $Path)
    if ([string]::IsNullOrWhiteSpace($Path) -or -not [IO.File]::Exists($Path)) { return @() }
    $json = $null
    try { $json = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8)) -ErrorAction Stop }
    catch { return @() }
    $entries = @()
    if ($json -is [System.Array]) { $entries = @($json) }
    elseif ($null -ne $json.PSObject.Properties['issues']) { $entries = @($json.issues) }
    $out = @()
    foreach ($entry in $entries) {
        if ($null -eq $entry) { continue }
        $id = Get-OrchClassifyField $entry 'id'
        $kind = Get-OrchClassifyField $entry 'kind'
        $pattern = Get-OrchClassifyField $entry 'pattern'
        if ([string]::IsNullOrWhiteSpace($id) -or [string]::IsNullOrWhiteSpace($kind) -or
            [string]::IsNullOrWhiteSpace($pattern)) { continue }
        $out += [pscustomobject]@{
            id = $id; kind = $kind; pattern = $pattern
            note = (Get-OrchClassifyField $entry 'note')
        }
    }
    return @($out)
}

function Find-OrchClassifyKnownIssue {
    param($Record, [object[]] $Issues)
    $kind = Get-OrchClassifyField $Record 'kind'
    $message = Get-OrchClassifyField $Record 'message'
    $code = Get-OrchClassifyField $Record 'code'
    foreach ($issue in @($Issues)) {
        if ([string]$issue.kind -ne $kind) { continue }
        try {
            if ([regex]::IsMatch($message, [string]$issue.pattern) -or
                [regex]::IsMatch($code, [string]$issue.pattern)) { return $issue }
        } catch { }
    }
    return $null
}

# Same kind+code+file+line is one error with count incremented. Unity prints every
# compile error twice, so this is what keeps the ledger readable.
function Merge-OrchClassifyErrors {
    param([object[]] $Raw)
    $list = New-Object 'System.Collections.Generic.List[object]'
    $index = @{}
    foreach ($record in @($Raw)) {
        if ($null -eq $record) { continue }
        $key = ([string]$record['kind']).ToLowerInvariant() + '|' +
            ([string]$record['code']).ToLowerInvariant() + '|' +
            ([string]$record['file']).ToLowerInvariant() + '|' + [string]$record['line']
        if ($index.ContainsKey($key)) {
            $existing = $index[$key]
            $existing['count'] = [int]$existing['count'] + 1
        } else {
            $index[$key] = $record
            $list.Add($record)
        }
    }
    return @($list.ToArray())
}

# Test-only switch, honoured only under test-state: the suite needs to see that its
# unclassified detection is actually detecting, not passing because the fixture is empty.
function Test-OrchClassifyCompileDisabled {
    param([string] $Repo)
    if ($env:ORCH_TEST_CLASSIFY_DISABLE_COMPILE -ne '1') { return $false }
    $testLab = [IO.Path]::GetFullPath('A:\ZomberaTemp\orch-lab\test-state').TrimEnd('\') + '\'
    return $Repo.StartsWith($testLab, [StringComparison]::OrdinalIgnoreCase)
}

function Get-OrchFailureErrors {
    param([string] $LogText, [string] $Repo, [string] $KnownIssuesPath = '')
    if ([string]::IsNullOrWhiteSpace($Repo)) { $Repo = (Get-Location).Path }
    $repoFull = [IO.Path]::GetFullPath($Repo)
    if ([string]::IsNullOrWhiteSpace($KnownIssuesPath)) {
        $KnownIssuesPath = Join-Path $PSScriptRoot 'known-issues.json'
    }
    $cache = @{}
    $lines = @(Split-OrchClassifyLines $LogText)
    $raw = @()
    if (-not (Test-OrchClassifyCompileDisabled $repoFull)) {
        $raw += @(Get-OrchClassifyCompile -Lines $lines -Repo $repoFull -Cache $cache)
    }
    $raw += @(Get-OrchClassifyTest -Lines $lines -Repo $repoFull -Cache $cache)
    $raw += @(Get-OrchClassifyException -Lines $lines -Repo $repoFull -Cache $cache)
    $raw += @(Get-OrchClassifyLint -Lines $lines -Repo $repoFull -Cache $cache)
    $raw += @(Get-OrchClassifyEditorCall -Lines $lines -Repo $repoFull -Cache $cache)
    $issues = @(Read-OrchClassifyKnownIssues -Path $KnownIssuesPath)
    $known = [ordered]@{}
    $new = @()
    foreach ($record in @(Merge-OrchClassifyErrors -Raw $raw)) {
        $hit = Find-OrchClassifyKnownIssue -Record $record -Issues $issues
        if ($null -ne $hit) {
            $id = [string]$hit.id
            $count = [int]$record['count']
            if ($known.Contains($id)) { $known[$id] = [int]$known[$id] + $count }
            else { $known[$id] = $count }
            continue
        }
        $new += $record
    }
    $total = @($new).Count
    $shown = @($new | Select-Object -First 10)
    # Known matches are classified too: only a log where nothing was understood is
    # unclassified and needs a human to read logPath.
    $unclassified = ($total -eq 0 -and $known.Count -eq 0)
    return [pscustomobject]@{
        errors = @($shown); errorsTotal = [int]$total
        known = $known; unclassified = [bool]$unclassified
    }
}

function Format-OrchClassifyError {
    param($Record)
    $kind = Get-OrchClassifyField $Record 'kind'
    $system = Get-OrchClassifyField $Record 'system'
    $file = Get-OrchClassifyField $Record 'file'
    $line = Get-OrchClassifyField $Record 'line'
    $code = Get-OrchClassifyField $Record 'code'
    $message = Get-OrchClassifyField $Record 'message'
    if ([string]::IsNullOrWhiteSpace($system)) { $system = '-' }
    if ([string]::IsNullOrWhiteSpace($file)) { $file = '-' }
    if ([string]::IsNullOrWhiteSpace($line)) { $line = '0' }
    return ("{0} {1} {2}:{3} {4} {5}" -f $kind, $system, $file, $line, $code, $message).Trim()
}
