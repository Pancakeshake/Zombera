# OrchRecipeOfflineLab.ps1 - mirror, compile, stage and test the offline World assembly chain.

function Get-OrchRecipeOfflineLabWindowsPowerShell {
    return (Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe')
}

function Resolve-OrchRecipeOfflineLabExecutable {
    param([string] $TestExecutorPath, [string] $StateRoot)
    $testRoot = Get-OrchRecipeTestStateRoot
    if (Test-OrchUnderTestState $StateRoot) {
        if ([string]::IsNullOrWhiteSpace($TestExecutorPath)) {
            throw 'test-state root requires an explicit -TestExecutorPath inside the lab test-state'
        }
        $full = ConvertTo-OrchRecipeAbsolutePath $TestExecutorPath 'TestExecutorPath'
        if (-not (Test-OrchRecipeUnder $full $testRoot)) { throw 'test executor must be under the lab test-state' }
        if (-not [IO.File]::Exists($full)) { throw "test executor not found: $full" }
        Assert-OrchRecipeNoReparse $full
        return $full
    }
    if (-not [string]::IsNullOrWhiteSpace($TestExecutorPath)) {
        throw 'test executor injection is allowed only with an ownlab test-state root'
    }
    return (Get-OrchRecipeOfflineLabWindowsPowerShell)
}

function Get-OrchRecipeOfflineLabRoots {
    param([string] $ProjectRoot)
    $source = if ([string]::IsNullOrWhiteSpace($ProjectRoot)) { 'A:\Zombera' } else { [IO.Path]::GetFullPath($ProjectRoot).TrimEnd('\') }
    if ($source.Equals('A:\Zombera', [StringComparison]::OrdinalIgnoreCase)) {
        $workspace = 'A:\ZomberaTemp\orch-recipe-offline-world'
    } else {
        $workspace = Join-Path $source 'offline-world'
    }
    return [pscustomobject]@{
        SourceRoot = $source
        Workspace = $workspace
        TreeRoot = (Join-Path $workspace 'tree')
    }
}

function Resolve-OrchRecipeOfflineLabTreeRoot {
    param([string] $TreeRoot)
    $full = ConvertTo-OrchRecipeAbsolutePath $TreeRoot 'TreeRoot'
    if (Test-OrchRecipeUnder $full 'A:\Zombera') { throw 'tree root must not be under A:\Zombera' }
    if ([IO.File]::Exists($full)) { throw 'tree root must be a directory' }
    Assert-OrchRecipeNoReparse $full
    if ([IO.Directory]::Exists($full)) {
        $item = Get-Item -LiteralPath $full -Force -ErrorAction Stop
        if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw 'tree root is a reparse point' }
    }
    return $full
}

function Get-OrchRecipeOfflineManagedFiles {
    param([string] $Root, [string] $RelativeTop)
    $result = New-Object System.Collections.ArrayList
    if (-not [IO.Directory]::Exists($Root)) { return @($result) }
    $extensions = @('.cs', '.asmdef', '.asmref')
    $stack = New-Object System.Collections.Stack
    $stack.Push([pscustomobject]@{ Dir = (Get-Item -LiteralPath $Root -Force -ErrorAction Stop); Relative = $RelativeTop })
    while ($stack.Count -gt 0) {
        $node = $stack.Pop()
        if (($node.Dir.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw "linked source directory is not allowed: $($node.Dir.FullName)" }
        foreach ($file in @($node.Dir.GetFiles())) {
            if ($extensions -notcontains $file.Extension.ToLowerInvariant()) { continue }
            if (($file.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw "linked source file is not allowed: $($file.FullName)" }
            [void]$result.Add([pscustomobject]@{ Source = $file.FullName; Relative = (Join-Path $node.Relative $file.Name) })
        }
        foreach ($child in @($node.Dir.GetDirectories())) {
            $stack.Push([pscustomobject]@{ Dir = $child; Relative = (Join-Path $node.Relative $child.Name) })
        }
    }
    return @($result)
}

function Copy-OrchRecipeOfflineManagedTree {
    param($Files, [string] $TreeRoot)
    $wanted = @{}
    $copied = 0
    foreach ($row in $Files) {
        $destination = Join-Path $TreeRoot ([string]$row.Relative)
        $parent = [IO.Path]::GetDirectoryName($destination)
        Assert-OrchRecipeNoReparse $parent
        if (-not [IO.Directory]::Exists($parent)) { [void][IO.Directory]::CreateDirectory($parent) }
        if ([IO.File]::Exists($destination)) {
            $item = Get-Item -LiteralPath $destination -Force -ErrorAction Stop
            if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw "linked tree file is not allowed: $destination" }
        }
        [IO.File]::Copy([string]$row.Source, $destination, $true)
        $wanted[$destination.ToLowerInvariant()] = $true
        $copied++
    }
    return [pscustomobject]@{ Wanted = $wanted; Copied = $copied }
}

function Remove-OrchRecipeOfflineStaleTree {
    param([string] $TreeRoot, $Wanted)
    $treeAssets = Join-Path $TreeRoot 'Assets'
    if (-not [IO.Directory]::Exists($treeAssets)) { return 0 }
    $removed = 0
    foreach ($row in @(Get-OrchRecipeOfflineManagedFiles $treeAssets 'Assets')) {
        $full = [IO.Path]::GetFullPath($row.Source)
        if ($Wanted.ContainsKey($full.ToLowerInvariant())) { continue }
        [IO.File]::Delete($full)
        $removed++
    }
    $dirs = @(Get-ChildItem -LiteralPath $treeAssets -Directory -Recurse -Force -ErrorAction SilentlyContinue |
        Sort-Object { $_.FullName.Length } -Descending)
    foreach ($dir in $dirs) {
        try { if (@(Get-ChildItem -LiteralPath $dir.FullName -Force -ErrorAction Stop).Count -eq 0) { [IO.Directory]::Delete($dir.FullName) } } catch { }
    }
    return $removed
}

function Sync-OrchRecipeOfflineLabTree {
    param([string] $SourceRoot, [string] $TreeRoot)
    $files = New-Object System.Collections.ArrayList
    foreach ($top in @('Assets\01_Game', 'Assets\Editor', 'Assets\Tests')) {
        foreach ($row in @(Get-OrchRecipeOfflineManagedFiles (Join-Path $SourceRoot $top) $top)) { [void]$files.Add($row) }
    }
    $copy = Copy-OrchRecipeOfflineManagedTree -Files $files -TreeRoot $TreeRoot
    $removed = Remove-OrchRecipeOfflineStaleTree -TreeRoot $TreeRoot -Wanted $copy.Wanted
    return [pscustomobject]@{ SourceFiles = $files.Count; Copied = $copy.Copied; Removed = $removed }
}

function Get-OrchRecipeOfflineLabCompileArgv {
    param([string] $TreeRoot)
    return @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File',
        'A:\Zombera\tools\offline-world\compile\Build-Offline.ps1', '-SourceRoot', $TreeRoot,
        '-Flavour', 'Editor', '-Targets', 'Zombera.Core,Zombera.Gameplay,Zombera.World.City,Zombera.World')
}

function Get-OrchRecipeOfflineLabTestArgv {
    param([string] $LibRoot, [string] $ChainRoot)
    return @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File',
        'A:\Zombera\tools\offline-world\tests\Run-Tests.ps1', '-SkipCompile',
        '-LibOverride', $LibRoot, '-OutRoot', $ChainRoot)
}

function Get-OrchRecipeOfflineCompileReport {
    param([string] $Text)
    $assemblies = New-Object System.Collections.ArrayList
    $errors = 0
    $outRoot = $null
    foreach ($line in ([string]$Text -split "`r?`n")) {
        $asm = [regex]::Match($line, '^ASM\s+(.+?)\s+errors=(\d+)\s+warnings=(\d+)\s*$')
        if ($asm.Success) {
            $name = $asm.Groups[1].Value.Trim()
            $errorCount = [int]$asm.Groups[2].Value
            $warningCount = [int]$asm.Groups[3].Value
            [void]$assemblies.Add([ordered]@{ name = $name; errors = $errorCount; warnings = $warningCount })
            $errors += $errorCount
        }
        $out = [regex]::Match($line, '^OUT=(.+?)\s*$')
        if ($out.Success) { $outRoot = $out.Groups[1].Value.Trim() }
    }
    return [pscustomobject]@{ Assemblies = @($assemblies); Errors = $errors; OutRoot = $outRoot }
}

function Copy-OrchRecipeOfflineDlls {
    param([string] $OutRoot, [string] $Workspace, [DateTime] $CompileStartUtc)
    $lib = Join-Path $Workspace 'lib'
    Assert-OrchRecipeNoReparse $lib
    if (-not [IO.Directory]::Exists($lib)) { [void][IO.Directory]::CreateDirectory($lib) }
    $all = $true
    $rows = New-Object System.Collections.ArrayList
    foreach ($assembly in @('Zombera.Core', 'Zombera.Gameplay', 'Zombera.World', 'Zombera.World.City')) {
        $source = $null
        if (-not [string]::IsNullOrWhiteSpace($OutRoot)) {
            $source = Join-Path $OutRoot (Join-Path $assembly (Join-Path 'bin' ($assembly + '.dll')))
        }
        $ok = $false
        if ($null -ne $source -and [IO.File]::Exists($source)) {
            $item = Get-Item -LiteralPath $source -Force -ErrorAction Stop
            $ok = (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -eq 0) -and
                ($item.Length -gt 0) -and ($item.LastWriteTimeUtc -ge $CompileStartUtc.AddSeconds(-5))
            if ($ok) { [IO.File]::Copy($source, (Join-Path $lib ($assembly + '.dll')), $true) }
        }
        if (-not $ok) { $all = $false }
        [void]$rows.Add([pscustomobject]@{ Name = $assembly; Ok = $ok; Source = $source })
    }
    return [pscustomobject]@{ Ok = $all; LibRoot = $lib; Rows = @($rows) }
}

function Get-OrchRecipeTrxCounterNode {
    param([string] $TrxPath)
    try {
        $xml = New-Object System.Xml.XmlDocument
        $xml.Load($TrxPath)
        return $xml.SelectSingleNode("//*[local-name()='Counters']")
    } catch { return $null }
}

function Read-OrchRecipeTrxCounts {
    param([string] $TrxPath, [DateTime] $TestStartUtc)
    if (-not [IO.File]::Exists($TrxPath)) { return $null }
    $item = Get-Item -LiteralPath $TrxPath -Force -ErrorAction Stop
    if ($item.LastWriteTimeUtc -lt $TestStartUtc.AddSeconds(-5)) { return $null }
    $node = Get-OrchRecipeTrxCounterNode $TrxPath
    if ($null -eq $node) { return $null }
    $total = ConvertTo-OrchRecipeIntOrNull ([string]$node.GetAttribute('total'))
    $executed = ConvertTo-OrchRecipeIntOrNull ([string]$node.GetAttribute('executed'))
    $passed = ConvertTo-OrchRecipeIntOrNull ([string]$node.GetAttribute('passed'))
    $failed = ConvertTo-OrchRecipeIntOrNull ([string]$node.GetAttribute('failed'))
    $skipped = ConvertTo-OrchRecipeIntOrNull ([string]$node.GetAttribute('skipped'))
    if ($null -eq $total -or $null -eq $passed -or $null -eq $failed) { return $null }
    if ($total -le 0 -or ($null -ne $executed -and $executed -le 0)) { return $null }
    if ($null -eq $skipped) { $skipped = 0 }
    return [pscustomobject]@{ Ok = $true; Total = $total; Passed = $passed; Failed = $failed; Skipped = $skipped; Source = 'trx' }
}

function Get-OrchRecipeNUnitLiteCounts {
    param([string] $Text)
    $match = $null
    foreach ($line in ([string]$Text -split "`r?`n")) {
        $found = [regex]::Match($line, 'Test Count:\s*(\d+),\s*Passed:\s*(\d+),\s*Failed:\s*(\d+),.*Skipped:\s*(\d+)')
        if ($found.Success) { $match = $found }
    }
    if ($null -eq $match) { return $null }
    return [pscustomobject]@{
        Ok = $true; Total = [int]$match.Groups[1].Value; Passed = [int]$match.Groups[2].Value
        Failed = [int]$match.Groups[3].Value; Skipped = [int]$match.Groups[4].Value; Source = 'nunitlite'
    }
}

function Read-OrchRecipeOfflineTestCounts {
    param([string] $TrxPath, [string] $Text, [DateTime] $TestStartUtc)
    $trx = Read-OrchRecipeTrxCounts -TrxPath $TrxPath -TestStartUtc $TestStartUtc
    if ($null -ne $trx) { return $trx }
    $nunitlite = Get-OrchRecipeNUnitLiteCounts $Text
    if ($null -ne $nunitlite) { return $nunitlite }
    $counts = Get-OrchRecipeTestCounts $Text
    if ($counts.Ok) {
        return [pscustomobject]@{ Ok = $true; Total = $counts.Total; Passed = $counts.Passed; Failed = $counts.Failed; Skipped = $counts.Skipped; Source = 'stdout' }
    }
    return [pscustomobject]@{ Ok = $false; Total = 0; Passed = 0; Failed = 0; Skipped = 0; Source = '' }
}

function Get-OrchRecipeOfflineLabTrxPath {
    param($Roots)
    if ($Roots.SourceRoot.Equals('A:\Zombera', [StringComparison]::OrdinalIgnoreCase)) {
        return 'A:\Zombera\tools\offline-world\tests\TestResults\offline-world.trx'
    }
    return (Join-Path $Roots.Workspace 'tests\TestResults\offline-world.trx')
}

function New-OrchRecipeOfflineLabRecord {
    param([string] $TreeRoot)
    return [ordered]@{
        compileOk = $false; assemblies = @(); compileErrors = 0
        passed = 0; failed = 0; skipped = 0; total = 0
        compileSeconds = 0.0; testSeconds = 0.0; treeRoot = $TreeRoot
    }
}

function Get-OrchRecipeOfflineLabCompileStage {
    param($Recipe, [string] $Exe, [string] $RunDir, [string] $TreeRoot, [int] $Timeout, [string] $TestIdentity)
    $checks = New-Object System.Collections.ArrayList
    $compileStartUtc = Get-OrchRecipeUtcNow
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $compile = Invoke-OrchRecipeProcess -Exe $Exe -Arguments @(Get-OrchRecipeOfflineLabCompileArgv $TreeRoot) `
        -WorkingDirectory $RunDir -TimeoutSeconds $Timeout -MaxStdoutBytes ([int]$Recipe.limits.maxStdoutBytes) `
        -MaxStderrBytes ([int]$Recipe.limits.maxStderrBytes) -TestIdentity $TestIdentity
    $clock.Stop()
    $text = [string]$compile.Stdout + [string]$compile.Stderr
    Write-OrchRecipeTextArtifact (Join-Path $RunDir 'compile.txt') $text
    $report = Get-OrchRecipeOfflineCompileReport $text
    $processOk = Test-OrchRecipeProcessClean $compile
    $compileOk = ($processOk -and [int]$report.Errors -eq 0)
    [void]$checks.Add((New-OrchRecipeCheck 'compile.exit' $processOk "exit=$($compile.ExitCode) timedOut=$($compile.TimedOut)"))
    [void]$checks.Add((New-OrchRecipeCheck 'compile.errors' ([int]$report.Errors -eq 0) "errors=$([int]$report.Errors)"))
    return [pscustomobject]@{
        Checks = @($checks); Compile = $compile; Ok = $compileOk; Report = $report
        Assemblies = @($report.Assemblies); Errors = [int]$report.Errors
        Seconds = [Math]::Round($clock.Elapsed.TotalSeconds, 3)
        Stdout = [string]$compile.Stdout; Stderr = [string]$compile.Stderr; StartUtc = $compileStartUtc
    }
}

function Get-OrchRecipeOfflineLabDllStage {
    param($Roots, $CompileStage, [bool] $CompileOk)
    $checks = New-Object System.Collections.ArrayList
    $dlls = [pscustomobject]@{ Ok = $false; LibRoot = ''; Rows = @() }
    if (-not $CompileOk) {
        [void]$checks.Add((New-OrchRecipeCheck 'dll.staged' $false 'compile did not complete cleanly'))
        return [pscustomobject]@{ Checks = @($checks); Ok = $false; Dlls = $dlls }
    }
    $outRoot = [string]$CompileStage.Report.OutRoot
    if ([string]::IsNullOrWhiteSpace($outRoot)) {
        [void]$checks.Add((New-OrchRecipeCheck 'dll.staged' $false 'Build-Offline printed no OUT= line'))
        return [pscustomobject]@{ Checks = @($checks); Ok = $false; Dlls = $dlls }
    }
    $dlls = Copy-OrchRecipeOfflineDlls -OutRoot $outRoot -Workspace $Roots.Workspace -CompileStartUtc $CompileStage.StartUtc
    [void]$checks.Add((New-OrchRecipeCheck 'dll.staged' $dlls.Ok "lib=$($dlls.LibRoot)"))
    return [pscustomobject]@{ Checks = @($checks); Ok = [bool]$dlls.Ok; Dlls = $dlls }
}

function Get-OrchRecipeOfflineLabTestStage {
    param($Recipe, [string] $Exe, [string] $RunDir, $Roots, $Dlls, [int] $Timeout, [string] $TestIdentity)
    $checks = New-Object System.Collections.ArrayList
    $testsStartUtc = Get-OrchRecipeUtcNow
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $tests = Invoke-OrchRecipeProcess -Exe $Exe -Arguments @(Get-OrchRecipeOfflineLabTestArgv $Dlls.LibRoot (Join-Path $Roots.Workspace 'chain')) `
        -WorkingDirectory $RunDir -TimeoutSeconds $Timeout -MaxStdoutBytes ([int]$Recipe.limits.maxStdoutBytes) `
        -MaxStderrBytes ([int]$Recipe.limits.maxStderrBytes) -TestIdentity $TestIdentity
    $clock.Stop()
    $text = [string]$tests.Stdout + [string]$tests.Stderr
    Write-OrchRecipeTextArtifact (Join-Path $RunDir 'tests.txt') $text
    $processOk = Test-OrchRecipeProcessClean $tests
    $counts = Read-OrchRecipeOfflineTestCounts -TrxPath (Get-OrchRecipeOfflineLabTrxPath $Roots) -Text $text -TestStartUtc $testsStartUtc
    $formatDetail = if ($counts.Ok) { "source=$($counts.Source)" } else { 'no test counts in a fresh TRX or the output' }
    [void]$checks.Add((New-OrchRecipeCheck 'tests.format' $counts.Ok $formatDetail))
    $fallback = [regex]::IsMatch($text, '(?i)not in -LibOverride, using baseline')
    $fallbackDetail = if ($fallback) { 'Run-Tests.ps1 fell back to the shared baseline DLLs' } else { '' }
    [void]$checks.Add((New-OrchRecipeCheck 'tests.lib-override' (-not $fallback) $fallbackDetail))
    [void]$checks.Add((New-OrchRecipeCheck 'tests.exit' $processOk "exit=$($tests.ExitCode) timedOut=$($tests.TimedOut)"))
    return [pscustomobject]@{
        Checks = @($checks); Tests = $tests; ProcessOk = $processOk; Counts = $counts
        Seconds = [Math]::Round($clock.Elapsed.TotalSeconds, 3)
        Stdout = [string]$tests.Stdout; Stderr = [string]$tests.Stderr
    }
}

function Get-OrchRecipeOfflineLabStatus {
    param($Compile, $LastProcess, [bool] $CompileOk, [int] $CompileErrors, $Dlls, $Counts,
        [bool] $TestsProcessOk, [string] $Output)
    if ($Compile.TimedOut -or ($null -ne $LastProcess -and $LastProcess.TimedOut)) { return @('timed-out', 'timeout') }
    if (-not $CompileOk -and $CompileErrors -gt 0) { return @('failed', 'compile-errors') }
    if (-not $CompileOk) { return @('failed', 'compile-failed') }
    if (-not $Dlls.Ok) { return @('failed', 'dll-missing') }
    if (-not $Counts.Ok) { return @('failed', 'tests-format') }
    if ([regex]::IsMatch($Output, '(?i)not in -LibOverride, using baseline')) { return @('failed', 'tests-baseline') }
    if ($Counts.Total -le 0 -or $Counts.Failed -gt 0) { return @('failed', 'tests-failed') }
    if (-not $TestsProcessOk) { return @('failed', 'tests-exit') }
    return @('passed', '')
}

function Invoke-OrchRecipeOfflineLabRun {
    param(
        $Recipe, [string] $Exe, $Plan, [string] $PlanPath, [string] $PlanHashBefore,
        [string] $RunDir, [DateTime] $RunStartUtc, $TotalClock, $GateRecord,
        [int] $TestTimeoutSeconds, [string] $TestIdentity, [string] $StdoutPath,
        [string] $StderrPath, [string] $ResultPath, [string] $StateRoot, [string] $ProjectArtifactRoot
    )
    $checks = New-Object System.Collections.ArrayList
    [void]$checks.Add((New-OrchRecipeCheck 'gate' $true 'no slot needed'))
    $roots = Get-OrchRecipeOfflineLabRoots $ProjectArtifactRoot
    $treeRoot = $roots.TreeRoot
    $offline = New-OrchRecipeOfflineLabRecord $treeRoot
    $stdout = ''; $stderr = ''; $lastProcess = $null
    $compile = $null; $compileOk = $false; $compileErrors = 0
    $dlls = [pscustomobject]@{ Ok = $false; LibRoot = ''; Rows = @() }
    $counts = [pscustomobject]@{ Ok = $false; Total = 0; Passed = 0; Failed = 0; Skipped = 0; Source = '' }
    $testsProcessOk = $false
    try { $treeRoot = Resolve-OrchRecipeOfflineLabTreeRoot $treeRoot }
    catch {
        [void]$checks.Add((New-OrchRecipeCheck 'tree.path' $false $_.Exception.Message))
        Write-OrchRecipeTextArtifact (Join-Path $RunDir 'compile.txt') ''
        Write-OrchRecipeTextArtifact (Join-Path $RunDir 'tests.txt') ''
        Write-OrchRecipeTextArtifact (Join-Path $RunDir 'offline-lab.json') ($offline | ConvertTo-Json -Depth 8)
        Write-OrchRecipeCapturedStreams $RunDir '' ''
        return (Save-OrchRecipeLongJobResult -Recipe $Recipe -Status 'failed' -ErrorCode 'tree-path' -Checks @($checks) `
            -GateRecord $GateRecord -Plan $Plan -PlanPath $PlanPath -PlanHashBefore $PlanHashBefore -RunDir $RunDir `
            -Process $null -TotalClock $TotalClock -RunStartUtc $RunStartUtc -StdoutPath $StdoutPath `
            -StderrPath $StderrPath -ResultPath $ResultPath -BlockName 'offlineLab' -BlockValue $offline)
    }
    $mirror = Sync-OrchRecipeOfflineLabTree -SourceRoot $roots.SourceRoot -TreeRoot $treeRoot
    [void]$checks.Add((New-OrchRecipeCheck 'tree.copy' $true "files=$($mirror.Copied) removed=$($mirror.Removed)"))
    $timeout = Get-OrchRecipeLongJobTimeout -Recipe $Recipe -TestTimeoutSeconds $TestTimeoutSeconds
    $compileStage = Get-OrchRecipeOfflineLabCompileStage -Recipe $Recipe -Exe $Exe -RunDir $RunDir -TreeRoot $treeRoot `
        -Timeout $timeout -TestIdentity $TestIdentity
    foreach ($check in @($compileStage.Checks)) { [void]$checks.Add($check) }
    $compile = $compileStage.Compile
    $lastProcess = $compile
    $compileOk = [bool]$compileStage.Ok
    $compileErrors = [int]$compileStage.Errors
    $stdout += [string]$compileStage.Stdout; $stderr += [string]$compileStage.Stderr
    $dllStage = Get-OrchRecipeOfflineLabDllStage -Roots $roots -CompileStage $compileStage -CompileOk $compileOk
    foreach ($check in @($dllStage.Checks)) { [void]$checks.Add($check) }
    $dlls = $dllStage.Dlls
    $testStage = $null
    if ($compileOk -and $dlls.Ok) {
        $testStage = Get-OrchRecipeOfflineLabTestStage -Recipe $Recipe -Exe $Exe -RunDir $RunDir -Roots $roots `
            -Dlls $dlls -Timeout $timeout -TestIdentity $TestIdentity
        foreach ($check in @($testStage.Checks)) { [void]$checks.Add($check) }
        $lastProcess = $testStage.Tests
        $counts = $testStage.Counts
        $testsProcessOk = [bool]$testStage.ProcessOk
        $stdout += [string]$testStage.Stdout; $stderr += [string]$testStage.Stderr
    } else {
        Write-OrchRecipeTextArtifact (Join-Path $RunDir 'tests.txt') ''
    }
    $offline.compileOk = [bool]$compileOk
    $offline.assemblies = @($compileStage.Assemblies)
    $offline.compileErrors = [int]$compileErrors
    $offline.passed = [int]$counts.Passed; $offline.failed = [int]$counts.Failed
    $offline.skipped = [int]$counts.Skipped; $offline.total = [int]$counts.Total
    $offline.compileSeconds = [double]$compileStage.Seconds
    $offline.testSeconds = if ($null -ne $testStage) { [double]$testStage.Seconds } else { 0.0 }
    $offline.treeRoot = $treeRoot
    Write-OrchRecipeTextArtifact (Join-Path $RunDir 'offline-lab.json') ($offline | ConvertTo-Json -Depth 8)
    Write-OrchRecipeCapturedStreams $RunDir $stdout $stderr
    $status = Get-OrchRecipeOfflineLabStatus -Compile $compile -LastProcess $lastProcess -CompileOk $compileOk `
        -CompileErrors $compileErrors -Dlls $dlls -Counts $counts -TestsProcessOk $testsProcessOk `
        -Output ([string]$stdout + [string]$stderr)
    return (Save-OrchRecipeLongJobResult -Recipe $Recipe -Status ([string]$status[0]) -ErrorCode ([string]$status[1]) `
        -Checks @($checks) -GateRecord $GateRecord -Plan $Plan -PlanPath $PlanPath -PlanHashBefore $PlanHashBefore `
        -RunDir $RunDir -Process $lastProcess -TotalClock $TotalClock -RunStartUtc $RunStartUtc `
        -StdoutPath $StdoutPath -StderrPath $StderrPath -ResultPath $ResultPath `
        -BlockName 'offlineLab' -BlockValue $offline)
}
