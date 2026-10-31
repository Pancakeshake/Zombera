<#
  Run-Mutations.ps1 -- mutate read-only linked game sources and run the suite against each copy.
  Windows PowerShell 5.1 compatible. The real file is hashed before/after every build.
#>
[CmdletBinding()]
param(
    [string]$Suite,
    # Unity slots need spare CPU: each mutation waits until the machine reads below this.
    [int]$MaxCpu = 70,
    # Rerun only these ids; the suite's other recorded results are kept.
    [string[]]$OnlyId
)

$ErrorActionPreference = 'Stop'
$AssetsRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..\Assets'))
$ArtifactsDir = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..\artifacts\offline-tests'))

function Get-SuiteMutations {
    param([string]$Name)

    $items = @()
    foreach ($dir in @(Get-ChildItem -LiteralPath $PSScriptRoot -Directory)) {
        if ($Name -and $dir.Name -ne $Name) { continue }
        $mutationsPath = Join-Path $dir.FullName 'mutations.json'
        if (-not (Test-Path -LiteralPath $mutationsPath)) { continue }
        $projects = @(Get-ChildItem -LiteralPath $dir.FullName -Filter '*.csproj' -File -ErrorAction SilentlyContinue)
        if ($projects.Count -ne 1) { throw "Suite '$($dir.Name)' must contain exactly one csproj." }
        try {
            # PS 5.1 emits a JSON array as ONE object; assign first so the pipe enumerates its items.
            $parsed = Get-Content -LiteralPath $mutationsPath -Raw | ConvertFrom-Json
            $mutations = @($parsed | ForEach-Object { $_ })
        } catch {
            throw "Suite '$($dir.Name)' has invalid mutations.json: $($_.Exception.Message)"
        }
        $items += [pscustomobject]@{
            Name = $dir.Name; Dir = $dir.FullName; Project = $projects[0].FullName; Mutations = $mutations
        }
    }
    return $items
}

function Wait-ForSpareCpu {
    $pauseFile = Join-Path $ArtifactsDir 'PAUSE'
    while ($true) {
        $load = (Get-CimInstance Win32_Processor | Measure-Object LoadPercentage -Average).Average
        if ($load -lt $MaxCpu -and -not (Test-Path -LiteralPath $pauseFile)) { return }
        Start-Sleep -Seconds 30
    }
}

function Get-KeptResults {
    param([string]$SuiteName)

    $kept = [ordered]@{}
    $path = Join-Path $ArtifactsDir 'mutations.json'
    if (-not $OnlyId -or -not (Test-Path -LiteralPath $path)) { return $kept }
    $previous = (Get-Content -LiteralPath $path -Raw | ConvertFrom-Json).$SuiteName
    if ($null -eq $previous) { return $kept }
    foreach ($prop in $previous.PSObject.Properties) { $kept[$prop.Name] = $prop.Value }
    return $kept
}

function Invoke-Dotnet {
    param([string[]]$Arguments)

    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        # One compile at a time across all suites and agents: the machine is shared with Unity play slots.
        $gate = New-Object System.Threading.Mutex($false, 'Global\ZomberaLogicTestsDotnet')
        try {
            try { [void]$gate.WaitOne() } catch [System.Threading.AbandonedMutexException] { }
            $raw = & dotnet @Arguments -m:1 -nodeReuse:false 2>&1
            $code = $LASTEXITCODE
        } finally {
            $gate.ReleaseMutex()
            $gate.Dispose()
        }
    } finally {
        $ErrorActionPreference = $previous
    }
    return [pscustomobject]@{
        Code   = $code
        Output = @($raw | ForEach-Object { [string]$_ })
    }
}

function Get-TrxSummary {
    param([string]$Path)

    if (-not (Test-Path -LiteralPath $Path)) { return $null }

    try {
        $doc = New-Object System.Xml.XmlDocument
        $doc.Load($Path)
        $ns = New-Object System.Xml.XmlNamespaceManager -ArgumentList $doc.NameTable
        $ns.AddNamespace('t', 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010')
        $nodes = $doc.SelectNodes('//t:UnitTestResult', $ns)
    } catch {
        return $null
    }

    $passed = 0
    $failed = 0
    $failedNames = @()
    foreach ($node in $nodes) {
        $outcome = $node.GetAttribute('outcome')
        if ($outcome -eq 'Passed') {
            $passed++
        } elseif ($outcome -eq 'Failed' -or $outcome -eq 'Error' -or $outcome -eq 'Timeout' -or $outcome -eq 'Aborted') {
            $failed++
            $failedNames += $node.GetAttribute('testName')
        }
    }

    return [pscustomobject]@{ Passed = $passed; Failed = $failed; FailedNames = $failedNames }
}

function Get-OccurrenceCount {
    param([string]$Text, [string]$Find)

    if ([string]::IsNullOrEmpty($Find)) { return 0 }
    $count = 0
    $index = 0
    while (($index = $Text.IndexOf($Find, $index, [System.StringComparison]::Ordinal)) -ge 0) {
        $count++
        $index += $Find.Length
    }
    return $count
}

function Resolve-RealFile {
    param([string]$Relative)

    if ([string]::IsNullOrWhiteSpace($Relative)) { return $null }
    $full = [System.IO.Path]::GetFullPath((Join-Path $AssetsRoot $Relative))
    $prefix = $AssetsRoot.TrimEnd('\', '/') + [System.IO.Path]::DirectorySeparatorChar
    if (-not $full.StartsWith($prefix, [System.StringComparison]::OrdinalIgnoreCase)) { return $null }
    if (-not (Test-Path -LiteralPath $full -PathType Leaf)) { return $null }
    return $full
}

function Get-FirstBuildError {
    param([string[]]$Lines)

    foreach ($line in $Lines) {
        if ($line -match '(?i)\berror\s+[A-Za-z]+\d+') { return $line.Trim() }
    }
    return 'build failed'
}

function Merge-Results {
    param([System.Collections.IDictionary]$Current)

    $root = [ordered]@{}
    $path = Join-Path $ArtifactsDir 'mutations.json'
    if (Test-Path -LiteralPath $path) {
        try {
            $previous = Get-Content -LiteralPath $path -Raw | ConvertFrom-Json
            foreach ($prop in $previous.PSObject.Properties) { $root[$prop.Name] = $prop.Value }
        } catch {
            $root = [ordered]@{}
        }
    }
    foreach ($name in $Current.Keys) { $root[$name] = $Current[$name] }
    New-Item -ItemType Directory -Force -Path $ArtifactsDir | Out-Null
    $root | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $path -Encoding UTF8
}

$suiteSpecs = @(Get-SuiteMutations -Name $Suite)
if ($Suite -and $suiteSpecs.Count -eq 0) { throw "No suite with mutations.json named '$Suite' was found." }

$updates = [ordered]@{}
$total = 0
$killed = 0
$survived = 0
$invalid = 0
$compileError = 0

foreach ($spec in $suiteSpecs) {
    $suiteResults = Get-KeptResults -SuiteName $spec.Name
    $mutantRoot = Join-Path $spec.Dir 'out\mutant'
    $mutantSrc = Join-Path $mutantRoot 'src'
    New-Item -ItemType Directory -Force -Path $mutantSrc | Out-Null

    $index = 0
    foreach ($mutation in $spec.Mutations) {
        if ($OnlyId -and $OnlyId -notcontains [string]$mutation.id) { continue }
        Wait-ForSpareCpu
        $index++
        $total++
        $id = [string]$mutation.id
        $relative = [string]$mutation.file
        $find = [string]$mutation.find
        $replace = [string]$mutation.replace
        $realFile = Resolve-RealFile -Relative $relative
        $result = $null
        $failedNames = @()
        $buildError = $null

        if ($null -eq $realFile) {
            $result = 'invalid'
        } else {
            $source = [System.IO.File]::ReadAllText($realFile)
            if ((Get-OccurrenceCount -Text $source -Find $find) -ne 1) {
                $result = 'invalid'
            }
        }

        if ($result -eq 'invalid') {
            $invalid++
        } else {
            $beforeHash = (Get-FileHash -LiteralPath $realFile -Algorithm SHA256).Hash
            $mutantFile = Join-Path $mutantSrc (Split-Path -Path $realFile -Leaf)
            $mutated = $source.Replace($find, $replace)
            $trx = Join-Path $mutantRoot ('mutation-{0}.trx' -f $index)
            Remove-Item -LiteralPath $trx -Force -ErrorAction SilentlyContinue

            try {
                [System.IO.File]::WriteAllText($mutantFile, $mutated, [System.Text.UTF8Encoding]::new($false))
                $args = @(
                    'test', $spec.Project,
                    '--nologo', '-v', 'q',
                    '--filter', 'TestCategory!=KnownBug',
                    '--logger', ('trx;LogFileName=mutation-{0}.trx' -f $index),
                    '--results-directory', $mutantRoot,
                    ('-p:MutantOriginal={0}' -f $relative),
                    ('-p:MutantFile={0}' -f $mutantFile)
                )
                $run = Invoke-Dotnet -Arguments $args
                $summary = Get-TrxSummary -Path $trx
                if ($null -eq $summary) {
                    $result = 'compile-error'
                    $buildError = Get-FirstBuildError -Lines $run.Output
                } elseif ($summary.Failed -gt 0) {
                    $result = 'killed'
                    $failedNames = @($summary.FailedNames | Select-Object -First 3)
                } else {
                    $result = 'survived'
                }
            } finally {
                $afterHash = (Get-FileHash -LiteralPath $realFile -Algorithm SHA256).Hash
                if ($beforeHash -ne $afterHash) {
                    throw "ABORT: real source changed while mutating '$relative' (suite '$($spec.Name)')."
                }
            }

            if ($result -eq 'killed') { $killed++ }
            elseif ($result -eq 'survived') { $survived++ }
            elseif ($result -eq 'compile-error') { $compileError++ }
        }

        $extra = ''
        if ($result -eq 'killed') { $extra = ' failed=' + ($failedNames -join ',') }
        Write-Host ('{0} {1} {2}{3}' -f $spec.Name, $id, $result, $extra)

        $suiteResults[$id] = [ordered]@{
            id = $id; file = $relative; result = $result
            failed = $failedNames; buildError = $buildError
        }
    }
    $updates[$spec.Name] = $suiteResults
}

Merge-Results -Current $updates

Write-Host ('MUTATIONS total={0} killed={1} survived={2} invalid={3} compile-error={4}' -f $total, $killed, $survived, $invalid, $compileError)
if ($killed -ne $total) { exit 1 }
exit 0
