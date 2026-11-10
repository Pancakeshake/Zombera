# OrchAsset.ps1 - the asset pipeline catalog, list, on-disk checks, library ready and Unity export.
# Windows PowerShell 5.1 only. It wraps existing entry commands; it never runs a pipeline itself.

. (Join-Path $PSScriptRoot 'OrchAssetRun.ps1')
. (Join-Path $PSScriptRoot 'OrchAssetCheck.ps1')
. (Join-Path $PSScriptRoot 'OrchAssetLibrary.ps1')
. (Join-Path $PSScriptRoot 'OrchAssetExport.ps1')

if (-not (Test-Path function:New-OrchOutput)) {
    function New-OrchOutput { param($Text, $Data) return [pscustomobject]@{ Text = $Text; Data = $Data } }
}

function Import-OrchAssetDependencies {
    if ($script:OrchAssetDepsLoaded) { return }
    $deps = @(
        @{ File = 'OrchRecipePaths.ps1'; Probe = '' }
        @{ File = 'OrchProcessTree.ps1'; Probe = 'Stop-OrchProcessTree' }
        @{ File = 'tools\OrchToolStreamCapture.ps1'; Probe = 'Start-OrchToolBoundedStreamRead' }
        @{ File = 'OrchGateCommands.ps1'; Probe = '' }
        @{ File = 'OrchRecipeGate.ps1'; Probe = '' }
        @{ File = 'OrchRecipeProcess.ps1'; Probe = '' }
        @{ File = '..\agents\OwnedOutputGuard.ps1'; Probe = 'Get-OwnedOutputPathProblem' }
    )
    $functionNames = New-Object 'System.Collections.Generic.List[string]'
    foreach ($dep in $deps) {
        $probe = [string]$dep.Probe
        if ($probe -and (Test-Path "function:$probe")) { continue }
        $path = Join-Path $PSScriptRoot ([string]$dep.File)
        if (-not [IO.File]::Exists($path)) {
            $relative = ([string]$dep.File).Replace('\', '/')
            $message = "orch asset needs scripts/orch/$relative, which is missing on this checkout"
            if (Test-Path function:Throw-Orch) { Throw-Orch 1 $message }
            throw $message
        }
        $tokens = $null; $errors = $null
        $ast = [System.Management.Automation.Language.Parser]::ParseFile($path, [ref]$tokens, [ref]$errors)
        foreach ($definition in $ast.FindAll({ param($node) $node -is [System.Management.Automation.Language.FunctionDefinitionAst] }, $true)) {
            if (-not $functionNames.Contains($definition.Name)) { [void]$functionNames.Add($definition.Name) }
        }
        . $path
    }
    foreach ($name in $functionNames) {
        $loaded = Get-Item -Path "function:$name" -ErrorAction SilentlyContinue
        if ($null -ne $loaded) { Set-Item -Path "function:script:$name" -Value $loaded.ScriptBlock }
    }
    $script:OrchAssetDepsLoaded = $true
}

$script:OrchAssetTypes = @('prop', 'garment', 'house', 'world', 'anim', 'weapon', 'zombie',
    'kit-fence', 'kit-fence-barbed', 'kit-wall-rail', 'kit-arch3', 'vehicle')

function Test-OrchAssetField {
    param($Object, [string] $Name)
    if ($null -eq $Object) { return $false }
    return ($null -ne $Object.PSObject.Properties[$Name])
}

function Get-OrchAssetCatalogPath {
    return (Join-Path $PSScriptRoot 'recipes\assets.json')
}

function Assert-OrchAssetCatalog {
    param($Catalog)
    if ($null -eq $Catalog -or [string]$Catalog.schema -cne 'orch.asset.catalog/1') {
        Throw-Orch 1 'asset catalog is not orch.asset.catalog/1'
    }
    if (-not (Test-OrchAssetField $Catalog 'types')) { Throw-Orch 1 'asset catalog has no types table' }
    $names = @($Catalog.types.PSObject.Properties.Name)
    if ($names.Count -ne $script:OrchAssetTypes.Count) {
        Throw-Orch 1 "asset catalog does not have exactly $($script:OrchAssetTypes.Count) types"
    }
    foreach ($type in $script:OrchAssetTypes) {
        if ($names -notcontains $type) { Throw-Orch 1 "asset catalog is missing type $type" }
        $entry = $Catalog.types.$type
        foreach ($field in @('owner', 'doc', 'kind', 'gate', 'run', 'check', 'params', 'inputs', 'outputs', 'neverDo')) {
            if (-not (Test-OrchAssetField $entry $field)) { Throw-Orch 1 "asset catalog type $type has no $field" }
        }
        if ([string]$entry.kind -notin @('blender', 'unity', 'python')) { Throw-Orch 1 "asset catalog type $type has an invalid kind" }
        if ([string]$entry.gate -notin @('blender', 'unity')) { Throw-Orch 1 "asset catalog type $type has an invalid gate" }
        if ($null -eq $entry.run -and [string]::IsNullOrWhiteSpace([string]$entry.notWired)) {
            Throw-Orch 1 "asset catalog type $type has no run and no notWired reason"
        }
        foreach ($name in @($entry.params.PSObject.Properties.Name | Where-Object { $_ })) {
            if ($name -match '^(workers|jobs)$') { Throw-Orch 1 "asset catalog type $type lets -Param override parallelism" }
            $def = $entry.params.$name
            foreach ($field in @('type', 'required', 'pattern', 'maxLength')) {
                if (-not (Test-OrchAssetField $def $field)) { Throw-Orch 1 "asset catalog $type parameter $name has no $field" }
            }
        }
        foreach ($check in @($entry.check)) {
            if ([string]$check.kind -notin @('kv', 'json-all', 'json-map-all', 'marker', 'file-glob')) {
                Throw-Orch 1 "asset catalog type $type has an unknown check kind"
            }
            if ([string]::IsNullOrWhiteSpace([string]$check.file)) { Throw-Orch 1 "asset catalog type $type check has no file" }
        }
    }
}

function Read-OrchAssetCatalog {
    $path = Get-OrchAssetCatalogPath
    if (-not [IO.File]::Exists($path)) { Throw-Orch 1 "asset catalog not found: $path" }
    try { $catalog = ConvertFrom-Json -InputObject ([IO.File]::ReadAllText($path)) -ErrorAction Stop }
    catch { Throw-Orch 1 "asset catalog is invalid JSON: $($_.Exception.Message)" }
    Assert-OrchAssetCatalog $catalog
    return $catalog
}

function Get-OrchAssetEntry {
    param($Catalog, [string] $Type)
    if ([string]::IsNullOrWhiteSpace($Type)) { Throw-Orch 3 'usage: orch asset <type> <list|run|check> | ready | export' }
    if ($script:OrchAssetTypes -notcontains $Type) { Throw-Orch 3 "usage: unknown asset type '$Type'" }
    return $Catalog.types.$Type
}

function Test-OrchAssetTestState {
    param([string] $Path)
    if ([string]::IsNullOrWhiteSpace($Path)) { return $false }
    $repo = Get-OrchRecipeRepoRoot
    if ($repo -notmatch '(?i)^A:\\ZomberaTemp\\orch-lab[^\\]*(\\src)?$') { return $false }
    try { return (Test-OrchRecipeUnder $Path (Join-Path $repo 'test-state')) } catch { return $false }
}

function Get-OrchAssetRepoRoot {
    param([string] $StateRoot, [string] $TestRepoRoot)
    $repo = Get-OrchRecipeRepoRoot
    if ([string]::IsNullOrWhiteSpace($TestRepoRoot)) { return $repo }
    if (-not (Test-OrchAssetTestState $StateRoot)) { Throw-Orch 3 'test repo root is allowed only with an ownlab test-state root' }
    $full = ConvertTo-OrchRecipeAbsolutePath $TestRepoRoot 'TestRepoRoot'
    if (-not (Test-OrchRecipeUnder $full (Get-OrchRecipeTestStateRoot))) { Throw-Orch 3 'test repo root must be under the lab test-state' }
    if (-not [IO.Directory]::Exists($full)) { Throw-Orch 3 "test repo root does not exist: $full" }
    return $full.TrimEnd('\')
}

function Expand-OrchAssetText {
    param([string] $Text, [hashtable] $Values, [string] $BlenderPath = '<blender>', [string] $Slot = '{slot}')
    $result = [string]$Text
    if ($null -eq $Values) { $Values = @{} }
    foreach ($key in @($Values.Keys)) {
        $result = $result.Replace('{' + [string]$key + '}', [string]$Values[$key])
    }
    $result = $result.Replace('<blender>', [string]$BlenderPath)
    $result = $result.Replace('{slot}', [string]$Slot)
    return $result
}

function Get-OrchAssetDefaultValues {
    param($Entry)
    $values = @{}
    foreach ($name in @($Entry.params.PSObject.Properties.Name | Where-Object { $_ })) {
        $def = $Entry.params.$name
        if (Test-OrchAssetField $def 'default') { $values[$name] = [string]$def.default }
    }
    return $values
}

function Get-OrchAssetTemplateArgv {
    param($Entry)
    $argv = New-Object System.Collections.ArrayList
    if ($null -eq $Entry.run) { return @() }
    foreach ($token in @($Entry.run)) {
        if ($token -is [string]) {
            [void]$argv.Add([string]$token)
        } elseif ($null -ne $token) {
            foreach ($arg in @($token.args)) { [void]$argv.Add([string]$arg) }
        }
    }
    return @($argv.ToArray())
}

function Get-OrchAssetListCommand {
    param($Entry)
    $argv = @(Get-OrchAssetTemplateArgv $Entry)
    if ($argv.Count -eq 0) { return '(not wired: ' + [string]$Entry.notWired + ')' }
    $values = Get-OrchAssetDefaultValues $Entry
    $evalFile = ''
    if (Test-OrchAssetField $Entry 'evalFiles') {
        $mode = if ($values.ContainsKey('mode')) { [string]$values['mode'] } else { '' }
        $evalProperty = $Entry.evalFiles.PSObject.Properties[$mode]
        if ($null -ne $evalProperty) { $evalFile = [string]$evalProperty.Value }
    }
    $parts = @()
    foreach ($token in $argv) {
        $text = Expand-OrchAssetText $token $values
        if ($evalFile) { $text = $text.Replace('{evalFile}', $evalFile) }
        $parts += $text
    }
    return ($parts -join ' ')
}

function ConvertTo-OrchAssetCheckText {
    param($Check)
    $kind = [string]$Check.kind
    $file = [string]$Check.file
    if ($kind -eq 'kv') { return "kv $file jobLike=$([string]$Check.jobLike)" }
    if ($kind -eq 'json-all') { return "json-all $file $($Check.field)=$($Check.value)" }
    if ($kind -eq 'json-map-all') { return "json-map-all $file $($Check.field)=$($Check.value)" }
    if ($kind -eq 'file-glob') { return "file-glob $file" }
    $markers = @($Check.markers)
    return "marker $file markers=$($markers -join ',')"
}

function Get-OrchAssetListText {
    param([string] $Type, $Entry)
    $lines = @()
    $lines += "type: $Type"
    $lines += "owner: $($Entry.owner)"
    $lines += "doc: $($Entry.doc)"
    $lines += "kind: $($Entry.kind)"
    $lines += "gate: $($Entry.gate)"
    $lines += "command: $(Get-OrchAssetListCommand $Entry)"
    $lines += 'inputs:'
    foreach ($input in @($Entry.inputs)) { $lines += "  - $input" }
    $lines += 'outputs:'
    foreach ($output in @($Entry.outputs)) { $lines += "  - $output" }
    $lines += 'check:'
    foreach ($check in @($Entry.check)) { $lines += "  - $(ConvertTo-OrchAssetCheckText $check)" }
    foreach ($slotCheck in @($Entry.slotChecks)) { $lines += "  - needs-slot: $slotCheck" }
    $lines += 'neverDo:'
    foreach ($never in @($Entry.neverDo)) { $lines += "  - $never" }
    if (Test-OrchAssetField $Entry 'note') { $lines += "note: $($Entry.note)" }
    return $lines
}

function Invoke-OrchAssetList {
    param($Catalog, [string] $Type)
    if ([string]::IsNullOrWhiteSpace($Type)) {
        $rows = @()
        $lines = @()
        foreach ($name in $script:OrchAssetTypes) {
            $entry = Get-OrchAssetEntry $Catalog $name
            $rows += [ordered]@{ type = $name; owner = [string]$entry.owner; doc = [string]$entry.doc; kind = [string]$entry.kind; gate = [string]$entry.gate }
            $lines += "type=$name owner=$($entry.owner) kind=$($entry.kind) gate=$($entry.gate) doc=$($entry.doc)"
        }
        return (New-OrchOutput $lines ([ordered]@{ schema = 'orch.asset.catalog/1'; types = @($rows) }))
    }
    $entry = Get-OrchAssetEntry $Catalog $Type
    $lines = @(Get-OrchAssetListText $Type $entry)
    $data = [ordered]@{
        schema = 'orch.asset.catalog/1'; type = $Type; owner = [string]$entry.owner; doc = [string]$entry.doc
        kind = [string]$entry.kind; gate = [string]$entry.gate; command = (Get-OrchAssetListCommand $entry)
        inputs = @($entry.inputs); outputs = @($entry.outputs); check = @($entry.check)
        slotChecks = @($entry.slotChecks); neverDo = @($entry.neverDo); params = $entry.params
    }
    if (Test-OrchAssetField $entry 'note') { $data.note = [string]$entry.note }
    return (New-OrchOutput $lines $data)
}

function Get-OrchAssetAgeText {
    param([string] $Path)
    try { $written = (Get-Item -LiteralPath $Path -ErrorAction Stop).LastWriteTimeUtc } catch { return 'unknown' }
    $seconds = [Math]::Max(0, ((Get-Date).ToUniversalTime() - $written).TotalSeconds)
    if ($seconds -lt 120) { return ('{0:N1}s' -f $seconds) }
    return ('{0:N1}m' -f ($seconds / 60))
}

function Get-OrchAssetLastRunStdout {
    param([string] $RepoRoot, [string] $Type)
    $root = Join-Path $RepoRoot 'artifacts\orch-asset'
    if (-not [IO.Directory]::Exists($root)) { return $null }
    $dirs = @(Get-ChildItem -LiteralPath $root -Directory -Filter "$Type-*" -ErrorAction SilentlyContinue | Sort-Object LastWriteTimeUtc -Descending)
    foreach ($dir in $dirs) {
        $file = Join-Path $dir.FullName 'stdout.txt'
        if ([IO.File]::Exists($file)) { return $file }
    }
    return $null
}

function ConvertTo-OrchAssetParsed {
    param([string[]] $Tokens)
    $parsed = [ordered]@{
        Slot = ''; Execute = $false; Json = $false; Params = @{}
        TestExecutorPath = ''; TestTimeoutSeconds = 0; TestRepoRoot = ''
        TestBlenderPath = ''; TestUnityJobPath = ''
    }
    $i = 0
    while ($i -lt @($Tokens).Count) {
        $token = [string]$Tokens[$i]
        if ($token -ieq '-Slot') {
            if ($i + 1 -ge @($Tokens).Count) { Throw-Orch 3 'option needs a value: -Slot' }
            $parsed.Slot = [string]$Tokens[$i + 1]; $i += 2; continue
        }
        if ($token -ieq '-Execute') { $parsed.Execute = $true; $i++; continue }
        if ($token -ieq '-Json') { $parsed.Json = $true; $i++; continue }
        if ($token -ieq '-Param') {
            if ($i + 1 -ge @($Tokens).Count) { Throw-Orch 3 'option needs a value: -Param' }
            $pair = [string]$Tokens[$i + 1]
            if ([string]::IsNullOrWhiteSpace($pair)) { Throw-Orch 3 'option needs a non-empty value: -Param' }
            if (Test-OrchRecipeControlChars $pair) { Throw-Orch 3 'option value contains control characters: -Param' }
            $split = $pair.IndexOf('=')
            if ($split -lt 1) { Throw-Orch 3 '-Param must be key=value' }
            $key = $pair.Substring(0, $split)
            $value = $pair.Substring($split + 1)
            if ($parsed.Params.ContainsKey($key)) { Throw-Orch 3 "duplicate -Param: $key" }
            $parsed.Params[$key] = $value
            $i += 2; continue
        }
        $valueOptions = @{
            '-TestExecutorPath' = 'TestExecutorPath'; '-TestRepoRoot' = 'TestRepoRoot'
            '-TestBlenderPath' = 'TestBlenderPath'; '-TestUnityJobPath' = 'TestUnityJobPath'
        }
        if ($valueOptions.ContainsKey($token)) {
            if ($i + 1 -ge @($Tokens).Count) { Throw-Orch 3 "option needs a value: $token" }
            $parsed[$valueOptions[$token]] = [string]$Tokens[$i + 1]; $i += 2; continue
        }
        if ($token -ieq '-TestTimeoutSeconds') {
            if ($i + 1 -ge @($Tokens).Count) { Throw-Orch 3 'option needs a value: -TestTimeoutSeconds' }
            $seconds = 0
            if (-not [int]::TryParse([string]$Tokens[$i + 1], [ref]$seconds) -or $seconds -lt 1 -or $seconds -gt 3600) {
                Throw-Orch 3 '-TestTimeoutSeconds must be 1..3600'
            }
            $parsed.TestTimeoutSeconds = $seconds; $i += 2; continue
        }
        if ($token.StartsWith('-')) { Throw-Orch 3 "unknown option: $token" }
        Throw-Orch 3 "unexpected argument: $token"
    }
    return [pscustomobject]$parsed
}

function Invoke-OrchAssetCommand {
    param([string] $Verb, [string[]] $Tokens, [string] $Root)
    Import-OrchAssetDependencies
    if ($Verb -eq 'export' -or $Verb -eq 'ready') {
        return (Invoke-OrchAssetLibraryCommand $Verb $Tokens $Root)
    }
    $catalog = Read-OrchAssetCatalog
    if ($Verb -eq 'list') {
        foreach ($token in @($Tokens)) { if ($token -ine '-Json') { Throw-Orch 3 'usage: orch asset list' } }
        $parsed = ConvertTo-OrchAssetParsed $Tokens
        $repo = Get-OrchAssetRepoRoot $Root $parsed.TestRepoRoot
        return (Invoke-OrchAssetList $catalog '')
    }
    $entry = Get-OrchAssetEntry $catalog $Verb
    if (@($Tokens).Count -eq 0 -or ([string]$Tokens[0]).StartsWith('-')) {
        Throw-Orch 3 'usage: orch asset <type> <list|run|check> | ready | export [-Slot <id>] [-Param k=v ...] [-Execute]'
    }
    $action = ([string]$Tokens[0]).ToLowerInvariant()
    $actionTokens = @()
    if (@($Tokens).Count -gt 1) { $actionTokens = @($Tokens[1..(@($Tokens).Count - 1)]) }
    $parsed = ConvertTo-OrchAssetParsed $actionTokens
    $repo = Get-OrchAssetRepoRoot $Root $parsed.TestRepoRoot
    switch ($action) {
        'list' {
            if ($parsed.Execute) { Throw-Orch 3 'list does not take -Execute' }
            return (Invoke-OrchAssetList $catalog $Verb)
        }
        'run' {
            return (Invoke-OrchAssetRunCommand -Entry $entry -Type $Verb -Parsed $parsed -StateRoot $Root -RepoRoot $repo)
        }
        'check' {
            if ($parsed.Execute) { Throw-Orch 3 'check does not take -Execute' }
            $values = Resolve-OrchAssetParameters -Entry $entry -Params $parsed.Params -RequireRequired $false
            $result = Invoke-OrchAssetCheck -Entry $entry -Type $Verb -RepoRoot $repo -Values $values
            $script:OrchResultExit = [int]$result.Data.exit
            return $result
        }
        default { Throw-Orch 3 "usage: unknown asset verb '$action'" }
    }
}
