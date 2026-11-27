<#
.SYNOPSIS
    Deterministic offline grader for the fixed bench-v1 catalogue.
.DESCRIPTION
    Dot-source this file and call Invoke-OrchBenchmarkGrade. The grader reads only
    catalog.json, samples.json and expected.json under the benchmark root. It never
    calls a model, Unity, a shell, or a provider, and it never returns token or cost
    estimates. Exact-json grading is strict and recursive: required keys must be
    present, key names are case-sensitive, array lengths must match, scalar types
    and values must match, and extra keys at any object level are rejected.
    Manual-rubric tasks return manual-review-required and are never auto-passed.
#>

function New-OrchBenchmarkResult {
    param(
        [string] $Status,
        $Passed,
        [string] $TaskId = '',
        [string] $SampleId = '',
        [string] $Scoring = '',
        [string[]] $Errors = @()
    )
    return [pscustomobject]@{
        status = $Status
        passed = $Passed
        taskId = $TaskId
        sampleId = $SampleId
        scoring = $Scoring
        errors = @($Errors)
    }
}

function New-OrchBenchmarkPackError {
    param([string] $Reason)
    return [pscustomobject]@{
        ok = $false
        error = $Reason
        tasks = @()
        tasksById = @{}
        samplesByKey = @{}
        expectedByKey = @{}
    }
}

function Resolve-OrchBenchmarkFixturePath {
    [CmdletBinding()]
    [OutputType([string])]
    param(
        [Parameter(Mandatory = $true)] [string] $BenchmarkRoot,
        [Parameter(Mandatory = $true)] [string] $RelativePath
    )
    if ([string]::IsNullOrWhiteSpace($RelativePath)) { return $null }
    if ($RelativePath -notmatch '^fixtures/[A-Za-z0-9][A-Za-z0-9._/-]{0,127}$') { return $null }
    if ($RelativePath -match '(^|/)\.\.?(/|$)') { return $null }
    if ([IO.Path]::IsPathRooted($RelativePath)) { return $null }
    $extension = [IO.Path]::GetExtension($RelativePath).ToLowerInvariant()
    if ($extension -notin @('.txt', '.log', '.ps1', '.xml')) { return $null }
    try {
        $root = [IO.Path]::GetFullPath($BenchmarkRoot).TrimEnd('\')
        $rootPrefix = $root + '\'
        $full = [IO.Path]::GetFullPath((Join-Path $rootPrefix $RelativePath))
        if (-not $full.StartsWith($rootPrefix, [StringComparison]::OrdinalIgnoreCase)) { return $null }
        if (-not (Test-OrchBenchmarkNoReparseAncestors $full)) { return $null }
        return $full
    }
    catch { return $null }
}

function Test-OrchBenchmarkNoReparseAncestors {
    param([string] $Path)
    try {
        $current = [IO.Path]::GetFullPath($Path)
        while ($null -ne $current) {
            if ([IO.File]::Exists($current) -or [IO.Directory]::Exists($current)) {
                if (([IO.File]::GetAttributes($current) -band [IO.FileAttributes]::ReparsePoint) -ne 0) { return $false }
            }
            $parent = [IO.Directory]::GetParent($current)
            $current = if ($null -eq $parent) { $null } else { $parent.FullName }
        }
        return $true
    }
    catch { return $false }
}

function Test-OrchBenchmarkHasDuplicateJsonKeys {
    param([string] $Json)
    Add-Type -AssemblyName System.Runtime.Serialization
    $bytes = [Text.Encoding]::UTF8.GetBytes($Json)
    $quotas = New-Object System.Xml.XmlDictionaryReaderQuotas
    $quotas.MaxDepth = 64
    $quotas.MaxStringContentLength = 262144
    $reader = [System.Runtime.Serialization.Json.JsonReaderWriterFactory]::CreateJsonReader(
        $bytes, $quotas)
    $scopes = New-Object 'System.Collections.Generic.List[object]'
    try {
        while ($reader.Read()) {
            if ($reader.NodeType -eq [System.Xml.XmlNodeType]::EndElement) {
                if ($reader.Depth -lt $scopes.Count) { $scopes[$reader.Depth] = $null }
                continue
            }
            if ($reader.NodeType -ne [System.Xml.XmlNodeType]::Element) { continue }
            $depth = $reader.Depth
            if ($depth -gt 0 -and $depth - 1 -lt $scopes.Count -and $null -ne $scopes[$depth - 1]) {
                $key = $reader.GetAttribute('item')
                if ($null -eq $key) { $key = $reader.LocalName }
                if (-not $scopes[$depth - 1].Add($key)) { return $true }
            }
            while ($scopes.Count -le $depth) { $scopes.Add($null) }
            $scopes[$depth] = if ($reader.GetAttribute('type') -ceq 'object') {
                New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::Ordinal)
            } else { $null }
            if ($reader.IsEmptyElement) { $scopes[$depth] = $null }
        }
        return $false
    }
    finally { $reader.Dispose() }
}

function Test-OrchBenchmarkSchemaShape {
    param(
        $Schema,
        [string] $Path,
        [int] $Depth,
        [System.Collections.Generic.List[string]] $Errors
    )
    if ($Depth -gt 8) { $Errors.Add($Path + ': schema-too-deep'); return }
    if ($Schema -isnot [pscustomobject]) { $Errors.Add($Path + ': schema-not-object'); return }
    $allowed = @('type', 'enum', 'required', 'properties', 'additionalProperties')
    foreach ($name in @($Schema.PSObject.Properties.Name)) {
        if ($name -cnotin $allowed) { $Errors.Add($Path + ': schema-key-unknown'); return }
    }
    $type = [string]$Schema.type
    if ($type -cnotin @('object', 'array', 'string', 'integer', 'number', 'boolean', 'null')) {
        $Errors.Add($Path + ': schema-type-invalid'); return
    }
    if ($null -ne $Schema.PSObject.Properties['enum']) {
        $enum = @($Schema.enum)
        if ($enum.Count -lt 1 -or $enum.Count -gt 16) { $Errors.Add($Path + ': schema-enum-bounds') }
        foreach ($item in $enum) {
            if ($null -ne $item -and $item -isnot [string] -and $item -isnot [bool] -and -not (Test-OrchBenchmarkInteger $item)) {
                $Errors.Add($Path + ': schema-enum-type'); return
            }
        }
    }
    $properties = $null
    if ($null -ne $Schema.PSObject.Properties['properties']) {
        $properties = $Schema.properties
        if ($properties -isnot [pscustomobject]) { $Errors.Add($Path + ': schema-properties-invalid'); return }
        if (@($properties.PSObject.Properties).Count -gt 32) { $Errors.Add($Path + ': schema-properties-bounds') }
        foreach ($property in $properties.PSObject.Properties) {
            Test-OrchBenchmarkSchemaShape $property.Value ($Path + '.' + $property.Name) ($Depth + 1) $Errors
        }
    }
    if ($null -ne $Schema.PSObject.Properties['required']) {
        $required = @($Schema.required)
        if ($required.Count -lt 1 -or $required.Count -gt 32) { $Errors.Add($Path + ': schema-required-bounds') }
        $seen = @{}
        foreach ($name in $required) {
            if ($name -isnot [string] -or $name -notmatch '^[A-Za-z][A-Za-z0-9]{0,63}$') {
                $Errors.Add($Path + ': schema-required-name'); continue
            }
            if ($seen.ContainsKey($name)) { $Errors.Add($Path + ': schema-required-duplicate'); continue }
            $seen[$name] = $true
            if ($null -eq $properties -or $null -eq $properties.PSObject.Properties[$name]) {
                $Errors.Add($Path + ': schema-required-missing-property')
            }
        }
    }
    if ($null -ne $Schema.PSObject.Properties['additionalProperties']) {
        if ($Schema.additionalProperties -isnot [bool]) { $Errors.Add($Path + ': schema-additional-invalid') }
    }
}

function Test-OrchBenchmarkInteger {
    param($Value)
    return ($Value -is [int] -or $Value -is [long] -or $Value -is [int16] -or $Value -is [uint32] -or $Value -is [uint64] -or $Value -is [byte])
}

function Test-OrchBenchmarkScalarEqual {
    param($Expected, $Actual)
    if ($null -eq $Expected) { return ($null -eq $Actual) }
    if ($Expected -is [bool]) { return (($Actual -is [bool]) -and ($Expected -eq $Actual)) }
    if ($Expected -is [string]) {
        return (($Actual -is [string]) -and [string]::Equals($Expected, $Actual, [StringComparison]::Ordinal))
    }
    if (Test-OrchBenchmarkInteger $Expected) {
        return ((Test-OrchBenchmarkInteger $Actual) -and ([long]$Expected -eq [long]$Actual))
    }
    if ($Expected -is [double] -or $Expected -is [decimal] -or $Expected -is [single]) {
        if (-not ($Actual -is [double] -or $Actual -is [decimal] -or $Actual -is [single] -or (Test-OrchBenchmarkInteger $Actual))) { return $false }
        return ([double]$Expected -eq [double]$Actual)
    }
    return $false
}

function Test-OrchBenchmarkSchemaValue {
    param(
        $Schema,
        $Value,
        [string] $Path,
        [System.Collections.Generic.List[string]] $Errors
    )
    if ($null -ne $Schema.PSObject.Properties['enum']) {
        $found = $false
        foreach ($candidate in @($Schema.enum)) {
            if (Test-OrchBenchmarkScalarEqual $candidate $Value) { $found = $true; break }
        }
        if (-not $found) { $Errors.Add($Path + ': value-not-in-enum'); return }
    }
    switch ([string]$Schema.type) {
        'object' {
            if ($Value -isnot [pscustomobject]) { $Errors.Add($Path + ': expected-object'); return }
            $properties = $Schema.properties
            $required = @($Schema.required)
            foreach ($name in $required) {
                $found = $null
                foreach ($property in $Value.PSObject.Properties) {
                    if ($property.Name -ceq $name) { $found = $property; break }
                }
                if ($null -eq $found) { $Errors.Add($Path + '.' + $name + ': missing'); continue }
                if ($null -ne $properties -and $null -ne $properties.PSObject.Properties[$name]) {
                    Test-OrchBenchmarkSchemaValue $properties.PSObject.Properties[$name].Value $found.Value ($Path + '.' + $name) $Errors
                }
            }
            if ($Schema.additionalProperties -ne $true) {
                foreach ($property in $Value.PSObject.Properties) {
                    if ($null -eq $properties -or $null -eq $properties.PSObject.Properties[$property.Name]) {
                        $Errors.Add($Path + '.' + $property.Name + ': extra')
                    }
                }
            }
        }
        'array' {
            if ($Value -isnot [array] -or $Value -is [string]) { $Errors.Add($Path + ': expected-array') }
        }
        'string' { if ($Value -isnot [string]) { $Errors.Add($Path + ': expected-string') } }
        'integer' { if (-not (Test-OrchBenchmarkInteger $Value)) { $Errors.Add($Path + ': expected-integer') } }
        'number' {
            if (-not (Test-OrchBenchmarkInteger $Value) -and -not ($Value -is [double] -or $Value -is [decimal] -or $Value -is [single])) {
                $Errors.Add($Path + ': expected-number')
            }
        }
        'boolean' { if ($Value -isnot [bool]) { $Errors.Add($Path + ': expected-boolean') } }
        'null' { if ($null -ne $Value) { $Errors.Add($Path + ': expected-null') } }
    }
}

function Compare-OrchBenchmarkValue {
    param(
        $Expected,
        $Actual,
        [string] $Path,
        [System.Collections.Generic.List[string]] $Errors
    )
    if ($null -eq $Expected) {
        if ($null -ne $Actual) { $Errors.Add($Path + ': expected-null') }
        return
    }
    if ($Expected -is [pscustomobject]) {
        if ($Actual -isnot [pscustomobject]) { $Errors.Add($Path + ': expected-object'); return }
        $expectedNames = @($Expected.PSObject.Properties.Name)
        $actualNames = @($Actual.PSObject.Properties.Name)
        foreach ($name in $expectedNames) {
            $found = $null
            foreach ($property in $Actual.PSObject.Properties) {
                if ($property.Name -ceq $name) { $found = $property; break }
            }
            if ($null -eq $found) { $Errors.Add($Path + '.' + $name + ': missing'); continue }
            Compare-OrchBenchmarkValue $Expected.PSObject.Properties[$name].Value $found.Value ($Path + '.' + $name) $Errors
        }
        foreach ($name in $actualNames) {
            if ($expectedNames -cnotcontains $name) { $Errors.Add($Path + '.' + $name + ': extra') }
        }
        return
    }
    if ($Expected -is [array]) {
        if ($Actual -isnot [array] -or $Actual -is [string]) { $Errors.Add($Path + ': expected-array'); return }
        if (@($Expected).Count -ne @($Actual).Count) { $Errors.Add($Path + ': array-length-mismatch'); return }
        for ($index = 0; $index -lt @($Expected).Count; $index++) {
            Compare-OrchBenchmarkValue $Expected[$index] $Actual[$index] ($Path + '[' + $index + ']') $Errors
        }
        return
    }
    if (-not (Test-OrchBenchmarkScalarEqual $Expected $Actual)) {
        $expectedType = if ($null -eq $Expected) { 'null' } else { $Expected.GetType().Name }
        $actualType = if ($null -eq $Actual) { 'null' } else { $Actual.GetType().Name }
        if ($expectedType -cne $actualType) { $Errors.Add($Path + ': wrong-type') }
        else { $Errors.Add($Path + ': wrong-value') }
    }
}

function Read-OrchBenchmarkJsonDocument {
    param([string] $Path, [long] $MaxBytes)
    $file = Get-Item -LiteralPath $Path -ErrorAction Stop
    if ($file.Length -le 0 -or $file.Length -gt $MaxBytes) { throw 'file-bounds' }
    $raw = [IO.File]::ReadAllText($file.FullName, [Text.Encoding]::UTF8)
    return ($raw | ConvertFrom-Json -ErrorAction Stop)
}

function Get-OrchBenchmarkPack {
    [CmdletBinding()]
    param([string] $BenchmarkRoot = (Join-Path $PSScriptRoot 'benchmarks'))
    try { $catalog = Read-OrchBenchmarkJsonDocument (Join-Path $BenchmarkRoot 'catalog.json') 131072 }
    catch { return New-OrchBenchmarkPackError 'catalog-unreadable-or-malformed' }
    try { $samplesDocument = Read-OrchBenchmarkJsonDocument (Join-Path $BenchmarkRoot 'samples.json') 524288 }
    catch { return New-OrchBenchmarkPackError 'samples-unreadable-or-malformed' }
    try { $expectedDocument = Read-OrchBenchmarkJsonDocument (Join-Path $BenchmarkRoot 'expected.json') 262144 }
    catch { return New-OrchBenchmarkPackError 'expected-unreadable-or-malformed' }

    if ($catalog.version -cne 'bench-v1') { return New-OrchBenchmarkPackError 'catalog-version' }
    if ($samplesDocument.version -cne 'bench-v1' -or $expectedDocument.version -cne 'bench-v1') { return New-OrchBenchmarkPackError 'data-version' }
    $tasks = @($catalog.tasks)
    if ($tasks.Count -lt 1 -or $tasks.Count -gt 64) { return New-OrchBenchmarkPackError 'task-count-bounds' }

    $tasksById = @{}
    $taskIdPattern = '^bench-v1-[a-z0-9-]{1,64}$'
    foreach ($task in $tasks) {
        if ($task -isnot [pscustomobject]) { return New-OrchBenchmarkPackError 'task-not-object' }
        $id = [string]$task.id
        if ($id -notmatch $taskIdPattern -or $tasksById.ContainsKey($id)) { return New-OrchBenchmarkPackError 'task-id-invalid' }
        if ([string]::IsNullOrWhiteSpace([string]$task.title) -or ([string]$task.title).Length -gt 160) { return New-OrchBenchmarkPackError 'task-title' }
        if ([string]::IsNullOrWhiteSpace([string]$task.type) -or ([string]$task.type).Length -gt 64) { return New-OrchBenchmarkPackError 'task-type' }
        if ([string]::IsNullOrWhiteSpace([string]$task.description) -or ([string]$task.description).Length -gt 1000) { return New-OrchBenchmarkPackError 'task-description' }
        if ([string]$task.executionMode -cnotin @('prompt-only', 'tool-workspace', 'manual')) { return New-OrchBenchmarkPackError 'task-execution-mode' }
        if ([string]$task.scoring -cnotin @('exact-json', 'manual-rubric')) { return New-OrchBenchmarkPackError 'task-scoring' }
        if ([string]$task.sampleDataFile -cne 'samples.json' -or [string]$task.expectedDataFile -cne 'expected.json') {
            return New-OrchBenchmarkPackError 'task-data-file'
        }
        if ($null -ne $task.PSObject.Properties['suite']) {
            if ([string]$task.suite -cnotin @('orchestrator', 'unity')) { return New-OrchBenchmarkPackError 'task-suite' }
        }
        $criteria = @($task.passCriteria)
        if ($criteria.Count -lt 1 -or $criteria.Count -gt 8) { return New-OrchBenchmarkPackError 'pass-criteria-bounds' }
        foreach ($criterion in $criteria) {
            if ($criterion -isnot [string] -or [string]::IsNullOrWhiteSpace($criterion) -or $criterion.Length -gt 500) {
                return New-OrchBenchmarkPackError 'pass-criteria'
            }
        }
        $sampleIds = @($task.sampleIds)
        if ($sampleIds.Count -lt 1 -or $sampleIds.Count -gt 8) { return New-OrchBenchmarkPackError 'sample-ids-bounds' }
        $seenSamples = @{}
        foreach ($sampleId in $sampleIds) {
            if ($sampleId -isnot [string] -or $sampleId -notmatch '^[a-z0-9][a-z0-9-]{0,63}$' -or $seenSamples.ContainsKey($sampleId)) {
                return New-OrchBenchmarkPackError 'sample-id-invalid'
            }
            $seenSamples[$sampleId] = $true
        }
        if ($null -ne $task.PSObject.Properties['outputSchema']) {
            if ([string]$task.scoring -cne 'exact-json') { return New-OrchBenchmarkPackError 'manual-task-schema' }
            $schemaErrors = New-Object 'System.Collections.Generic.List[string]'
            Test-OrchBenchmarkSchemaShape $task.outputSchema '$schema' 0 $schemaErrors
            if ($schemaErrors.Count -gt 0) { return New-OrchBenchmarkPackError 'output-schema-invalid' }
        }
        $tasksById[$id] = $task
    }

    $samplesByKey = @{}
    foreach ($sample in @($samplesDocument.samples)) {
        if ($sample -isnot [pscustomobject]) { return New-OrchBenchmarkPackError 'sample-not-object' }
        $taskId = [string]$sample.taskId
        $sampleId = [string]$sample.id
        if (-not $tasksById.ContainsKey($taskId)) { return New-OrchBenchmarkPackError 'sample-orphan-task' }
        $task = $tasksById[$taskId]
        if (@($task.sampleIds) -cnotcontains $sampleId) { return New-OrchBenchmarkPackError 'sample-not-listed' }
        $key = $taskId + '|' + $sampleId
        if ($samplesByKey.ContainsKey($key)) { return New-OrchBenchmarkPackError 'sample-duplicate' }
        if ($null -eq $sample.PSObject.Properties['input'] -or $sample.input -isnot [pscustomobject]) {
            return New-OrchBenchmarkPackError 'sample-input-invalid'
        }
        try {
            $inputJson = ConvertTo-Json -InputObject $sample.input -Depth 12 -Compress -ErrorAction Stop
            if ($inputJson.Length -gt 65536) { return New-OrchBenchmarkPackError 'sample-input-bounds' }
        }
        catch { return New-OrchBenchmarkPackError 'sample-input-serialization' }
        $workspace = $sample.input.PSObject.Properties['workspaceFile']
        if ($null -ne $workspace) {
            $fixture = Resolve-OrchBenchmarkFixturePath $BenchmarkRoot ([string]$workspace.Value)
            if ($null -eq $fixture) { return New-OrchBenchmarkPackError 'fixture-path-unsafe' }
            try { $fixtureFile = Get-Item -LiteralPath $fixture -ErrorAction Stop }
            catch { return New-OrchBenchmarkPackError 'fixture-missing' }
            if ($fixtureFile.Length -le 0 -or $fixtureFile.Length -gt 131072) { return New-OrchBenchmarkPackError 'fixture-bounds' }
        }
        if ([string]$task.executionMode -ceq 'tool-workspace' -and $null -eq $workspace) {
            return New-OrchBenchmarkPackError 'tool-workspace-fixture-missing'
        }
        if ([string]$task.executionMode -cne 'tool-workspace' -and $null -ne $workspace) {
            return New-OrchBenchmarkPackError 'fixture-on-non-tool-task'
        }
        $samplesByKey[$key] = $sample
    }

    $expectedByKey = @{}
    foreach ($entry in @($expectedDocument.expected)) {
        if ($entry -isnot [pscustomobject]) { return New-OrchBenchmarkPackError 'expected-not-object' }
        $taskId = [string]$entry.taskId
        $sampleId = [string]$entry.sampleId
        if (-not $tasksById.ContainsKey($taskId)) { return New-OrchBenchmarkPackError 'expected-orphan-task' }
        $key = $taskId + '|' + $sampleId
        if (-not $samplesByKey.ContainsKey($key) -or $expectedByKey.ContainsKey($key)) {
            return New-OrchBenchmarkPackError 'expected-not-listed'
        }
        $answer = $entry.answer
        if ($answer -isnot [pscustomobject]) { return New-OrchBenchmarkPackError 'expected-answer-invalid' }
        $task = $tasksById[$taskId]
        if ([string]$task.scoring -ceq 'manual-rubric') {
            if ([string]::IsNullOrWhiteSpace([string]$answer.rubric) -or ([string]$answer.rubric).Length -gt 2000) {
                return New-OrchBenchmarkPackError 'manual-rubric-invalid'
            }
        }
        else {
            if ($null -ne $task.PSObject.Properties['outputSchema']) {
                $valueErrors = New-Object 'System.Collections.Generic.List[string]'
                Test-OrchBenchmarkSchemaValue $task.outputSchema $answer '$expected' $valueErrors
                if ($valueErrors.Count -gt 0) { return New-OrchBenchmarkPackError 'expected-schema-mismatch' }
            }
            try {
                $answerJson = ConvertTo-Json -InputObject $answer -Depth 12 -Compress -ErrorAction Stop
                if ($answerJson.Length -gt 32768) { return New-OrchBenchmarkPackError 'expected-answer-bounds' }
            }
            catch { return New-OrchBenchmarkPackError 'expected-answer-serialization' }
        }
        $expectedByKey[$key] = $entry
    }

    foreach ($taskId in $tasksById.Keys) {
        foreach ($sampleId in @($tasksById[$taskId].sampleIds)) {
            $key = $taskId + '|' + $sampleId
            if (-not $samplesByKey.ContainsKey($key) -or -not $expectedByKey.ContainsKey($key)) {
                return New-OrchBenchmarkPackError 'cross-reference-incomplete'
            }
        }
    }
    return [pscustomobject]@{
        ok = $true
        error = ''
        tasks = $tasks
        tasksById = $tasksById
        samplesByKey = $samplesByKey
        expectedByKey = $expectedByKey
    }
}

function Invoke-OrchBenchmarkGrade {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)] [string] $TaskId,
        [Parameter(Mandatory = $true)] [string] $SampleId,
        [Parameter(Mandatory = $true)] [AllowNull()] [AllowEmptyString()] [string] $ResponseJson,
        [string] $BenchmarkRoot = (Join-Path $PSScriptRoot 'benchmarks')
    )
    $pack = Get-OrchBenchmarkPack $BenchmarkRoot
    if (-not $pack.ok) { return New-OrchBenchmarkResult 'unavailable' $null $TaskId $SampleId '' @($pack.error) }
    if (-not $pack.tasksById.ContainsKey($TaskId) -or [string]$pack.tasksById[$TaskId].id -cne $TaskId) {
        return New-OrchBenchmarkResult 'unavailable' $null $TaskId $SampleId '' @('unknown-task')
    }
    $task = $pack.tasksById[$TaskId]
    if (@($task.sampleIds) -cnotcontains $SampleId) {
        return New-OrchBenchmarkResult 'unavailable' $null $TaskId $SampleId ([string]$task.scoring) @('unknown-sample')
    }
    $key = $TaskId + '|' + $SampleId
    if (-not $pack.samplesByKey.ContainsKey($key) -or -not $pack.expectedByKey.ContainsKey($key)) {
        return New-OrchBenchmarkResult 'unavailable' $null $TaskId $SampleId ([string]$task.scoring) @('cross-reference-unavailable')
    }
    if ([string]$task.scoring -ceq 'manual-rubric') {
        return New-OrchBenchmarkResult 'manual-review-required' $null $TaskId $SampleId 'manual-rubric' @()
    }
    if ([string]$task.scoring -cne 'exact-json') {
        return New-OrchBenchmarkResult 'unavailable' $null $TaskId $SampleId ([string]$task.scoring) @('unsupported-scoring')
    }
    if ([string]::IsNullOrWhiteSpace($ResponseJson)) {
        return New-OrchBenchmarkResult 'fail' $false $TaskId $SampleId 'exact-json' @('response-missing')
    }
    if ($ResponseJson.Length -gt 262144) {
        return New-OrchBenchmarkResult 'fail' $false $TaskId $SampleId 'exact-json' @('response-bounds')
    }
    try {
        if (Test-OrchBenchmarkHasDuplicateJsonKeys $ResponseJson) {
            return New-OrchBenchmarkResult 'fail' $false $TaskId $SampleId 'exact-json' @('duplicate-json-key')
        }
        $actual = $ResponseJson | ConvertFrom-Json -ErrorAction Stop
    }
    catch { return New-OrchBenchmarkResult 'fail' $false $TaskId $SampleId 'exact-json' @('malformed-json') }
    if ($actual -isnot [pscustomobject]) {
        return New-OrchBenchmarkResult 'fail' $false $TaskId $SampleId 'exact-json' @('response-not-object')
    }
    $errors = New-Object 'System.Collections.Generic.List[string]'
    if ($null -ne $task.PSObject.Properties['outputSchema']) {
        Test-OrchBenchmarkSchemaValue $task.outputSchema $actual '$' $errors
    }
    Compare-OrchBenchmarkValue $pack.expectedByKey[$key].answer $actual '$' $errors
    if ($errors.Count -gt 0) {
        return New-OrchBenchmarkResult 'fail' $false $TaskId $SampleId 'exact-json' @($errors)
    }
    return New-OrchBenchmarkResult 'pass' $true $TaskId $SampleId 'exact-json' @()
}

# No top-level action: callers dot-source this file and invoke the functions above.
